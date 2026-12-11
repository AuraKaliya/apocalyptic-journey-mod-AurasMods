using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Files;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class TrainingSource
    {
        internal TrainingCatalog Catalog=null!;
        internal long Revision;
        internal readonly HashSet<SessionAccess> Holders=new();
    }
    private readonly Dictionary<string,TrainingSource> trainingPlans=new(StringComparer.Ordinal);
    private readonly Dictionary<string,TrainingCatalog> sourceHistory=new(StringComparer.Ordinal);
    private FamiliarTrainingStore? trainingStore;
    private CompanionProjectionService? victories;
    private IDisposable? trainingProjection;
    private long trainingRevision;
    private DateTime nextTraining;
    private string lastTrainingProblem="";
    internal void ConfigureTraining(SystemFileStore files,OperationCoordinator operations,CompanionProjectionService records,string dataRoot)
    {
        trainingStore=new FamiliarTrainingStore(files.Bind(host),operations.Bind(host));victories=records;trainingRoot=dataRoot;records.FamiliarVictory=ArchiveWin;
        records.HasFamiliarProgression=()=>trainingPlans.Count!=0;
        records.CandidateFamiliarSelection=CandidateFamiliar;
        records.FreezeFamiliarGold=FreezeVictoryRules;
        records.HasFamiliarVictoryPrize=()=>victoryBlessingRules.Count!=0;
        records.PersonalFamiliarWin=SampleWinPrizes;
        scopes.Changed+=OpenBoxRules;scopes.Released+=ReleaseBoxRules;
        records.FamiliarRunSelection=member=>
        {
            var save=GameSaveManager.GetNowSave();if(save==null)return null;
            var selected=Stored(save,member);return selected?.Training?.Count>0?selected.Operation:null;
        };
        trainingProjection=network.RegisterMemberProjection("Companions.FamiliarTraining.v1",ProjectTraining,ReceiveTraining);
        ConfigureTrainingAwards(operations);AttachDefeatCounters(operations);scopes.Changed+=TrainingScopeChanged;network.Ticked+=TickTraining;
    }
    private void DisposeTraining()
    {
        DisposeTrainingAwards();scopes.Changed-=TrainingScopeChanged;pendingDepartures.Clear();network.Ticked-=TickTraining;trainingProjection?.Dispose();
        if(victories!=null){victories.HasFamiliarProgression=null;victories.CandidateFamiliarSelection=null;victories.FamiliarRunSelection=null;victories.FamiliarVictory=null;}
        if(victories!=null)victories.FreezeFamiliarGold=null;
        if(victories!=null){victories.HasFamiliarVictoryPrize=null;victories.PersonalFamiliarWin=null;}
        scopes.Changed-=OpenBoxRules;scopes.Released-=ReleaseBoxRules;victoryBlessingRules.Clear();boxSources.Clear();
        scopes.Released-=ReleaseVictoryAwards;if(victoryWallets!=null)victoryWallets.VerifyVictoryGold=null;
        knownWins.Clear();trainingPlans.Clear();sourceHistory.Clear();victoryGoldRules.Clear();
        admittedVictoryAwards.Clear();settledVictoryPlans.Clear();victoryProblems.Clear();
    }
    private static bool Signed(string? value)=>value!=null&&value.Length==64&&value.All(Uri.IsHexDigit);
    private static Result<T> TrainingFail<T>(CoreErrorCode code,string msg)=>Result<T>.Failure(code,msg);
    private static Result<Unit> Trained()=>Result<Unit>.Success(Unit.Value);
    private IReadOnlyDictionary<string,string> ProjectTraining(ScopeRef scope,string player)
    {
        var result=new Dictionary<string,string>();if(scope.Kind!=ScopeKind.Adventure||!scopes.IsAuthority||victories==null)return result;
        try
        {
            var save=GameSaveManager.GetNowSave();if(save!=null&&Stored(save,player) is Selection choice&&choice.Training?.Count>0)
                foreach(string win in victories.ConfirmedFamiliarWins(scope,player,choice.Operation))ArchiveWin(player,choice.Operation,win);
            foreach(var w in ListWins("host",host.LocalPlayer.Id).Values.Where(x=>x.Player==player))result[w.Id]=JsonConvert.SerializeObject(w);
        }
        catch(Exception e){TrainingProblem(e.GetBaseException().Message);}
        return result;
    }
    private void ReceiveTraining(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
    {
        if(scope.Kind!=ScopeKind.Adventure||scopes.IsAuthority)return;
        foreach(var pair in delta)if(pair.Value!=null)
            try
            {
                var w=JsonConvert.DeserializeObject<FamiliarWin>(pair.Value);
                if(w?.Id==pair.Key&&w.Player==host.LocalPlayer.Id&&w.Host==network.CurrentMembership.HostMember)PutWin("owner",w.Player,w);
            }
            catch(Exception error){TrainingProblem(error.GetBaseException().Message);}
        nextTraining=DateTime.MinValue;
    }
    private void TrainingProblem(string reason){if(lastTrainingProblem!=reason){lastTrainingProblem=reason;Diag.For(log, "familiar.training-pending")?.Write(("reason", reason));}}
    private string? OwnProfile=>Singleton<GameRuntimeData>.Instance is GameRuntimeData p&&TrainingCatalog.Name(p.PlayerId)?p.PlayerId:null;
    private Selection? TrainingSelection(ScopeRef adventure)
    {
        if(!host.HasLocalPlayer)return null;string member=host.LocalPlayer.Id;
        if(scopes.IsAuthority&&GameSaveManager.GetNowSave() is SaveInfo save)return Stored(save,member);
        return received.TryGetValue(adventure,out var row)&&row.Room==network.CurrentMembership.RoomId&&row.Generation==network.CurrentMembership.Generation&&
            row.Choice.Player==member?row.Choice:null;
    }
    private ScopeRef? TrainingAdventure()=>scopes.OfKind(ScopeKind.Adventure).Select(s=>(ScopeRef?)s).LastOrDefault();
    private void TickTraining()
    {
        if(trainingStore==null||DateTime.UtcNow<nextTraining||!host.HasLocalPlayer||OwnProfile is not string profile||FightManager.Instance?.IsFake==true)return;
        nextTraining=DateTime.UtcNow.AddSeconds(1);
        var blocked=new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach(var pending in pendingDepartures.Values.ToArray())PersistDeparture(pending);
            if(TrainingAdventure() is ScopeRef adventure)
            {
                if(scopes.IsAuthority)try{ReconcileVictoryGold(adventure);}catch(Exception e){TrainingProblem(e.GetBaseException().Message);}
                var choice=TrainingSelection(adventure);
                foreach(var plan in (choice?.Training?.Keys.AsEnumerable()??trainingPlans.Keys).ToArray())
                {
                    var secured=ProtectDeparture(adventure,plan,profile);
                    if(!secured.IsSuccess){blocked.Add(plan);TrainingProblem(secured.Error.Message);}
                    else if(choice?.Training!=null&&choice.Training.TryGetValue(plan,out string source))SendTrainingLoadout(adventure,choice,plan,source,profile);
                }
            }
            if(scopes.IsAuthority)foreach(var w in ListWins("host",host.LocalPlayer.Id).Values.Where(x=>x.Player==host.LocalPlayer.Id))PutWin("owner",w.Player,w);
            CreditWins(profile,blocked);
        }
        catch(Exception error){TrainingProblem(error.GetBaseException().Message);}
    }
    private Result<Unit> EnsureRun(string plan,string signature,Selection choice,string profile)
    {
        if(!Signed(choice.Operation)||!Signed(signature)||trainingStore==null)return TrainingFail<Unit>(CoreErrorCode.SourceUnavailable,"原冒险使魔或养成来源不可用。");
        var own=host.LocalPlayer;
        var present=trainingStore.Read(own,profile,plan,(doc,_)=>{
            var stored=FamiliarTrainingStore.ReadRun(doc,choice.Operation);
            if(stored!=null&&(string?)stored["signature"]==signature)ReadRules(doc,plan,signature);
            return stored;
        });
        if(!present.IsSuccess)return Result<Unit>.Failure(present.Error);
        if(present.Value!=null)return (string?)present.Value["raw"]==choice.Partner&&(string?)present.Value["signature"]==signature?Trained():
            TrainingFail<Unit>(CoreErrorCode.Conflict,"原冒险的使魔快照与初始选择不同。");
        if(!sourceHistory.TryGetValue(signature,out var rule))return TrainingFail<Unit>(CoreErrorCode.SourceUnavailable,"等待本人原局开始时的养成来源。");
        return trainingStore.Write(own,profile,plan,"adventure/"+choice.Operation,signature,null,doc=>
        {
            string partner=rule.Definition(choice.Partner)?.FullSpeciesId??choice.Partner;
            var departure=Departure(doc,plan,profile,choice)??throw new InvalidDataException("未读到本人在原选择或原冒险出发时采样的修订。");
            var body=FamiliarTrainingStore.Body(departure,partner,rule);
            if(doc["bodies"]![partner]==null)FamiliarTrainingStore.Put(doc,body);
            doc["rules"]![signature]=JObject.FromObject(rule.Plan);
            doc["runs"]![choice.Operation]=new JObject{["raw"]=choice.Partner,["partner"]=partner,["signature"]=signature,["original"]=JObject.FromObject(body),
                ["departure"]=departure["identity"]!.DeepClone(),["revision"]=departure["revision"]!.DeepClone(),["restored"]=choice.TrainingRestored};
        });
    }
    private TrainingCatalog ReadRules(JObject doc,string plan,string signature)
    {
        if(sourceHistory.TryGetValue(signature,out var known))return known;
        var declared=doc["rules"]?[signature]?.ToObject<FamiliarTrainingPlan>()??throw new InvalidDataException("缺少原档养成规则。");
        int at=plan.IndexOf('/');if(at<1)throw new InvalidDataException("养成来源没有提供者。");
        var old=new TrainingCatalog(plan.Substring(0,at),declared);
        if(old.Signature!=signature)throw new InvalidDataException("培养规则摘要与原档不符。");
        sourceHistory[signature]=old;return old;
    }
    private Result<Revision> RegisterTraining(SessionAccess owner,FamiliarTrainingPlan plan,Revision? expected)
    {
        var check=owner.CheckControl();if(!check.IsSuccess)return Result<Revision>.Failure(check.Error);
        try
        {
            var catalog=new TrainingCatalog(owner.Provider.Value,plan);string key=owner.Provider.Value+"/"+plan.Id;trainingPlans.TryGetValue(key,out var old);
            if(expected.HasValue&&expected.Value.Value!=old?.Revision)return TrainingFail<Revision>(CoreErrorCode.StaleRevision,"使魔养成声明修订不同。");
            if(expected.HasValue&&!old!.Holders.Contains(owner))return TrainingFail<Revision>(CoreErrorCode.NotAuthorized,"本模块没有持有原养成规则。");
            if(!expected.HasValue&&old!=null&&old.Catalog.Signature!=catalog.Signature)return TrainingFail<Revision>(CoreErrorCode.Conflict,"该提供者已有不同的养成规则。");
            var entry=old?.Catalog.Signature==catalog.Signature?old:new TrainingSource{Catalog=catalog,Revision=++trainingRevision};
            if(old!=null&&!ReferenceEquals(entry,old))entry.Holders.UnionWith(old.Holders);
            sourceHistory[entry.Catalog.Signature]=entry.Catalog;trainingPlans[key]=entry;
            if(entry.Holders.Add(owner))owner.OnClose(()=>DropTraining(key,owner));return Result<Revision>.Success(new Revision(entry.Revision));
        }
        catch(Exception e){return TrainingFail<Revision>(CoreErrorCode.InvalidInput,e.GetBaseException().Message);}
    }
    private void DropTraining(string key,SessionAccess owner)
    {if(trainingPlans.TryGetValue(key,out var rule)&&rule.Holders.Remove(owner)&&rule.Holders.Count==0)trainingPlans.Remove(key);}
    private static bool PlanId(string key)=>TrainingCatalog.Name(key)&&key.Split('/').Length==2&&key.Split('/').All(TrainingCatalog.Name);
    internal IFamiliarTrainingApi BindTraining(SessionAccess owner)=>new TrainingApi(this,owner);
    private sealed partial class TrainingApi : IFamiliarTrainingApi,IFamiliarManagementApi,IFamiliarHistoryApi
    {
        public Result<Revision> RegisterStatusReaction(FamiliarStatusReaction r)=>service.SaveReaction(owner,r,null);
        public Result<Revision> UpdateStatusReaction(FamiliarStatusReaction r,Revision expected)=>service.SaveReaction(owner,r,expected);
        public Result<Unit> WithdrawStatusReaction(string plan,string kind,Revision expected)=>service.DropReaction(owner,plan,kind,expected);
        public Result<Revision> RegisterRecovery(FamiliarRecoveryRule rule)=>service.SaveRecovery(owner,rule,null);
        public Result<Revision> UpdateRecovery(FamiliarRecoveryRule rule,Revision expected)=>service.SaveRecovery(owner,rule,expected);
        public Result<Unit> WithdrawRecovery(string plan,string kind,Revision expected)=>service.DropRecovery(owner,plan,kind,expected);
        private readonly FamiliarSelectionService service;private readonly SessionAccess owner;
        internal TrainingApi(FamiliarSelectionService service,SessionAccess owner){this.service=service;this.owner=owner;}
        public Result<Revision> Register(FamiliarTrainingPlan plan)=>service.RegisterTraining(owner,plan,null);
        public Result<Revision> Update(FamiliarTrainingPlan plan,Revision expected)=>service.RegisterTraining(owner,plan,expected);
        public Result<Unit> Withdraw(string localId,Revision expected)
        {
            var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
            string key=owner.Provider.Value+"/"+localId;if(!service.trainingPlans.TryGetValue(key,out var r))return TrainingFail<Unit>(CoreErrorCode.SourceUnavailable,"养成规则来源不可用。");
            if(r.Revision!=expected.Value)return TrainingFail<Unit>(CoreErrorCode.StaleRevision,"养成规则已变更。");
            if(!r.Holders.Contains(owner))return TrainingFail<Unit>(CoreErrorCode.NotAuthorized,"本模块没有持有该规则。");
            service.DropTraining(key,owner);return Trained();
        }
        public Result<Revision> RegisterOpeningBenefit(FamiliarTraitBinding binding)=>service.BindOpening(owner,binding,null);
        public Result<Revision> RegisterVictoryGold(FamiliarVictoryGoldRule rule)=>service.BindVictoryGold(owner,rule,null);
        public Result<Revision> RegisterHitBenefit(FamiliarHitRule rule)=>service.BindHitRule(owner,rule,null);
        public Result<Revision> UpdateHitBenefit(FamiliarHitRule rule,Revision expected)=>service.BindHitRule(owner,rule,expected);
        public Result<Unit> WithdrawHitBenefit(string plan,string kind,Revision expected)=>service.DropHitRule(owner,plan,kind,expected);
        public Result<Revision> UpdateVictoryGold(FamiliarVictoryGoldRule rule,Revision expected)=>service.BindVictoryGold(owner,rule,expected);
        public Result<Unit> WithdrawVictoryGold(string plan,string kind,Revision expected)=>service.DropVictoryGold(owner,plan,kind,expected);
        public Result<Revision> UpdateOpeningBenefit(FamiliarTraitBinding binding,Revision expected)=>service.BindOpening(owner,binding,expected);
        public Result<Unit> WithdrawOpeningBenefit(string plan,string effectKind,Revision expected)=>service.WithdrawOpening(owner,plan,effectKind,expected);
        public Result<IReadOnlyList<string>> ListPlans()
        {
            var ok=owner.CheckRead(owner.Runtime);return ok.IsSuccess?Result<IReadOnlyList<string>>.Success(service.trainingPlans.Keys.OrderBy(k=>k,StringComparer.Ordinal).ToArray()):Result<IReadOnlyList<string>>.Failure(ok.Error);
        }
        public Result<Unit> OpenManagement(ScopeRef scope,string plan,string partner)=>service.OpenTraining(owner,scope,plan,partner);
        public Result<Unit> OpenManagement(ScopeRef scope,string plan)=>service.OpenTraining(owner,scope,plan);
        private Result<string> Check(ScopeRef scope,string plan,bool write)
        {
            var ok=write?owner.CheckWrite(scope):owner.CheckRead(scope);if(!ok.IsSuccess)return Result<string>.Failure(ok.Error);
            if(!PlanId(plan)||!owner.HasLocalPlayer||!owner.CanRead(owner.LocalPlayer)||write&&!owner.CanWrite(owner.LocalPlayer,false)||service.OwnProfile is not string profile)
                return TrainingFail<string>(CoreErrorCode.NotAuthorized,"需要本人资料和已打开的养成作用域。");
            return Result<string>.Success(profile);
        }
        public Result<FamiliarRosterSnapshot> GetOwnRoster(ScopeRef scope,string plan)
        {
            var access=Check(scope,plan,false);if(!access.IsSuccess)return Result<FamiliarRosterSnapshot>.Failure(access.Error);
            return service.trainingStore!.Read(owner.LocalPlayer,access.Value,plan,(doc,revision)=>
            {
                var catalog=service.trainingPlans.TryGetValue(plan,out var live)?live.Catalog:
                    service.ReadRules(doc,plan,((JObject)doc["rules"]!).Properties().LastOrDefault()?.Name??"");
                var extra=ArchiveSpecies(plan).ToDictionary(x=>x.Partner,StringComparer.Ordinal);
                var available=catalog.SpeciesById.Keys.Concat(extra.Keys).Concat(((JObject)doc["bodies"]!).Properties().Select(x=>x.Name)).Distinct(StringComparer.Ordinal);
                return new FamiliarRosterSnapshot(new Revision(revision),plan,available.Select(p=>{
                    var body=FamiliarTrainingStore.Body(doc,p,catalog);
                    ApplyArchiveName(body,extra.Values);
                    if(body.PendingId==""||body.OfferSource=="")return body.View(catalog);
                    try
                    {
                        var offer=service.ReadRules(doc,plan,body.OfferSource);
                        if(body.Options.Any(id=>!offer.Traits.ContainsKey(id)))throw new InvalidDataException("原候选缺少祝福定义。");
                        return body.View(catalog,offer);
                    }
                    catch(Exception error)
                    {
                        // Only this read copy loses its buttons. Keep the durable offer and its identity.
                        body.Options.Clear();
                        var unavailable=body.View(catalog);unavailable.PendingUnavailable="原候选暂不可用。"+error.GetBaseException().Message;
                        return unavailable;
                    }
                }));
            });
        }
        public Result<IReadOnlyList<FamiliarLife>> History(ScopeRef scope,string plan,string partner)
        {
            var access=Check(scope,plan,false);
            if(!access.IsSuccess)return Result<IReadOnlyList<FamiliarLife>>.Failure(access.Error);
            return service.trainingStore!.Read<IReadOnlyList<FamiliarLife>>(owner.LocalPlayer,access.Value,plan,(doc,_)=>{
                if(!TrainingCatalog.Name(partner))throw new InvalidDataException("缺少使魔身份。");
                var key=service.trainingPlans.TryGetValue(plan,out var live)?live.Catalog.Definition(partner)?.FullSpeciesId??partner:partner;
                return FamiliarTrainingStore.Lives(doc,key);
            });
        }
        public Result<IReadOnlyList<FamiliarGuideEntry>> Guide(ScopeRef scope,string plan,string partner)
        {
            var access=Check(scope,plan,false);
            if(!access.IsSuccess)return Result<IReadOnlyList<FamiliarGuideEntry>>.Failure(access.Error);
            if(!service.trainingPlans.TryGetValue(plan,out var live)||!TrainingCatalog.Name(partner))
                return TrainingFail<IReadOnlyList<FamiliarGuideEntry>>(CoreErrorCode.SourceUnavailable,"当前使魔来源不可用。");
            var c=live.Catalog;
            return Result<IReadOnlyList<FamiliarGuideEntry>>.Success(Array.AsReadOnly(c.Traits.Values.OrderBy(t=>t.Category,StringComparer.Ordinal)
                .ThenBy(t=>t.Tier).ThenBy(t=>t.Id,StringComparer.Ordinal)
                .Select(t=>new FamiliarGuideEntry(t.Option(),t.Category,t.Tier,t.RequiredLevel,c.Allows(t,partner))).ToArray()));
        }
        public Result<TrainedFamiliar> GetRunSnapshot(ScopeRef adventure,string plan)
        {
            var access=Check(adventure,plan,false);if(!access.IsSuccess)return Result<TrainedFamiliar>.Failure(access.Error);
            var admission=service.TrainingSelection(adventure);
            if(adventure.Kind!=ScopeKind.Adventure||admission?.Training==null||!admission.Training.TryGetValue(plan,out string signature))
                return TrainingFail<TrainedFamiliar>(CoreErrorCode.SourceUnavailable,"原冒险没有登记此培养规则。");
            return service.trainingStore!.Read(owner.LocalPlayer,access.Value,plan,(doc,_)=>
            {
                var run=FamiliarTrainingStore.ReadRun(doc,admission.Operation);
                if((string?)run?["raw"]!=admission.Partner||(string?)run?["signature"]!=signature||
                    run?["original"]?.ToObject<FamiliarBody>() is not FamiliarBody item)throw new InvalidDataException("尚未读到本人原冒险的培养快照。");
                var rules=service.ReadRules(doc,plan,signature);item.Validate(rules);ApplyArchiveName(item,ArchiveSpecies(plan));return item.View(rules);
            });
        }
        public Result<int> GetRunEffectAmount(ScopeRef adventure,string plan,string kind)
        {
            if(adventure.Kind!=ScopeKind.Adventure||!TrainingCatalog.Name(kind))return TrainingFail<int>(CoreErrorCode.InvalidInput,"需要原冒险和具名使魔效果。");
            return ReadDeparture(adventure,plan,0,(rules,growth,final)=>SelectedEffects(rules,growth,final)
                .Where(row=>(string?)row.Effect["kind"]==kind).Sum(row=>(int?)row.Effect["amount"]??0));
        }
        public Result<IReadOnlyList<FamiliarRunEffect>> GetRunEffects(ScopeRef scope,string plan)
            =>ReadDeparture<IReadOnlyList<FamiliarRunEffect>>(scope,plan,Array.Empty<FamiliarRunEffect>(),EffectRows);
        private Result<T> ReadDeparture<T>(ScopeRef scope,string plan,T empty,Func<TrainingCatalog,IEnumerable<string>,string,T> read)
        {
            var access=Check(scope,plan,false);if(!access.IsSuccess)return Result<T>.Failure(access.Error);
            ScopeRef adventure=scope;
            if(scope.Kind==ScopeKind.Battle&&service.battleCards.Current.Equals(scope)&&FightManager.Instance is FightManager fight&&!fight.IsFake&&
                !Witch.UI.Window.FightUI.IsReset&&service.TrainingAdventure() is ScopeRef parent&&service.scopes.Contains(parent,scope))adventure=parent;
            if(adventure.Kind!=ScopeKind.Adventure||!service.TrainingAdventure().Equals(adventure))
                return TrainingFail<T>(CoreErrorCode.SourceUnavailable,"需要该玩家当前真实战斗或原冒险。");
            var choice=service.TrainingSelection(adventure);
            if(choice==null)return TrainingFail<T>(CoreErrorCode.SourceUnavailable,"该成员的原冒险使魔准入尚不可读。");
            if(choice.Training==null||!choice.Training.TryGetValue(plan,out string signature))return Result<T>.Success(empty);
            if(service.originalAwardInputs.TryGetValue((adventure,plan),out var frozen)&&frozen.Player==owner.LocalPlayer.Id&&frozen.Profile==access.Value&&
                frozen.Choice==choice.Operation&&frozen.Partner==choice.Partner&&frozen.Signature==signature&&service.sourceHistory.TryGetValue(signature,out var catalog))
            {
                try{return Result<T>.Success(read(catalog,frozen.Growth,frozen.Final));}
                catch(Exception ex){return TrainingFail<T>(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
            }
            return service.trainingStore!.Read(owner.LocalPlayer,access.Value,plan,(doc,_)=>
            {
                var run=FamiliarTrainingStore.ReadRun(doc,choice.Operation);
                if((string?)run?["raw"]!=choice.Partner||(string?)run?["signature"]!=signature||
                    run?["original"]?.ToObject<FamiliarBody>() is not FamiliarBody original)throw new InvalidDataException("本人原冒险出发凭据不可读。");
                var source=service.ReadRules(doc,plan,signature);original.Validate(source);
                return read(source,original.Growth,original.Final);
            });
        }
        private static IEnumerable<(string Blessing,int Index,JToken Effect)> SelectedEffects(TrainingCatalog rules,IEnumerable<string> growth,string final)
        {
            foreach(string id in growth.Concat(final.Length==0?Array.Empty<string>():new[]{final}))
            {
                if(!rules.Traits.TryGetValue(id,out var trait))throw new InvalidDataException("原出发祝福在原规则中缺失。");
                for(int i=0;i<trait.Effects.Count;i++)yield return (id,i,trait.Effects[i]);
            }
        }
        private static IReadOnlyList<FamiliarRunEffect> EffectRows(TrainingCatalog rules,IEnumerable<string> growth,string final)
        {
            var rows=new List<FamiliarRunEffect>();
            foreach(var (id,index,e) in SelectedEffects(rules,growth,final))
            {
                var parameters=e["parameters"]?.ToObject<Dictionary<string,string>>()??new Dictionary<string,string>(StringComparer.Ordinal);
                rows.Add(new FamiliarRunEffect(id,index,(string)e["kind"]!,(string?)e["value"]??"",(int?)e["amount"]??0,parameters));
            }
            return rows.AsReadOnly();
        }
        private Result<Unit> Edit(ScopeRef scope,string plan,string intent,Revision expected,string[] input,Action<JObject,TrainingCatalog> mutation)
        {
            var access=Check(scope,plan,true);if(!access.IsSuccess)return Result<Unit>.Failure(access.Error);
            if(!TrainingCatalog.Name(intent)||!service.trainingPlans.TryGetValue(plan,out var rules))return TrainingFail<Unit>(CoreErrorCode.SourceUnavailable,"养成规则或原意图不可用。");
            if(service.TrainingAdventure() is ScopeRef adventure)
            {
                var prior=service.ProtectDeparture(adventure,plan,access.Value);if(!prior.IsSuccess)return prior;
            }
            string key=FamiliarTrainingStore.Key(owner.Provider.Value,intent);var fingerprint=FamiliarTrainingStore.Key(plan,expected.Value,input);
            var result=service.trainingStore!.Write(owner.LocalPlayer,access.Value,plan,key,fingerprint,expected.Value,doc=>{doc["rules"]![rules.Catalog.Signature]=JObject.FromObject(rules.Catalog.Plan);mutation(doc,rules.Catalog);});
            Diag.For(service.log,"familiar.training-edit")?.Write(("provider",owner.Provider.Value),("module",owner.Module.Value),
                ("plan",plan),("scope",scope.InstanceId),("operation",input[0]),("intent",intent),("expected",expected.Value),
                ("result",result.IsSuccess?"Recorded":result.Error.Code.ToString()));
            return result;
        }
        private static void ApplyArchiveName(FamiliarBody body,IEnumerable<FamiliarSpecies> known)
        {
            if(body.Name==body.Partner&&known.FirstOrDefault(x=>x.Partner==body.Partner)?.ArchiveName is string title)body.Name=title;
        }
        private IEnumerable<FamiliarSpecies> ArchiveSpecies(string plan)=>service.declarations.Values
            .Where(x=>x.Spec.ArchivePlan!=null&&x.Provider+"/"+x.Spec.ArchivePlan==plan).Select(x=>x.Spec);
        private FamiliarBody Existing(JObject doc,TrainingCatalog rules,string plan,string partner)
        {
            if(!TrainingCatalog.Name(partner))throw new InvalidDataException("需要真实完整 Partner 编号。");
            string key=rules.Definition(partner)?.FullSpeciesId??partner;
            if(!rules.SpeciesById.ContainsKey(key)&&!ArchiveSpecies(plan).Any(x=>x.Partner==key)&&doc["bodies"]?[key]==null)throw new InvalidDataException("该使魔尚无本人的原选择记录。");
            return FamiliarTrainingStore.Body(doc,key,rules);
        }
        public Result<Unit> Rename(ScopeRef scope,string plan,string partner,string name,Revision expected,string intent)=>
            Edit(scope,plan,intent,expected,new[]{"rename",partner,name},(doc,r)=>{var b=Existing(doc,r,plan,partner);
                string clean=(name??"").Trim();if(clean.Length==0||clean.Length>24||clean.Any(char.IsControl))throw new InvalidDataException("使魔昵称应为1至24个可显示字符。");
                b.Name=clean;FamiliarTrainingStore.Put(doc,b);});
        public Result<Unit> ChooseBlessing(ScopeRef scope,string plan,string partner,string choiceId,string blessingId,Revision expected,string intent)=>
            Edit(scope,plan,intent,expected,new[]{"choose",partner,choiceId,blessingId},(doc,r)=>{var b=Existing(doc,r,plan,partner);
                var offered=b.OfferSource.Length==0?r:service.ReadRules(doc,plan,b.OfferSource);
                if(b.PendingId!=choiceId||!b.Options.Contains(blessingId)||!offered.Traits.TryGetValue(blessingId,out var t)||!offered.Allows(t,b.Partner))
                    throw new InvalidDataException("候选编号、物种或原祝福来源已变更。");
                if(b.At==8)b.Final=blessingId;else b.Growth.Add(blessingId);
                b.PendingId="";b.OfferSource="";b.At=0;b.Options.Clear();r.Offer(b);FamiliarTrainingStore.Put(doc,b);});
        public Result<Unit> Rebirth(ScopeRef scope,string plan,string partner,Revision expected,string intent)=>
            Edit(scope,plan,intent,expected,new[]{"rebirth",partner},(doc,r)=>{var b=Existing(doc,r,plan,partner);
                if(b.Level!=10||b.PendingId!=""||b.Growth.Count<3||b.Final=="")throw new InvalidDataException("使魔需达到10级并完成所有祝福选择。");
                FamiliarTrainingStore.Remember(doc,b,r);
                b.Rebirth=checked(b.Rebirth+1);b.Aptitude=TrainingCatalog.Aptitude(b.Partner,b.Rebirth);b.Level=1;b.Experience=0;b.Growth.Clear();b.Final="";b.Roll=0;b.At=0;b.Options.Clear();
                FamiliarTrainingStore.Put(doc,b);});
        public Result<Unit> ImportOwnLegacy(ScopeRef scope,string plan,byte[] original,Revision expected,string intent)
        {
            if(original==null||original.Length==0||original.Length>2*1024*1024)return TrainingFail<Unit>(CoreErrorCode.InvalidInput,"缺少本人明确选择的旧培养文件。");
            string source=AtomicFileStore.Digest(original);
            return Edit(scope,plan,intent,expected,new[]{"legacy",source},(doc,c)=>ImportRoster(doc,c,original,source));
        }
    }
}
