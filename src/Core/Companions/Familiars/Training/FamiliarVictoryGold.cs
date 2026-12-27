using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class VictoryRule
    {
        internal FamiliarVictoryGoldRule Spec=null!;
        internal long Revision;
        internal readonly HashSet<SessionAccess> Owners=new();
    }
    private sealed class VictoryPlan
    {
        public string Catalog="",Source="",Version="";
        [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public string? Unavailable;
        public SortedDictionary<string,int> Amounts=new(StringComparer.Ordinal);
        [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public BoxTerms[]? Blessings;
    }
    private sealed class VictoryTerms
    {
        public string Player="",Choice="",Run="",Partner="";
        public List<VictoryPlan> Plans=new();
        [JsonIgnore] internal readonly List<(string Plan,string Reason)> Invalid=new();
    }
    private CardWalletService? victoryWallets;
    private readonly Dictionary<(string Plan,string Kind),VictoryRule> victoryGoldRules=new();
    private readonly HashSet<(ScopeRef Scope,string Encounter,string Member)> admittedVictoryAwards=new();
    private readonly HashSet<(ScopeRef Scope,string Encounter,string Member,string Plan)> settledVictoryPlans=new();
    private readonly Dictionary<(ScopeRef Scope,string Encounter,string Member,string Plan),string> victoryProblems=new();
    private long victoryRevision;
    internal void ConfigureVictoryWallet(CardWalletService wallet)
    {
        victoryWallets=wallet;wallet.VerifyVictoryGold=VerifyOriginalVictory;
        scopes.Released+=ReleaseVictoryAwards;
    }
    private void ReleaseVictoryAwards(ScopeRef s)
    {
        admittedVictoryAwards.RemoveWhere(k=>k.Scope.Equals(s));settledVictoryPlans.RemoveWhere(k=>k.Scope.Equals(s));
        foreach(var k in victoryProblems.Keys.Where(k=>k.Scope.Equals(s)).ToArray())victoryProblems.Remove(k);
    }
    private void VictoryProblem((ScopeRef,string,string,string) key,string reason)
    {
        if(victoryProblems.TryGetValue(key,out var last)&&last==reason)return;
        victoryProblems[key]=reason;Diag.For(log, "familiar.victory-gold-pending")?.Write(
            ("encounter", key.Item2), ("player", key.Item3), ("plan", key.Item4),
            ("reason", reason));
    }
    private Result<Revision> BindVictoryGold(SessionAccess owner,FamiliarVictoryGoldRule spec,Revision? expected)
    {
        var permitted=owner.CheckContentControl();if(!permitted.IsSuccess)return Result<Revision>.Failure(permitted.Error);
        if(spec==null||!PlanId(spec.Plan)||!spec.Plan.StartsWith(owner.Provider.Value+"/",StringComparison.Ordinal)||
            !TrainingCatalog.Name(spec.EffectKind)||!TrainingCatalog.Name(spec.Version))
            return TrainingFail<Revision>(CoreErrorCode.InvalidInput,"胜利收益必须来自本提供者的具名培养表。");
        var key=(spec.Plan,spec.EffectKind);victoryGoldRules.TryGetValue(key,out var prior);
        if(expected.HasValue&&prior?.Revision!=expected.Value.Value)return TrainingFail<Revision>(CoreErrorCode.StaleRevision,"胜利收益声明已经改变。");
        if(expected.HasValue&&!prior!.Owners.Contains(owner))return TrainingFail<Revision>(CoreErrorCode.NotAuthorized,"本模块未持有该胜利收益。");
        if(!expected.HasValue&&prior!=null&&prior.Spec.Version!=spec.Version)return TrainingFail<Revision>(CoreErrorCode.Conflict,"同一效果已有不同的胜利收益版本。");
        var rule=prior?.Spec.Version==spec.Version?prior:new VictoryRule{Spec=spec,Revision=++victoryRevision};
        if(prior!=null&&!ReferenceEquals(prior,rule))rule.Owners.UnionWith(prior.Owners);
        victoryGoldRules[key]=rule;
        if(rule.Owners.Add(owner))owner.OnClose(()=>ReleaseVictoryHolder(key,owner));
        return Result<Revision>.Success(new Revision(rule.Revision));
    }
    private void ReleaseVictoryHolder((string,string) key,SessionAccess owner)
    {if(victoryGoldRules.TryGetValue(key,out var r)&&r.Owners.Remove(owner)&&r.Owners.Count==0)victoryGoldRules.Remove(key);}
    private Result<Unit> DropVictoryGold(SessionAccess owner,string plan,string kind,Revision expected)
    {
        var allowed=owner.CheckControl();if(!allowed.IsSuccess)return allowed;
        if(!victoryGoldRules.TryGetValue((plan,kind),out var r)||!r.Owners.Contains(owner))return TrainingFail<Unit>(CoreErrorCode.NotAuthorized,"本模块没有持有该胜利收益。");
        if(r.Revision!=expected.Value)return TrainingFail<Unit>(CoreErrorCode.StaleRevision,"胜利收益声明已经改变。");
        ReleaseVictoryHolder((plan,kind),owner);return Trained();
    }
    private string? FreezeVictoryRules(SaveInfo save,string member,string choice)
    {
        if(victoryGoldRules.Count==0&&victoryBlessingRules.Count==0||!save.roleTable.TryGetValue(member,out var role)||FightManager.Instance is not FightManager fight||fight.IsFake)return null;
        var selected=Stored(save,member)??OpeningCandidate(save,role,fight);
        if(selected?.Training==null||selected.Operation!=choice||selected.Player!=member)return null;
        var terms=new VictoryTerms{Player=member,Choice=choice,Run=selected.Run,Partner=selected.Partner};
        foreach(var planKey in victoryGoldRules.Keys.Select(k=>k.Plan).Concat(victoryBlessingRules.Keys.Select(k=>k.Plan)).Distinct(StringComparer.Ordinal).OrderBy(s=>s,StringComparer.Ordinal))
        {
            if(!selected.Training.TryGetValue(planKey,out var signed)||!sourceHistory.TryGetValue(signed,out var rules))continue;
            var declarations=victoryGoldRules.Values.Where(x=>x.Spec.Plan==planKey).OrderBy(x=>x.Spec.EffectKind,StringComparer.Ordinal).ToArray();
            var kinds=new HashSet<string>(declarations.Select(x=>x.Spec.EffectKind),StringComparer.Ordinal);
            var original=new VictoryPlan{Catalog=planKey,Source=signed,Version=FamiliarTrainingStore.Key(planKey,signed,
                declarations.Select(d=>new[]{d.Spec.EffectKind,d.Spec.Version}).ToArray())};
            original.Blessings=TermsForBox(planKey,rules);
            try
            {
                foreach(var trait in rules.Traits.Values)
                {
                    int amount=trait.Effects.Where(e=>kinds.Contains((string?)e["kind"]??"")).Sum(e=>Math.Max(0,(int?)e["amount"]??0));
                    if(amount>0)original.Amounts.Add(trait.Id,amount);
                }
            }
            catch(Exception e){original.Amounts.Clear();original.Unavailable=e.GetBaseException().GetType().Name;}
            if(original.Amounts.Count>0||original.Blessings!=null||original.Unavailable!=null)terms.Plans.Add(original);
        }
        if(terms.Plans.Count==0)return null;
        return JsonConvert.SerializeObject(terms);
    }
    private static VictoryTerms OriginalWin(WalletNativeFile disk,string encounter,string player,string choice,string originalHost)
    {
        string row=WalletNative.Marker(disk.Data["GameVars"],"Aura.Core.CompanionGrowth.Encounter/"+encounter)??
            throw new InvalidDataException("原冒险尚未保存本场胜利。");
        var actual=JObject.Parse(row,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
        string name=(string?)disk.Data["Name"]??"",created=(string?)disk.Data["CreatedTime"]??"";
        if((string?)actual["Id"]!=encounter||(string?)actual["Host"]!=originalHost||(string?)actual["State"]!="Win"||
            !Key(name)||!Key(created)||(string?)actual["Save"]!=Hash(originalHost,name,created)||
            actual["Winners"] is not JArray winners||!winners.Values<string>().Contains(player,StringComparer.Ordinal)||
            (string?)actual["FamiliarSeats"]?[player]!=choice||(string?)actual["FamiliarCandidates"]?[player]!=choice||
            (string?)actual["FamiliarGoldSources"]?[player] is not string raw)throw new InvalidDataException("原胜利、参战成员或开场收益凭据不匹配。");
        var record=JObject.Parse(raw,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
        var terms=new VictoryTerms{Player=(string?)record["Player"]??"",Choice=(string?)record["Choice"]??"",
            Run=(string?)record["Run"]??"",Partner=(string?)record["Partner"]??""};
        if(terms.Choice!=choice||terms.Player!=player||terms.Run!=Hash(name,created)||!Key(terms.Partner)||record["Plans"] is not JArray plans)
            throw new InvalidDataException("原战斗的胜利条款不完整。");
        foreach(var group in plans.Select((value,index)=>(Value:value,Key:value is JObject item&&item["Catalog"]?.Type==JTokenType.String?(string)item["Catalog"]!:"#"+index))
            .GroupBy(x=>x.Key,StringComparer.Ordinal))
        {
            try
            {
                if(!PlanId(group.Key)||group.Count()!=1)throw new InvalidDataException("胜利来源身份无效或重复。");
                var p=group.First().Value.ToObject<VictoryPlan>();
                if(p==null||p.Unavailable!=null||p.Catalog!=group.Key||!Signed(p.Version)||!Signed(p.Source)||p.Amounts==null||p.Amounts.Any(x=>!Key(x.Key)||x.Value<=0))
                    throw new InvalidDataException("胜利来源的原规则或金额无效。");
                terms.Plans.Add(p);
            }
            catch(Exception error){terms.Invalid.Add((group.Key,error.GetBaseException().Message));}
        }
        return terms;
    }
    private static TrainingLoadout OriginalVictoryLoadout(WalletNativeFile disk,VictoryTerms terms,VictoryPlan plan)
    {
        var key=new TrainingLoadout{Player=terms.Player,Choice=terms.Choice,Catalog=plan.Catalog};
        string raw=WalletNative.Marker(disk.Data["GameVars"],key.Field)??throw new InvalidDataException("原冒险尚未持久保存本人出发时的祝福。");
        var load=JsonConvert.DeserializeObject<TrainingLoadout>(raw);
        if(load==null||load.Player!=terms.Player||load.Profile!=terms.Player||load.Choice!=terms.Choice||load.Partner!=terms.Partner||
            load.Run!=terms.Run||load.Catalog!=plan.Catalog||load.Signature!=plan.Source||load.Growth==null||load.Final==null||load.Growth.Length>3||
            load.Growth.Distinct(StringComparer.Ordinal).Count()!=load.Growth.Length)throw new InvalidDataException("原个人出发票不属于本次胜利。");
        return load;
    }
    private static (int Gold,string Signature) OriginalAmount(WalletNativeFile disk,VictoryTerms terms,VictoryPlan plan)
    {
        var load=OriginalVictoryLoadout(disk,terms,plan);
        var selected=load.Growth.Append(load.Final);
        int amount=selected.Sum(id=>plan.Amounts.TryGetValue(id,out int value)?value:0);
        return (amount,FamiliarTrainingStore.Key("victory",load.Identity(),plan,amount));
    }
    private static bool VerifyOriginalVictory(WalletNativeFile disk,WalletOrder wallet)
    {
        if(wallet.VictoryChoice==null||wallet.VictoryPlan==null)return false;
        var terms=OriginalWin(disk,wallet.SettlementOperation,wallet.Actor,wallet.VictoryChoice,wallet.Host);
        var plan=terms.Plans.SingleOrDefault(p=>p.Catalog==wallet.VictoryPlan);if(plan==null)return false;
        var proof=OriginalAmount(disk,terms,plan);return proof.Gold==wallet.Gold&&proof.Signature==wallet.Version;
    }
    private void ReconcileVictoryGold(ScopeRef adventure)
    {
        if(victoryWallets==null||victories==null||!host.HasLocalPlayer||!scopes.IsLive(adventure)||WalletNative.CurrentSave() is not SaveInfo save)return;
        var winners=victories.PendingFamiliarGold(adventure,host.LocalPlayer.Id).Where(w=>!admittedVictoryAwards.Contains((adventure,w.Encounter,w.Player))).ToArray();
        if(winners.Length==0)return;
        var disk=WalletNative.ReadAdventure(save);
        foreach(var w in winners)
            try
            {
                var terms=OriginalWin(disk,w.Encounter,w.Player,w.Choice,host.LocalPlayer.Id);
                bool complete=terms.Invalid.Count==0;
                foreach(var error in terms.Invalid)VictoryProblem((adventure,w.Encounter,w.Player,error.Plan),error.Reason);
                foreach(var plan in terms.Plans)
                {
                    var key=(adventure,w.Encounter,w.Player,plan.Catalog);
                    if(settledVictoryPlans.Contains(key))continue;
                    try
                    {
                        var proof=OriginalAmount(disk,terms,plan);
                        if(proof.Gold>0)victoryWallets.AdmitVictoryGold(save,w.Player,plan.Catalog,w.Choice,proof.Signature,w.Encounter,proof.Gold);
                        AdmitWinPrizes(disk,terms,plan,w.Encounter,w.Player);
                        settledVictoryPlans.Add(key);victoryProblems.Remove(key);
                    }
                    catch(Exception error){complete=false;VictoryProblem(key,error.GetBaseException().Message);}
                }
                if(complete)admittedVictoryAwards.Add((adventure,w.Encounter,w.Player));
            }
            catch(Exception ex){VictoryProblem((adventure,w.Encounter,w.Player,""),ex.GetBaseException().Message);}
    }
}
