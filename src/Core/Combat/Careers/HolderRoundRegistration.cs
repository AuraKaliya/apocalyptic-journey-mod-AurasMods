using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using HarmonyLib;
using Witch.UI;
using Witch.Core;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class RoundConversion
    {
        internal HolderRoundConversion Spec=null!;
        internal long Revision;
        internal string Signature="";
        internal readonly HashSet<SessionAccess> Holders=new();
    }
    private readonly Dictionary<(string Provider,string Id),RoundConversion> holderRules=new();
    private long holderRuleRevision;
    internal Func<string,string>? RoundStatusPublication;
    internal Func<StatusManager,bool>? ConvertedOpponent;
    private sealed class HolderApi : IHolderRoundStatusApi
    {
        private readonly CareerRuleService host;private readonly SessionAccess actor;
        internal HolderApi(CareerRuleService host,SessionAccess actor){this.host=host;this.actor=actor;}
        public Result<Revision> Register(HolderRoundConversion rule)=>host.SetHolderRule(actor,rule,null);
        public Result<Revision> Update(HolderRoundConversion rule,Revision expected)=>host.SetHolderRule(actor,rule,expected);
        public Result<Unit> Withdraw(string id,Revision expected)
        {
            var grant=actor.CheckControl();if(!grant.IsSuccess)return grant;
            if(!host.holderRules.TryGetValue((actor.Provider.Value,id),out var prior)||!prior.Holders.Contains(actor))
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"该模块没有持有此回合状态规则。");
            if(prior.Revision!=expected.Value)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"回合状态规则已换版。");
            host.DropHolderRule((actor.Provider.Value,id),actor);return Result<Unit>.Success(Unit.Value);
        }
    }
    internal IHolderRoundStatusApi BindHolderStatuses(SessionAccess session)=>new HolderApi(this,session);
    private Result<Revision> SetHolderRule(SessionAccess actor,HolderRoundConversion spec,Revision? expected)
    {
        var auth=actor.CheckContentControl();if(!auth.IsSuccess)return Result<Revision>.Failure(auth.Error);
        if(spec==null||!ValidId(spec.Id)||!ValidId(spec.Version)||!ValidId(spec.RequiredStatus)||!ValidId(spec.ReadStatus)||!ValidId(spec.GrantedStatus)||spec.Divisor<1)
            return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"需要完整的持有、取层、授予状态和正除数。");
        string signature=RankHash(actor.Provider.Value,spec.Id,spec.Version,spec.RequiredStatus,spec.ReadStatus,spec.GrantedStatus,spec.Divisor);
        var key=(actor.Provider.Value,spec.Id);holderRules.TryGetValue(key,out var prior);
        if(expected.HasValue&&(prior?.Revision!=expected.Value.Value||!prior.Holders.Contains(actor)))
            return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"回合规则修订或持有模块不符。");
        if(!expected.HasValue&&prior!=null&&prior.Signature!=signature)return Result<Revision>.Failure(CoreErrorCode.Conflict,"该规则已有不同声明。");
        if(prior?.Signature!=signature)
        {
            var replacement=new RoundConversion{Signature=signature,Spec=spec,Revision=++holderRuleRevision};
            if(prior!=null)replacement.Holders.UnionWith(prior.Holders);
            holderRules[key]=prior=replacement;
        }
        if(prior.Holders.Add(actor))actor.OnClose(()=>DropHolderRule(key,actor));
        return Result<Revision>.Success(new Revision(prior.Revision));
    }
    private void DropHolderRule((string,string) key,SessionAccess actor)
    {if(holderRules.TryGetValue(key,out var r)&&r.Holders.Remove(actor)&&r.Holders.Count==0)holderRules.Remove(key);}
    private Harmony? holderPatches;
    private IDisposable? holderProjection;
    private void AttachHolderRounds()
    {
        var h=new Harmony("Aura.Core.HolderRoundConversion");
        try
        {
            h.Patch(AccessTools.Method(typeof(Fight_PlayerTurn),"$Rougamo_Init"),prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(ArmHolderPlayer)),
                finalizer:new HarmonyMethod(typeof(CareerRuleService),nameof(RestoreHolderPlayer)));
            h.Patch(AccessTools.Method(typeof(UIManager),nameof(UIManager.ShowTip),new[]{typeof(string),typeof(Action)}),
                prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(BindHolderTip)){priority=Priority.Last});
            HarmonyMethod Last(string name)=>new HarmonyMethod(typeof(CareerRuleService),name){priority=Priority.Last,after=new[]{"Aura.Core.OriginalRoundEnds"}};
            h.Patch(AccessTools.Method(typeof(FightManager),nameof(FightManager.DOAllAction)),postfix:Last(nameof(TrackHolderSchedule)));
            h.Patch(AccessTools.Method(typeof(FightManager),nameof(FightManager.DoAction),new[]{typeof(FightObject)}),postfix:Last(nameof(TrackHolderSlot)));
            h.Patch(AccessTools.Method(typeof(OtherObj),nameof(OtherObj.DoAction)),postfix:Last(nameof(WatchOtherHolder)));
            h.Patch(AccessTools.Method(typeof(EventCenter),"EventTrigger",new[]{typeof(string),typeof(bool)}),
                prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(EnterHolderSignal)),
                finalizer:new HarmonyMethod(typeof(CareerRuleService),nameof(LeaveHolderSignal)));
            h.Patch(AccessTools.Method(typeof(Fight.ActionCommand.EventTriggerSync),"$Rougamo_InternalExecute"),
                prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(EnterHolderPacket)),
                finalizer:new HarmonyMethod(typeof(CareerRuleService),nameof(LeaveHolderPacket)));
            RegisterHolderDelivery();scopes.Released+=ReleaseHolderRound;network.Ticked+=TickHolderOrders;holderPatches=h;
        }
        catch{h.UnpatchAll(h.Id);throw;}
    }
    private void CloseHolderRounds()
    {
        scopes.Released-=ReleaseHolderRound;network.Ticked-=TickHolderOrders;holderProjection?.Dispose();
        holderPatches?.UnpatchAll(holderPatches.Id);
        foreach(var scope in holderFrames.Keys.Select(k=>k.Scope).Distinct().ToArray())ReleaseHolderRound(scope);
        holderRules.Clear();holderListeners.Clear();
    }
}
