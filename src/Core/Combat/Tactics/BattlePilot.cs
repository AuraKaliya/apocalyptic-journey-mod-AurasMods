using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Careers;
using Aura.Core.Presentation;
using Aura.Core.Api.Simulation;
using Aura.Core.Simulation;
using Aura.Core.Combat.Cards;
using UnityEngine;
using UnityEngine.InputSystem;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Combat.Tactics;

// Reserve before invoking the host. Native payment and settlement may both run inside that call.
internal sealed class PilotOrder
{
    internal readonly RouteStep Step;
    internal readonly long Deadline;
    internal readonly int Turn;
    internal readonly string Stamp;
    internal string Paid="";
    internal bool Settled;
    internal int ExpectedCards;
    internal static bool Beneficial(BattleSnapshot before,BattleSnapshot after)
    {
        if(RouteStep.Equivalent(before,after))return false;
        bool gain=after.Power>before.Power;
        foreach(var old in before.Units.Where(x=>x.Active))
        {
            var now=after.Units.FirstOrDefault(x=>x.InstanceId==old.InstanceId);
            if(old.Side!=VisibleSide.Enemy)
            {
                if(now==null||!now.Active||now.Health<old.Health||now.Shield<old.Shield)return false;
                gain|=now.Shield>old.Shield||now.Health>old.Health;
            }
            else gain|=now==null||!now.Active||now.Health<old.Health||now.Shield<old.Shield;
        }
        return gain;
    }
    internal readonly List<DataConfig> Retrieval=new();
    internal object? Executor;
    internal bool DeckOpened;
    internal PilotOrder(RouteStep step,int turn,string stamp,long now)
    {Step=step;Turn=turn;Stamp=stamp;Deadline=now+15000;}
    internal bool Receipt(CardPlayReceipt receipt,string definition,string? target)
    {
        var m=Step.Move;
        if(m.Action.Kind!=AutoActionKind.PlayCard||m.Action.Id!=receipt.InstanceId||definition!=m.Action.Definition||
            m.Target!=null&&target!=m.Target.InstanceId||receipt.PlayId==""||receipt.ActualDebit!=m.Action.Cost||
            receipt.Status!=CardPlayStatus.Accepted)return false;
        if(receipt.Settlement==CardSettlement.Pending&&Paid==""){Paid=receipt.PlayId;return true;}
        if(receipt.Settlement!=CardSettlement.Settled||Paid!=receipt.PlayId||Settled)return false;
        Settled=true;return true;
    }
}

