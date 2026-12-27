using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class OpeningBinding
    {
        internal FamiliarTraitBinding Spec=null!;internal long Revision;
        internal string Key="",Signature="";internal readonly HashSet<SessionAccess> Holders=new();
    }
    private sealed class TrainingLoadout
    {
        public string Run="",Choice="",Player="",Profile="",Partner="",Catalog="",Signature="";
        public int Level,Rebirth,Aptitude;
        public string[] Growth=Array.Empty<string>();public string Final="";
        internal string Identity()=>FamiliarTrainingStore.Key(Run,Choice,Player,Profile,Partner,Catalog,Signature,Level,Rebirth,Aptitude,Growth,Final);
        internal string Field=>"Aura.Familiar.Loadout/1/"+FamiliarTrainingStore.Key(Player,Choice,Catalog);
    }
    private readonly Dictionary<(string Plan,string Effect),OpeningBinding> openingBindings=new();
    private readonly Dictionary<(ScopeRef Scope,string Plan),NetworkTicket> loadingAwards=new();
    private readonly Dictionary<(ScopeRef Scope,string Plan),int> awardAttempts=new();
    private readonly HashSet<(ScopeRef Scope,string Plan)> sentLoadouts=new();
    private readonly Dictionary<(ScopeRef Scope,string Plan),TrainingLoadout> originalAwardInputs=new();
    private long openingRevision;
    private Selection? OpeningCandidate(SaveInfo save,RoleTable role,FightManager fight)
    {
        string member=role.Id;
        if(fight.TempRoleList?.ContainsKey(member)!=true||GameServer.Instance?.LobbyInfo?.AddedPlayers.Any(x=>x.Id==member)!=true||
            CandidateFamiliar(member) is not string operation)return null;
        string? raw=null;
        if(role.SpecialVarMap.TryGetValue(ModeChoice,out string mode)&&mode==ConfirmedModeChoice?.Invoke(member))raw=mode;
        else if(role.SpecialVarMap.TryGetValue(Pending,out string pending))raw=JsonConvert.DeserializeObject<Selection>(pending)?.Partner;
        if(raw==null||!FromTable(raw,out var blessing)||Hash("familiar",RunId(save),member,raw,blessing)!=operation)return null;
        return new Selection{Player=member,Run=RunId(save),Partner=raw,Bless=blessing,Operation=operation,
            Training=trainingPlans.ToDictionary(k=>k.Key,k=>k.Value.Catalog.Signature,StringComparer.Ordinal)};
    }
    private void FreezeOpeningBindings(OriginalFamiliar receiver,Selection choice)
    {
        if(choice.Training==null)return;
        foreach(var binding in openingBindings.Values.OrderBy(v=>v.Key,StringComparer.Ordinal))
        {
            if(!choice.Training.TryGetValue(binding.Spec.Plan,out string signature))continue;
            if(!sourceHistory.TryGetValue(signature,out var catalog))
            {
                if(trainingStore==null||!host.HasLocalPlayer||OwnProfile is not string profile)continue;
                var restored=trainingStore.Read(host.LocalPlayer,profile,binding.Spec.Plan,(doc,_)=>ReadRules(doc,binding.Spec.Plan,signature));
                if(!restored.IsSuccess){Report(receiver.Member,"opening "+binding.Key+" "+restored.Error.Message);continue;}
                catalog=restored.Value;
            }
            receiver.OriginalTraining.Add(binding);
            bool card=binding.Spec.Benefit is FamiliarOpeningBenefit.Generate or FamiliarOpeningBenefit.GenerateTagged;
            var names=binding.Spec.Options.Where(v=>v.Benefit==FamiliarPersonalBenefit.Status).Select(v=>v.Definition);
            if(card||binding.Spec.Benefit is FamiliarOpeningBenefit.Status or FamiliarOpeningBenefit.RandomEnemyStatus)
                names=names.Concat(catalog.Traits.Values.SelectMany(t=>t.Effects).Where(e=>(string?)e["kind"]==binding.Spec.EffectKind)
                    .Select(e=>(string?)e["value"]??""));
            foreach(var name in names.Where(v=>Key(v)).Distinct(StringComparer.Ordinal))
                try{receiver.OpeningSources[(binding.Key,name)]=card?benefits.OpeningCardVersion(name):benefits.OpeningBuffVersion(name);}
                catch(Exception e){Report(receiver.Member,"opening "+binding.Key+" "+name+" "+e.GetBaseException().Message);}
        }
    }
    private Result<Revision> BindOpening(SessionAccess owner,FamiliarTraitBinding b,Revision? expected)
    {
        var ok=owner.CheckContentControl();if(!ok.IsSuccess)return Result<Revision>.Failure(ok.Error);
        if(b==null||!PlanId(b.Plan)||!b.Plan.StartsWith(owner.Provider.Value+"/",StringComparison.Ordinal)||!TrainingCatalog.Name(b.EffectKind)||
            !TrainingCatalog.Name(b.Version)||!Enum.IsDefined(typeof(FamiliarOpeningBenefit),b.Benefit)||!ValidOpeningOptions(b))
            return TrainingFail<Revision>(CoreErrorCode.InvalidInput,"开场收益必须属于本提供者的具体培养表。");
        var key=(b.Plan,b.EffectKind);openingBindings.TryGetValue(key,out var old);
        string signature=FamiliarTrainingStore.Key(b.Plan,b.EffectKind,b.Version,b.Benefit);
        if(b.Options.Count>0)signature=FamiliarTrainingStore.Key(signature,b.Options.Select(o=>new[]{o.Benefit.ToString(),o.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture),o.Definition}).ToArray());
        if(expected.HasValue&&old?.Revision!=expected.Value.Value)return TrainingFail<Revision>(CoreErrorCode.StaleRevision,"开场收益规则已更新。");
        if(expected.HasValue&&!old!.Holders.Contains(owner))return TrainingFail<Revision>(CoreErrorCode.NotAuthorized,"本模块没有持有原收益规则。");
        if(old!=null&&old.Signature!=signature&&!expected.HasValue)return TrainingFail<Revision>(CoreErrorCode.Conflict,"同一养成效果已有不同声明。");
        var rule=old?.Signature==signature?old:new OpeningBinding{Spec=b,Signature=signature,Key=b.Plan+"/"+b.EffectKind,Revision=++openingRevision};
        if(old!=null&&!ReferenceEquals(rule,old))rule.Holders.UnionWith(old.Holders);
        openingBindings[key]=rule;if(rule.Holders.Add(owner))owner.OnClose(()=>DropOpening(key,owner));return Result<Revision>.Success(new Revision(rule.Revision));
    }
    private void DropOpening((string,string) key,SessionAccess owner)
    {if(openingBindings.TryGetValue(key,out var value)&&value.Holders.Remove(owner)&&value.Holders.Count==0)openingBindings.Remove(key);}
    private Result<Unit> WithdrawOpening(SessionAccess owner,string plan,string kind,Revision expected)
    {
        var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
        if(!openingBindings.TryGetValue((plan,kind),out var value)||!value.Holders.Contains(owner))return TrainingFail<Unit>(CoreErrorCode.NotAuthorized,"本模块没有持有这项收益。");
        if(value.Revision!=expected.Value)return TrainingFail<Unit>(CoreErrorCode.StaleRevision,"原收益修订不符。");
        DropOpening((plan,kind),owner);return Trained();
    }
    private void ConfigureTrainingAwards(OperationCoordinator ops)
    {
        RegisterProgramReceiver(ops);
        RegisterAttackReceiver(ops);
        ConfigureEchoFailure(ops);
        var registered=commands.RegisterNetworkAction<TrainingLoadout>(new NetworkActionSpec("FamiliarTrainingAdmission",1,ScopeKind.Adventure,NetworkInitiator.RoomMember,
            "Familiar.OriginalLoadout.v1","Familiar.SealLoadout.v1","Familiar.Admission.v1"),c=>SealLoadout(c.Player.Id,c.Payload,false),(stage,c)=>{
                var write=ops.StageNativeStep(host,stage,"familiar/loadout/"+c.Payload.Identity(),()=>SealLoadout(c.Player.Id,c.Payload,false),()=>
                {var complete=SealLoadout(c.Player.Id,c.Payload,true);if(!complete.IsSuccess)throw new InvalidDataException(complete.Error.Message);});
                return write.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Identity()):Result<string>.Failure(write.Error);
            });
        if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
        scopes.Released+=CloseTrainingAwards;
    }
    private void CloseTrainingAwards(ScopeRef scope)
    {
        foreach(var k in loadingAwards.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())loadingAwards.Remove(k);
        foreach(var k in awardAttempts.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())awardAttempts.Remove(k);
        sentLoadouts.RemoveWhere(x=>x.Scope.Equals(scope));
        foreach(var k in originalAwardInputs.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())originalAwardInputs.Remove(k);
    }
    private void DisposeTrainingAwards(){scopes.Released-=CloseTrainingAwards;loadingAwards.Clear();awardAttempts.Clear();sentLoadouts.Clear();originalAwardInputs.Clear();openingBindings.Clear();}
    private void SendTrainingLoadout(ScopeRef adventure,Selection choice,string plan,string signature,string profile)
    {
        var slot=(adventure,plan);if(sentLoadouts.Contains(slot))return;
        if(loadingAwards.TryGetValue(slot,out var ticket))
        {
            var received=commands.GetNetworkResult(ticket);if(received.IsSuccess&&received.Value.Status==OperationStatus.Committed){sentLoadouts.Add(slot);return;}
            if(received.IsSuccess&&received.Value.Status==OperationStatus.Accepted)return;
            loadingAwards.Remove(slot);awardAttempts.TryGetValue(slot,out int previous);awardAttempts[slot]=previous+1;
        }
        var proof=trainingStore!.Read(host.LocalPlayer,profile,plan,(doc,_)=>
        {
            var original=FamiliarTrainingStore.ReadRun(doc,choice.Operation)??throw new InvalidDataException("本人原冒险的使魔快照不存在。");
            var b=original["original"]?.ToObject<FamiliarBody>()??throw new InvalidDataException("本人期初培养状态缺失。");
            if((string?)original["raw"]!=choice.Partner||(string?)original["signature"]!=signature)throw new InvalidDataException("本人入场来源与当前准入不匹配。");
            b.Validate(ReadRules(doc,plan,signature));
            return new TrainingLoadout{Run=choice.Run,Choice=choice.Operation,Player=host.LocalPlayer.Id,Profile=profile,Partner=choice.Partner,Catalog=plan,Signature=signature,
                Level=b.Level,Rebirth=b.Rebirth,Aptitude=b.Aptitude,Growth=b.Growth.ToArray(),Final=b.Final};
        });
        if(!proof.IsSuccess){TrainingProblem(proof.Error.Message);return;}
        var m=proof.Value;
        originalAwardInputs[slot]=m;
        if(scopes.IsAuthority&&(!network.CurrentMembership.Connected||network.CurrentMembership.IsHost))
        {var result=SealLoadout(choice.Player,m,true);if(result.IsSuccess)sentLoadouts.Add(slot);else TrainingProblem(result.Error.Message);return;}
        awardAttempts.TryGetValue(slot,out int attempt);
        var submitted=commands.SubmitNetworkAction(new NetworkActionRequest<TrainingLoadout>("Core/FamiliarTrainingAdmission",1,adventure,"familiar/loadout/"+m.Identity()+"/"+attempt,m));
        if(submitted.IsSuccess)loadingAwards[slot]=submitted.Value;
    }
    private Result<Unit> SealLoadout(string member,TrainingLoadout p,bool write)
    {
        try
        {
            if(p==null||!scopes.IsAuthority||WalletNative.CurrentSave() is not SaveInfo save||p.Player!=member||p.Profile!=member||!PlanId(p.Catalog)||
                (member!=host.LocalPlayer.Id&&!network.CurrentMembership.Members.Contains(member))||Stored(save,member) is not Selection original||
                original.Run!=p.Run||original.Partner!=p.Partner||original.Operation!=p.Choice||original.Training==null||!original.Training.TryGetValue(p.Catalog,out string signed)||signed!=p.Signature)
                return TrainingFail<Unit>(CoreErrorCode.NotAuthorized,"原房间玩家、选择或规则不匹配。");
            string json=JsonConvert.SerializeObject(p);
            if(save.GameVars.TryGetValue(p.Field,out var existing))
            {
                if(existing!=json)return TrainingFail<Unit>(CoreErrorCode.Conflict,"该成员本局已有不同的入场祝福。");
                return (string?)WalletNative.ReadAdventure(save).Data["GameVars"]?[p.Field]==json?Trained():TrainingFail<Unit>(CoreErrorCode.NeedsReconciliation,"房主原档尚不能证明该入场祝福。");
            }
            if(!sourceHistory.TryGetValue(signed,out var r)||p.Level<1||p.Level>10||p.Rebirth<0||p.Aptitude<0||p.Aptitude>100||
                p.Growth==null||p.Growth.Length>new[]{2,4,6}.Count(x=>x<=p.Level)||p.Growth.Distinct().Count()!=p.Growth.Length||p.Final==null||
                p.Growth.Any(x=>!r.Traits.TryGetValue(x,out var t)||t.Category!="growth"||t.RequiredLevel>p.Level||!r.Allows(t,p.Partner))||
                p.Final!=""&&(p.Level<8||!r.Traits.TryGetValue(p.Final,out var final)||final.Category=="growth"||!r.Allows(final,p.Partner)))
                return TrainingFail<Unit>(CoreErrorCode.Conflict,"原种族、等级或已选祝福与原表不匹配。");
            if(write)
            {
                save.GameVars[p.Field]=json;
                try{NativeAdventureSave.Write(save);if((string?)WalletNative.ReadAdventure(save).Data["GameVars"]?[p.Field]!=json)throw new InvalidDataException("房主未能保存入场祝福。");}
                catch{save.GameVars.Remove(p.Field);throw;}
            }
            return Trained();
        }
        catch(Exception e){TrainingProblem(e.GetBaseException().Message);return TrainingFail<Unit>(CoreErrorCode.NeedsReconciliation,"等待原存档的养成准入。");}
    }
    private void IssueOpeningTraining(FamiliarFight field,OriginalFamiliar owner)
    {
        if(owner.OpeningExpired||owner.OriginalTraining.Count==0||!CurrentBattle(field))return;
        if(field.Original.fightType is FightType.Enemy or FightType.Partner or FightType.OtherTurn or FightType.Win or FightType.Escape or FightType.Loss)
        {owner.OpeningExpired=true;return;}
        var signed=Stored(field.Save,owner.Member);if(signed==null||signed.Operation!=owner.Choice||signed.Training==null)return;
        foreach(var group in owner.OriginalTraining.GroupBy(x=>x.Spec.Plan))
        {
            if(!signed.Training.TryGetValue(group.Key,out string digest)||!sourceHistory.TryGetValue(digest,out var rules))continue;
            var load=OriginalTrainingLoadout(field,owner,signed,group.Key,digest);if(load==null)continue;
            var rulesByKind=group.ToDictionary(x=>x.Spec.EffectKind,StringComparer.Ordinal);
            foreach(string id in load.Growth.Concat(load.Final==""?Array.Empty<string>():new[]{load.Final}))
            {
                if(!rules.Traits.TryGetValue(id,out var trait))continue;
                for(int index=0;index<trait.Effects.Count;index++)
                {
                    var effect=trait.Effects[index];string kind=(string?)effect["kind"]??"";
                    if(!rulesByKind.TryGetValue(kind,out var binding))continue;
                    int amount=(int?)effect["amount"]??0;string buff=(string?)effect["value"]??"";
                    string order=FamiliarTrainingStore.Key("familiar-true-opening",field.Scope.InstanceId,owner.Choice,load.Identity(),id,index,binding.Signature);
                    if(amount<=0||owner.OpenedBenefits.Contains(order))continue;
                    var body=benefits.CaptureBenefitBody(field.Scope,owner.Member,binding.Key);
                    if(body==null||body.Body.CurHp<=0||body.Body.state==IStatusManager.State.Dead)continue;
                    owner.Body??=body.Body;if(!ReferenceEquals(body.Body,owner.Body))continue;
                    if(IssueOpening(field,owner,body,binding,effect,buff,amount,order))owner.OpenedBenefits.Add(order);
                }
            }
        }
    }
    private static TrainingLoadout? OriginalTrainingLoadout(FamiliarFight field,OriginalFamiliar owner,Selection signed,string plan,string digest)
    {
        if(owner.OpeningLoadouts.TryGetValue(plan,out var cached))return cached;
        var key=new TrainingLoadout{Player=owner.Member,Choice=owner.Choice,Catalog=plan};
        if(!field.Save.GameVars.TryGetValue(key.Field,out string raw)||(string?)WalletNative.ReadAdventure(field.Save).Data["GameVars"]?[key.Field]!=raw)return null;
        var load=JsonConvert.DeserializeObject<TrainingLoadout>(raw);
        if(load==null||load.Choice!=owner.Choice||load.Player!=owner.Member||load.Profile!=owner.Member||load.Signature!=digest||
            load.Run!=signed.Run||load.Partner!=owner.Partner||load.Catalog!=plan)return null;
        owner.OpeningLoadouts[plan]=load;return load;
    }
}
