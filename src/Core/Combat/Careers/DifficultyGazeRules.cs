using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Difficulties;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using HarmonyLib;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class GazeSource
    {
        internal string Provider="",Signature="";
        internal CardGainDifficulty Rule=null!;
        internal long Revision;
        internal readonly HashSet<SessionAccess> Holders=new();
    }
    private readonly Dictionary<(string Provider,string Id),GazeSource> gazeRules=new();
    private sealed partial class Difficulties : ICardGainDifficultyApi
    {
        public Result<Revision> RegisterCardGain(CardGainDifficulty d)=>service.SetGaze(owner,d,null);
        public Result<Revision> UpdateCardGain(CardGainDifficulty d,Revision expected)=>service.SetGaze(owner,d,expected);
        public Result<Unit> WithdrawCardGain(string localId,Revision expected)
        {
            var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
            var key=(owner.Provider.Value,localId);
            if(!service.gazeRules.TryGetValue(key,out var entry)||!entry.Holders.Contains(owner))return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"该模块不持有原个人回合规则。");
            if(entry.Revision!=expected.Value)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"原个人回合规则已更新。");
            service.DropGaze(key,owner);return Result<Unit>.Success(Unit.Value);
        }
    }
    private Result<Revision> SetGaze(SessionAccess owner,CardGainDifficulty d,Revision? expected)
    {
        var ok=owner.CheckContentControl();if(!ok.IsSuccess)return Result<Revision>.Failure(ok.Error);
        bool Tier(CardGainTier t)=>t!=null&&ValidId(t.Buff)&&t.TemporaryCurseAt.Count<=16&&t.TemporaryCurseAt.All(i=>i>0&&i<=10000)&&
            t.TemporaryCurseAt.Distinct().Count()==t.TemporaryCurseAt.Count&&t.CostAt>=0&&t.CostAt<=10000&&t.EndTurnAt>=0&&t.EndTurnAt<=10000;
        if(d==null||!ValidId(d.LocalId)||!ValidId(d.Version)||!ValidId(d.NativeDifficulty)||d.NextCardCost<0||d.NextCardCost>10000||
            d.Tiers.Count<1||d.Tiers.Count>32||d.Tiers.Any(t=>!Tier(t)))return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"个人获牌门槛或原状态无效。");
        var key=(owner.Provider.Value,d.LocalId);gazeRules.TryGetValue(key,out var prior);string hash=RankHash(key.Item1,JsonConvert.SerializeObject(d));
        if(expected.HasValue&&(prior==null||!prior.Holders.Contains(owner)||prior.Revision!=expected.Value.Value))return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"原获牌声明已变更。");
        if(prior!=null&&prior.Signature!=hash&&!expected.HasValue)return Result<Revision>.Failure(CoreErrorCode.Conflict,"另一份不同内容的原声明已经存在。");
        if(prior==null||prior.Signature!=hash)
        {
            var current=new GazeSource{Provider=key.Item1,Rule=d,Signature=hash,Revision=++hardVersion};
            if(prior!=null)current.Holders.UnionWith(prior.Holders);gazeRules[key]=prior=current;
        }
        if(prior.Holders.Add(owner))owner.OnClose(()=>DropGaze(key,owner));return Result<Revision>.Success(new Revision(prior.Revision));
    }
    private void DropGaze((string Provider,string Id) key,SessionAccess owner)
    {if(gazeRules.TryGetValue(key,out var rule)&&rule.Holders.Remove(owner)&&rule.Holders.Count==0)gazeRules.Remove(key);}
    private void AttachGaze(Harmony hooks)
    {
        hooks.Patch(AccessTools.Method(typeof(Witch.UI.Window.FightUI),"CreateCardItemInternal",new[]{typeof(DataConfig)}),
            prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(BeforeGazeCard)),finalizer:new HarmonyMethod(typeof(CareerRuleService),nameof(AfterGazeCard)));
        hooks.Patch(AccessTools.Method(typeof(EventCenter),"EventTrigger",new[]{typeof(string),typeof(bool)}),
            prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(ObserveGazeCard)));
        foreach(string name in new[]{"RandomAddCard","RandomAddCardByTag","AddCard","AddCardByData","AddCardById"})
            hooks.Patch(AccessTools.Method(typeof(ScriptExecutor),"$Rougamo_"+name),
                prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(BeforeGazePile)),finalizer:new HarmonyMethod(typeof(CareerRuleService),nameof(AfterGazePile)));
        hooks.Patch(AccessTools.Method(typeof(ScriptExecutor),"$Rougamo_AddFakeCard"),
            prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(BeforeGazeFake)),finalizer:new HarmonyMethod(typeof(CareerRuleService),nameof(AfterGazePile)));
        hooks.Patch(AccessTools.Method(typeof(ScriptExecutor),nameof(ScriptExecutor.AddCardToFightManager)),
            prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(BeforeGazeMaterial)),finalizer:new HarmonyMethod(typeof(CareerRuleService),nameof(AfterGazePile)));
        network.Ticked+=TickGaze;scopes.Released+=ReleaseGazeBattle;
    }
    private void CloseGaze()
    {network.Ticked-=TickGaze;scopes.Released-=ReleaseGazeBattle;foreach(var scope in gazeTurns.Keys.ToArray())ReleaseGaze(scope);gazeIncumbents.Clear();gazeRules.Clear();}
}
