using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    internal sealed class CardDraw
    {
        public string Definition="",Physical="",Source="",Player="",Key="";
        public int Sequence;
        public string[] Enemies=Array.Empty<string>();
        internal string Identity()=>OpeningOrder.Hash(new object[]{Player,Definition,Physical,Source,Sequence,Enemies});
    }
    private sealed class CycleWindow
    {
        internal CardItem Card=null!;
        internal bool Draw,Used;
    }
    [ThreadStatic] private static CycleWindow? cardCycle;

    private sealed class TargetGrowth
    {
        internal Enemy Body=null!;
        internal string Phase="Maximum",Reason="";
        internal int BeforeMax,AfterMax,BeforeCurrent,AfterCurrent,Increase;
    }
    private readonly Dictionary<(ScopeRef Scope,string Player,string Card,int Sequence),TargetGrowth[]> drawResults=new();
    private void AttachCardHealth()
    {
        AttachDrawWitnesses();
        foreach(var type in new[]{typeof(CommonCardItem),typeof(AttackCardItem)})
            patches.Patch(AccessTools.Method(type,nameof(CardItem.DrawEffect)),prefix:new HarmonyMethod(typeof(NativeModes),nameof(DrawingCard)),
                finalizer:new HarmonyMethod(typeof(NativeModes),nameof(EndCardCycle)));
        patches.Patch(AccessTools.Method(typeof(CardItem),nameof(CardItem.InternalThrow)),prefix:new HarmonyMethod(typeof(NativeModes),nameof(DiscardingCard)),
            finalizer:new HarmonyMethod(typeof(NativeModes),nameof(EndCardCycle)));
    }
    private static void DrawingCard(CardItem __instance,out CycleWindow? __state)=>BeginCardCycle(__instance,true,out __state);
    private static void DiscardingCard(CardItem __instance,out CycleWindow? __state)=>BeginCardCycle(__instance,false,out __state);
    private static void BeginCardCycle(CardItem item,bool drew,out CycleWindow? previous)
    {
        previous=cardCycle;cardCycle=null;
        if(current?.World.EncounterBattle==null||FightManager.Instance is not FightManager fight||fight.IsFake||FightUI.IsReset||
            item==null||item.dataConfig?.Type!=DataType.Card||item.status==null||!ReferenceEquals(item.status,FightPlayer.Instance?.Status)||
            !fight.statuses.TryGetValue(item.status.InstanceId,out var original)||!ReferenceEquals(original,item.status))return;
        cardCycle=new CycleWindow{Card=item,Draw=drew};
    }
    private static Exception? EndCardCycle(CycleWindow? __state,Exception? __exception)
    {cardCycle=__state;return __exception;}
    private ExpeditionCardHealth? HealthRule(string id)
    {
        var plans=World.ListHost();if(!plans.IsSuccess)return null;
        var rules=plans.Value.Where(p=>p.Expedition?.Enemies!=null).SelectMany(p=>p.Expedition!.Enemies!.DeckIntents)
            .Where(i=>i.Card==id&&i.CardHealth!=null).Select(i=>i.CardHealth!).ToArray();
        if(rules.Length==0)return null;
        var rule=rules[0];
        if(rules.Any(r=>r.DrawLossPercent!=rule.DrawLossPercent||r.DiscardLossPercent!=rule.DiscardLossPercent||r.EnemyGrowthPercent!=rule.EnemyGrowthPercent))
            throw new InvalidOperationException("同一永久卡存在不一致的抽弃效果　"+id);
        return rule;
    }
    private static bool LiveEnemy(FightManager fight,Enemy body)=>body!=null&&body.Status is StatusManager s&&s.CurHp>0&&
        s.state!=IStatusManager.State.Dead&&fight.statuses.TryGetValue(s.InstanceId,out var current)&&ReferenceEquals(s,current);
    internal static void RunCurse(ScriptExecutor? e,bool drew)
    {
        var h=current;var w=cardCycle;
        if(e==null||h==null||w==null||w.Used||w.Draw!=drew||h.World.EncounterBattle is not ScopeRef scope||
            !ReferenceEquals(w.Card.scriptExecutor,e)||!ReferenceEquals(e.Self,w.Card.status)||!ReferenceEquals(e.dataConfig,w.Card.dataConfig)||
            w.Card.status.IsApplyingAuthoritativeStatus||w.Card.status.CurHp<1||e.Self.InstanceId!=h.World.LocalMember||
            !drew&&!FightCardManager.Instance.usedCardList.Contains(w.Card.dataConfig))return;
        w.Used=true;
        try
        {
            var rule=h.HealthRule(e.Id);if(rule==null)return;
            var fight=FightManager.Instance;
            var witness=drew?materializing:null;
            if(drew&&(witness==null||!ReferenceEquals(witness.Card,w.Card.dataConfig)||witness.Sequence<1||
                !witness.Scope.Equals(scope)))return;
            int percent=drew?rule.DrawLossPercent:rule.DiscardLossPercent;
            long desired=percent==0?0:Math.Max(1,(long)e.Self.MaxHp*percent/100);
            int loss=(int)Math.Min(Math.Max(0,e.Self.CurHp-1),desired);
            var targets=e.Object.ToArray();var status=e.status;var selected=e.Target;
            try
            {
                if(loss>0){e.status=null;e.SetStatus(new[]{w.Card.status});e.ChangeHp((-loss).ToString(CultureInfo.InvariantCulture));}
            }
            finally{e.Object.Clear();e.Object.AddRange(targets);e.status=status;e.Target=selected;}
            if(!drew||rule.EnemyGrowthPercent==0||witness!.Enemies.Length==0)return;
            var packet=new CardDraw{Player=e.Self.InstanceId,Definition=e.Id,Physical=w.Card.dataConfig.InstanceID,
                Source=h.ObservedEnemySource(DataType.Card,e.Id),Enemies=witness.Enemies,Sequence=witness.Sequence};
            packet.Key=packet.Identity();
            if(h.World.IsRemote)h.World.ReportCardDraw(scope,packet);
            else h.GrowDrawTargets(scope,packet.Player,packet);
        }
        catch(Exception error){Diag.For(h.World.Log, "expedition.card-cycle-unavailable")?.Write(("reason", error.GetBaseException()));}
    }
    internal Result<Unit> ValidateDraw(ScopeRef scope,string player,CardDraw p)
    {
        var fight=FightManager.Instance;
        if(!scope.Equals(World.EncounterBattle)||World.IsRemote||fight==null||fight.IsFake||!fight.isServer||FightUI.IsReset||
            fight.fightType==FightType.None||fight.fightType==FightType.Win||fight.fightType==FightType.Loss||fight.fightType==FightType.Escape||
            p==null||p.Player!=player||p.Sequence<1||string.IsNullOrEmpty(p.Physical)||p.Physical.Length>128||
            string.IsNullOrEmpty(p.Definition)||p.Definition.Length>220||!WalletNative.Digest(p.Source)||p.Enemies==null||p.Enemies.Length>128||
            p.Enemies.Any(x=>!WalletNative.Digest(x))||p.Enemies.Distinct(StringComparer.Ordinal).Count()!=p.Enemies.Length||
            p.Key!=p.Identity()||!fight.statuses.TryGetValue(player,out var owner)||owner==null||owner.fatherObject is not (FightPlayer or OtherPlayer))
            return AdventureModeService.No(CoreErrorCode.ScopeClosed,"原持有人或抽牌所属的战斗已经关闭。");
        if(HealthRule(p.Definition)?.EnemyGrowthPercent is not >0||ObservedEnemySource(DataType.Card,p.Definition)!=p.Source)
            return AdventureModeService.No(CoreErrorCode.SourceUnavailable,"缺少与抽到的原卡一致的效果声明。");
        if(!drawWitnesses.TryGetValue((scope,player,p.Definition,p.Sequence),out var fact)||!ReferenceEquals(fact.Fight,fight)||
            !ReferenceEquals(fact.Epoch,fight.TempVarsMap)||fact.Room!=World.ExpeditionMembership||
            fact.Source!=p.Source||fact.Owner!=owner)return AdventureModeService.No(CoreErrorCode.StaleRevision,"等待同一持有者和卡牌的原生入手事件。");
        return AdventureModeService.Ok();
    }
    internal void GrowDrawTargets(ScopeRef scope,string player,CardDraw p)
    {
        var valid=ValidateDraw(scope,player,p);if(!valid.IsSuccess)throw new InvalidOperationException(valid.Error.Message);
        var key=(scope,player,p.Definition,p.Sequence);
        int percent=HealthRule(p.Definition)!.EnemyGrowthPercent;
        var fight=FightManager.Instance;
        if(!drawResults.TryGetValue(key,out var rows))
        {
            rows=drawWitnesses[key].Enemies.Where(pair=>p.Enemies.Contains(pair.Key,StringComparer.Ordinal))
                .Select(pair=>new TargetGrowth{Body=pair.Value}).ToArray();
            drawResults.Add(key,rows);
        }
        foreach(var row in rows)
        {
            if(row.Phase=="Complete"||row.Phase=="NeedsReconciliation"||row.Phase=="Retired")continue;
            try
            {
                var body=row.Body;
                if(body==null||!scope.Equals(World.EncounterBattle)||!LiveEnemy(fight,body)){row.Phase="Retired";continue;}
                var unit=body.Status;
                if(row.Phase=="Maximum")
                {
                    row.BeforeMax=unit.MaxHp;row.Increase=(int)Math.Min(int.MaxValue,(Math.Max(1L,row.BeforeMax)*percent+99)/100);
                    row.AfterMax=(int)Math.Min(int.MaxValue,(long)row.BeforeMax+row.Increase);row.Phase="WritingMaximum";
                    unit.MaxHp=row.AfterMax;
                    if(unit.MaxHp!=row.AfterMax)throw new InvalidOperationException("原生上限写入后与该原单不同。");
                    row.Phase="Current";
                }
                if(!LiveEnemy(fight,body)){row.Phase="Retired";continue;}
                if(row.Phase=="Current")
                {
                    // The native maximum setter may already have healed, or invoked other health effects.
                    row.BeforeCurrent=unit.CurHp;int request=(int)Math.Min(int.MaxValue,(long)row.BeforeCurrent+row.Increase);
                    row.Phase="WritingCurrent";unit.CurHp=request;row.AfterCurrent=unit.CurHp;row.Phase="Display";
                }
                if(row.Phase=="Display"){row.Phase="UpdatingDisplay";unit.UpdateStatus(true);row.Phase="Complete";}
            }
            catch(Exception error)
            {
                // A setter can raise callbacks before all of its own work finishes. Preserve its observed result.
                // Other originals still receive their share; a retry never invokes that setter a second time.
                string interrupted=row.Phase;
                row.Reason=interrupted+" "+error.GetBaseException().Message;
                row.AfterCurrent=row.Body==null?0:row.Body.Status.CurHp;
                row.Phase="NeedsReconciliation";
            }
            finally
            {
                Diag.For(World.Log, "expedition.card-health")?.Write(
                    ("player", player), ("physical", p.Physical), ("draw", p.Sequence),
                    ("target", (row.Body==null?"":row.Body.InstanceId)), ("state", row.Phase), ("maxBefore", row.BeforeMax),
                    ("maxRequested", row.AfterMax), ("actualMax", (row.Body==null?0:row.Body.Status.MaxHp)), ("hpBeforeSecondWrite", row.BeforeCurrent),
                    ("hpAfter", row.AfterCurrent), ("reason", row.Reason));
            }
        }
    }
    internal void CloseCardHealth(ScopeRef scope)
    {
        foreach(var key in drawResults.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())drawResults.Remove(key);
        foreach(var key in drawWitnesses.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())drawWitnesses.Remove(key);
        foreach(var key in createCounts.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())createCounts.Remove(key);
        World.CloseCardDraws(scope);
    }
}
internal sealed partial class AdventureModeService
{
    private void AttachCardHealth(INetworkActionApi channel)
    {
        var spec=new NetworkActionSpec("ExpeditionCardDraw",1,ScopeKind.Battle,NetworkInitiator.RoomMember,"OriginalCardDraw.v1","GrowOriginalEnemies.v1");
        Result<Unit> Check(ScopeRef s,string actor,NativeModes.CardDraw p)=>native?.ValidateDraw(s,actor,p)??No(CoreErrorCode.ScopeClosed,"原战斗不可用。");
        var handle=channel.RegisterNetworkAction<NativeModes.CardDraw>(spec,c=>Check(c.Scope,c.Player.Id,c.Payload),(tx,c)=>
        {
            var step=operations.StageNativeStep(netOwner!,tx,"DeckDraw."+c.Payload.Key,()=>Check(c.Scope,c.Player.Id,c.Payload),
                ()=>native!.GrowDrawTargets(c.Scope,c.Player.Id,c.Payload));
            return step.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Key):Result<string>.Failure(step.Error);
        });
        if(!handle.IsSuccess)throw new InvalidOperationException(handle.Error.Message);
    }
    internal void ReportCardDraw(ScopeRef scope,NativeModes.CardDraw p)
    {
        if(pendingDraws.ContainsKey((scope,p.Key)))return;
        pendingDraws[(scope,p.Key)]=(p,null,TimeSpan.MinValue,0,ExpeditionMembership);
        PumpCardDraws();
    }
    private readonly Dictionary<(ScopeRef Scope,string Key),(NativeModes.CardDraw Draw,NetworkReceiptPoll? Ticket,TimeSpan Next,int Attempt,string Room)> pendingDraws=new();
    internal void PumpCardDraws()
    {
        if(!IsRemote||finaleChannel==null||pendingDraws.Count==0||transport?.CurrentMembership is not {Connected:true} room)return;
        string membership=ExpeditionMembership;
        foreach(var pair in pendingDraws.ToArray())
        {
            var (scope,key)=pair.Key;var (draw,ticket,next,attempt,original)=pair.Value;
            if(original!=membership)
            {
                Diag.For(Log,"expedition.card-draw-closed")?.Write(("original",key),("reason","membership-changed"));
                pendingDraws.Remove(pair.Key);continue;
            }
            if(!scope.Equals(EncounterBattle)||RuntimeClock.Elapsed<next)continue;
            if(ticket!=null)
            {
                var result=ticket.Read(finaleChannel,room);
                if(!result.IsSuccess||result.Value.Status==OperationStatus.Accepted)continue;
                if(result.Value.Status!=OperationStatus.Rejected)
                {
                    if(result.Value.Status!=OperationStatus.Committed)
                        Diag.For(Log,"expedition.card-draw-closed")?.Write(("original",key),("reason",result.Value.Status));
                    pendingDraws.Remove(pair.Key);continue;
                }
            }
            var sent=finaleChannel.SubmitNetworkAction(new NetworkActionRequest<NativeModes.CardDraw>("Core/ExpeditionCardDraw",1,scope,
                "deck."+key+"."+attempt,draw));
            pendingDraws[pair.Key]=(draw,sent.IsSuccess?new NetworkReceiptPoll(sent.Value,room,RuntimeClock.Elapsed):null,
                RuntimeClock.AfterSeconds(1),attempt+1,original);
        }
    }
    internal void CloseCardDraws(ScopeRef scope)
    {
        foreach(var key in pendingDraws.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())
        {Diag.For(Log, "expedition.card-draw-closed")?.Write(("original", key.Key));pendingDraws.Remove(key);}
    }

}