internal sealed partial class TacticalService
{
    internal Func<bool>? Solo;
    internal Func<ScopeRef,string,string?,int,Action<object>,bool>? SubmitCard;
    internal Func<ScopeRef,bool>? EndTurn;
    private sealed partial class Encounter
    {
        internal bool Piloting;
        internal PilotOrder? Order;
        internal string PilotStatus="";
        internal int PilotTurn,PilotSteps,StartedFrame;
        internal long NextPilot;
        internal void StopPilot(string why)
        {
            if(!Piloting)return;
            Trace?.Record("pilot-stop",PlanVersion,new{why,awaiting=Order!=null});
            Order=null;PilotStatus=why;Piloting=false;
        }
        internal void PilotReceipt(CardPlayReceipt receipt,string definition,string? target)
        {
            if(Piloting&&Order?.Receipt(receipt,definition,target)!=true)
                StopPilot("操作或实付已变化，已交还操作。");
        }
    }
    private bool CanPilot(Encounter e)
    {
        if(options is not {Advisor:true,EnablePilot:true}||e.Muted||!simulations.HasNativeSource||
            tools?.IsActive!=true||!tools.HasLocalPlayer||profile!=tools.LocalPlayer.Id||
            !scopes.IsLive(e.Battle)||!scopes.IsAuthority||Solo?.Invoke()!=true)return false;
        return NativeOwner(profile);
    }
    private static bool NativeOwner(string actor)
    {
        var lobby=GameServer.Instance?.LobbyInfo?.AddedPlayers;
        return lobby is {Count:1}&&lobby[0]?.Id==actor&&RoleTable.Instance?.Id==actor&&
            FightPlayer.Instance?.Status is {} owner&&owner.InstanceId==actor&&owner.state!=IStatusManager.State.Dead&&
            FightManager.Instance!=null&&!FightManager.Instance.IsFake&&!FightUI.IsReset&&
            FightManager.Instance.fightType is not (FightType.Win or FightType.Loss or FightType.Escape or FightType.None)&&
            UIManager.Instance?.GetUI<FightUI>("FightUI") is {isActiveAndEnabled:true,autoCard:false};
    }
    private sealed partial class Bound
    {
        public Result<Unit> SetPilot(ScopeRef battle,string stateKey,long planVersion,bool start)
        {
            var ok=Check(battle,true);if(!ok.IsSuccess)return ok;
            if(service.current is not {} e||!e.Battle.Equals(battle))
                return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"本场战斗已结束。");
            if(!start){e.StopPilot("已交还操作。");service.nextTick=0;return ok;}
            if(!service.CanPilot(e))return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"仅限本人单人战斗，请先启用自动代理并恢复顾问。");
            if(e.Piloting||!service.Self(simulations,e,e.Deep).IsSuccess||!e.Ready||e.Deck!=null||e.Route.Length==0||e.Comparing||
                e.LastState!=stateKey||e.PlanVersion!=planVersion||e.Turn<1||!UnityViewHost.AllowsGuidance())
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"请在本人可行动时核对当前计划再开始。");
            e.PilotTurn=e.Turn;e.Piloting=true;e.PilotSteps=0;e.StartedFrame=PilotFrame();
            e.NextPilot=NowMs()+750;e.Order=null;e.PilotStatus="代理中 · 操作即可接管";
            e.Trace?.Record("pilot-start",planVersion,new{e.Turn,service.options!.PilotWholeBattle});
            service.nextTick=0;return ok;
        }
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int PilotFrame()=>Time.frameCount;
    private static bool ManualInput()
    {
        var mouse=Mouse.current;var pad=Gamepad.current;
        return !Application.isFocused||mouse!=null&&(mouse.leftButton.wasPressedThisFrame||mouse.rightButton.wasPressedThisFrame||
            mouse.leftButton.isPressed||mouse.rightButton.isPressed||mouse.middleButton.wasPressedThisFrame||
            mouse.forwardButton.wasPressedThisFrame||mouse.backButton.wasPressedThisFrame)||Keyboard.current?.anyKey.wasPressedThisFrame==true||
            Touchscreen.current?.primaryTouch.press.wasPressedThisFrame==true||
            pad!=null&&pad.allControls.Any(x=>x is UnityEngine.InputSystem.Controls.ButtonControl button&&button.wasPressedThisFrame);
    }
    private void Pilot(Encounter e)
    {
        if(!e.Piloting)return;
        if(!CanPilot(e)||e.StartedFrame!=Time.frameCount&&ManualInput())
        {e.StopPilot("已交还操作。");return;}
        var cfg=options!;
        long now=NowMs();
        if(now<e.NextPilot)return;
        var fight=UIManager.Instance.GetUI<FightUI>("FightUI");
        int turn=CurrentRound(e.Battle);
        bool active=FightManager.Instance.fightType==FightType.Player&&!FightPlayer.Instance.isEnd;
        if(e.Order is {} order)
        {
            var move=order.Step.Move;
            if(move.Action.Kind==AutoActionKind.EndTurn)
            {
                if(!active||turn!=order.Turn)
                {
                    e.Trace?.Record("pilot-turn-ended",e.PlanVersion,new{order.Turn});
                    e.Order=null;
                    if(!cfg.PilotWholeBattle)e.StopPilot("本回合代理结束。");
                    else e.PilotStatus="代理中 · 等待下一回合";
                }
                else if(now>order.Deadline)e.StopPilot("结束回合尚未确认，请检查战场。");
                return;
            }
            if(now>order.Deadline||turn!=order.Turn||!active)
            {e.StopPilot("未能确认本次结算，请检查战况。");return;}
            if(e.Deck is {} menu)
            {
                if(move.Action.Kind==AutoActionKind.PlayCard&&order.Paid==""||!cfg.PilotSelection||!order.DeckOpened||order.ExpectedCards!=menu.Count||menu.Source!=move.Action.Definition||
                    !UnityViewHost.AllowsDeckSelection(menu.Window)||!menu.Automatic||
                    menu.Selected.Count!=order.Retrieval.Count||fight.CardTopCount-FightUI.cardItemList.Count-fight.createCardQueue.Count<menu.Count)
                {e.StopPilot("请手动完成本次检索。");return;}
                if(e.Ranks!=null||e.DeckKey==null)return;
                var live=Self(local!,e,e.Deep);
                if(!live.IsSuccess||!ReferenceEquals(e.Order,order)||!menu.Live()||e.DeckKey!=DeckStamp(e,menu,CapturePicks(menu)))
                {e.StopPilot("检索条件变化，请重新选择。");return;}
                if(e.Picks.FirstOrDefault() is not {Verified:true} pick||pick.Score<0)
                {e.StopPilot("检索结果需手动确认。");return;}
                order.Retrieval.Add(menu.Cards[pick.Card.Index]);e.NextPilot=now+500;
                e.Trace?.Record("pilot-select",e.PlanVersion,new{count=order.Retrieval.Count},new{pick.Card.Index,pick.Card.Name});
                if(!menu.Choose(pick.Card.Index))e.StopPilot("检索尚未确认，请检查已选卡牌。");
                return;
            }
            if(FightUI.InIEn){e.StopPilot("请手动完成这次选牌。");return;}
            if(order.ExpectedCards>0&&(!order.DeckOpened||order.Retrieval.Count!=order.ExpectedCards))return;
            if(order.Retrieval.Any(c=>!FightUI.cardItemList.Any(item=>item!=null&&ReferenceEquals(item.dataConfig,c))))return;
            if(move.Action.Kind==AutoActionKind.UseSkill)
            {
                if(!order.DeckOpened||order.Retrieval.Count==0||RoleTable.Instance.SkillTime.GetValueOrDefault(move.Action.Definition,0)<=0)return;
            }
            else if(!order.Settled)return;
            if(!CardItem.canUse||fight.createCardQueue.Count!=0)return;
            var fresh=Self(local!,e,e.Deep);
            if(!fresh.IsSuccess||!e.Ready||e.LastState==order.Stamp)return;
            if(order.Step.After is {} predicted&&!RouteStep.Equivalent(predicted,fresh.Value.Frame.State))
            {e.StopPilot("实况与试算不同，请核对下一步。");return;}
            e.Trace?.Record("pilot-verified",e.PlanVersion,new{kind=move.Action.Kind.ToString(),retrieved=order.Retrieval.Count});
            e.Order=null;e.NextPilot=now+450;e.PilotStatus="代理中 · 已核对结算";return;
        }
        if(!active||turn!=e.PilotTurn)
        {
            if(!cfg.PilotWholeBattle){e.StopPilot("本回合代理结束。");return;}
            if(!active||turn<=e.PilotTurn)return;
            e.PilotTurn=turn;e.PilotSteps=0;e.NextPilot=now+600;return;
        }
        if(e.Deck!=null||FightUI.InIEn||!UnityViewHost.AllowsGuidance())
        {e.StopPilot("已交还操作，请处理当前窗口。");return;}
        if(!CardItem.canUse||e.Settling||now-e.StableSince<300)return;
        var read=Self(local!,e,e.Deep);
        if(!read.IsSuccess||!e.Ready||e.Route.Length==0||e.Turn!=turn||read.Value.Frame.State.ActorUnitId!=profile)
        {e.StopPilot("没有可核实的下一步，已交还操作。");return;}
        if(now-e.StableSince<300)return;
        var step=e.Route[0];var m=step.Move;
        var state=read.Value.Frame.State;
        if(step.After is {} result&&!PilotOrder.Beneficial(state,result))
        {e.StopPilot("收益或代价需要确认，请手动继续。");return;}
        if(++e.PilotSteps>64||!read.Value.Choices.Any(x=>step.Matches(x))||m.NoBenefit||m.Blocked!="")
        {e.StopPilot("行动需要重新核对。");return;}
        e.Order=new PilotOrder(step,turn,e.LastState,now);e.PilotStatus="代理中 · 等待结算";e.NextPilot=now+300;
        e.Trace?.Record("pilot-reserve",e.PlanVersion,new{kind=m.Action.Kind.ToString()},new{action=read.Value.Alias(m)});
        bool PrepareRetrieval(int limit)
        {
            if(!e.Observing||state.Boundary is not BattleRules {WorkUseCount:1} boundary||
                !boundary.Units.TryGetValue(state.ActorUnitId,out var actor)||actor.Gap!=null)return false;
            int count=Math.Min(state.DrawCount,limit);
            if(count<1||FightUI.cardItemList.Count+fight.createCardQueue.Count+count>fight.CardTopCount)return false;
            e.Order!.ExpectedCards=count;return true;
        }
        switch(m.Action.Kind)
        {
            case AutoActionKind.PlayCard:
                if(step.After==null)
                {
                    if(!cfg.PilotSelection||m.PreferredCard!=""||state.Boundary is not BattleRules {WorkUseCount:1} rules||
                        !rules.Cards.TryGetValue(m.Action.Id,out var rule)||rule.Repeats!=1||
                        NativeCombatCards.RetrievalLimit(m.Action.Definition,rule.Script)!=2||
                        !PrepareRetrieval(2))
                    {e.StopPilot("此牌需要手动判断，请确认后出牌。");break;}
                }
                if(SubmitCard?.Invoke(e.Battle,m.Action.Id,m.Target?.InstanceId,m.Action.Cost,executor=>e.Order.Executor=executor)!=true)
                    e.StopPilot("此牌需要手动判断，请确认后出牌。");
                break;
            case AutoActionKind.UseSkill:
                var skill=CareerRuleService.CurrentSkills(profile).FirstOrDefault(s=>s.dataConfig.data["Id"]==m.Action.Definition);
                if(!cfg.PilotSkills||!cfg.PilotSelection||skill==null||!skill.isActiveAndEnabled||m.Target!=null||
                    !read.Value.Frame.Skills.TryGetValue(m.Action.Definition,out var info)||!info.SearchDraw||
                    skill.Vars.GetValueOrDefault("BaseScript","")!="CommonCardItem"||skill.scriptExecutor==null||
                    NativeCombatCards.RetrievalLimit(m.Action.Definition,skill.dataConfig.data["UseScript"])!=1||!PrepareRetrieval(1))
                {e.StopPilot("请手动确认职业技能。");return;}
                e.Order.Executor=skill.scriptExecutor;skill.TrueUse();break;
            case AutoActionKind.EndTurn:
                if(!cfg.PilotEndTurn||e.Applied?.Weight==int.MinValue||read.Value.Frame.Actor.Buffs.Any(b=>b.Id=="buff_timelock")||
                    read.Value.Frame.UnknownEligibility||fight.turnButton==null||
                    !fight.turnButton.gameObject.activeInHierarchy||!fight.turnButton.isInteractable)
                {e.StopPilot("请确认是否结束回合。");return;}
                if(EndTurn?.Invoke(e.Battle)!=true)e.StopPilot("尚有待处理的行动，请手动结束回合。");break;
            default:e.StopPilot("请手动完成当前操作。");break;
        }
    }
}
