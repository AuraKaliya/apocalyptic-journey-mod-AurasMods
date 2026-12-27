#nullable enable
using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Witch.Core;
using Witch.UI.Window;

namespace Aura.Core.Combat.Cards;

internal sealed partial class NativeCombatCards
{
    private static readonly FieldInfo FightUnitField=typeof(FightManager).GetField("fightUnit",BindingFlags.NonPublic|BindingFlags.Instance)!;
    private PaidContinuation? heldPlay;
    private CommonCardItem? resumingItem;
    private int releasedInputFrame=-1;

    private sealed class PaidContinuation
    {
        internal readonly NativeAttempt Attempt;
        internal readonly CombatCardService.PlayAttempt Play;
        internal readonly (bool Use,Action? Callbacks) Result;
        internal readonly FightManager Fight;
        internal readonly FightPlayer Player;
        internal readonly StatusManager Body;
        internal readonly RoleTable Role;
        internal readonly object Epoch;
        internal readonly FightUI? View;
        internal readonly object? OriginalTurn;
        internal readonly int Turn;
        internal readonly DataConfig Data;
        internal readonly string PhysicalId;
        internal readonly IScriptExecutor Executor;
        internal readonly StatusManager? Target;
        internal readonly IStatusManager? ScriptTarget;
        internal readonly bool InHand,InWait;
        internal bool Returned,Closed,Waited;
        internal bool? Outcome;

        internal PaidContinuation(NativeCombatCards host,NativeAttempt attempt,(bool,Action?) result)
        {
            Attempt=attempt;Play=attempt.Play!;Result=result;
            Fight=FightManager.Instance;Player=FightPlayer.Instance;View=UI;Turn=host.turn;
            Body=attempt.Item.status;Role=RoleTable.Instance;Epoch=Fight.TempVarsMap;
            OriginalTurn=FightUnitField.GetValue(Fight);
            var item=attempt.Item;
            Data=item.dataConfig;PhysicalId=Data.InstanceID;Executor=item.scriptExecutor;ScriptTarget=Executor.Target;
            if(item is AttackCardItem)
                Target=Selected.GetValue(item) as StatusManager??EnemyManager.Instance?.enemyList.FirstOrDefault()?.Status as StatusManager;
            InHand=FightUI.cardItemList.Contains(item);InWait=FightUI.WaitCard.Contains(item);
        }

        internal bool SameBoard(NativeCombatCards host)=>ReferenceEquals(current,host)&&host.world.Current.Equals(Play.Battle.Scope)&&
            Fight!=null && Fight==FightManager.Instance && !Fight.IsFake && View!=null && View==UI && !FightUI.IsReset &&
            Player!=null && Player==FightPlayer.Instance && ReferenceEquals(Player.Status,Body) && ReferenceEquals(Attempt.Item.status,Body) &&
            ReferenceEquals(RoleTable.Instance,Role) && ReferenceEquals(Epoch,Fight.TempVarsMap) && host.IsLocalBattle(Play.Battle.Owner) &&
            Fight.fightType is not (FightType.None or FightType.Win or FightType.Loss or FightType.Escape);

        internal bool OwnsControl(NativeCombatCards host)
        {
            var item=Attempt.Item;
            return item!=null && !item.hasDone && ReferenceEquals(item.dataConfig,Data) && ReferenceEquals(item.scriptExecutor,Executor) &&
                Data.InstanceID==PhysicalId && Definition(Data)==Play.Definition &&
                host.known.TryGetValue(Play.Cost.InstanceId,out var original) && ReferenceEquals(original,Data) &&
                host.bindings.TryGetValue(item.gameObject,out var physical) && physical==Play.Cost.InstanceId &&
                FightUI.cardItemList.Contains(item)==InHand && FightUI.WaitCard.Contains(item)==InWait;
        }

        internal bool TargetLive()
        {
            // Common cards can carry a default enemy in the executor even when their effect only targets self.
            return Attempt.Item is not AttackCardItem || Target!=null && Fight.statuses.TryGetValue(Target.InstanceId,out var attackTarget) &&
                ReferenceEquals(attackTarget,Target) && LegalTarget(Attempt.Item,Target);
        }
        internal bool OriginalTargetWillRun()=>Attempt.Item is AttackCardItem?
            ReferenceEquals(Target,Selected.GetValue(Attempt.Item) as StatusManager??EnemyManager.Instance?.enemyList.FirstOrDefault()?.Status as StatusManager):
            ReferenceEquals(ScriptTarget,Executor.Target);
        internal bool Live(NativeCombatCards host)=>!Closed && SameBoard(host) && OwnsControl(host) && host.turn==Turn &&
            Fight.fightType==FightType.Player && ReferenceEquals(OriginalTurn,FightUnitField.GetValue(Fight)) &&
            !Player.isEnd && Attempt.Item.status.CurHp>0 && Attempt.Item.status.state is not (IStatusManager.State.NoAction or IStatusManager.State.Dead) &&
            TargetLive();
    }

    private bool NeedsPrelude(NativeAttempt attempt)=>attempt.Play is {Paid:true,NativeAdventure:true} play &&
        world.BeginPaidPrelude!=null && world.HasPaidPrelude?.Invoke(play)==true;

    private static void InvokeOrDeferEarly(Action callbacks,CommonCardItem item)
    {
        // Discarding here would invalidate the paid card while a prelude is waiting.
        if(current is {} host && host.Active(item) is {} attempt && host.NeedsPrelude(attempt))
            attempt.EarlyCallbacks=callbacks;
        else callbacks();
    }

    private static bool InterceptPaid((bool,Action?) result,CommonCardItem item)
    {
        if(current is not {} host || host.Active(item) is not {} attempt)return false;
        if(host.NeedsPrelude(attempt) && host.HoldPaid(attempt,result))return true;
        attempt.EarlyCallbacks?.Invoke();
        return false;
    }

    private bool HoldPaid(NativeAttempt attempt,(bool,Action?) result)
    {
        var hold=new PaidContinuation(this,attempt,result);
        heldPlay=hold;
        bool claimed;
        try
        {
            using var cause=hold.Play.Cause.Enter();
            claimed=world.BeginPaidPrelude!(hold.Play,()=>hold.Live(this),success=>CompletePaid(hold,success));
        }
        catch(Exception error)
        {
            hold.Outcome=false;claimed=true;
            Diag.For(world.Log,"combat.paid-prelude-failed")?.Write(("play",hold.Play.Play),("reason",error.GetBaseException().Message));
        }
        if(hold.Closed)return true;
        if(hold.Play.Delayed && (claimed || hold.Outcome.HasValue))attempt.TimelockSource=hold;
        if(!claimed && (hold.Outcome==null || hold.Outcome==true && hold.Live(this) && hold.OriginalTargetWillRun()))
        {
            heldPlay=null;hold.Closed=true;
            return false;
        }
        attempt.Prelude=hold;
        if(!hold.Live(this))hold.Outcome=false;
        return true;
    }

    private void CompletePaid(PaidContinuation hold,bool success)
    {
        if(!ReferenceEquals(heldPlay,hold) || hold.Closed || hold.Outcome.HasValue)return;
        hold.Outcome=success;
        if(hold.Returned)ResumePaid(hold);
    }

    internal void CheckPaidContinuation()
    {
        if(heldPlay is { Returned:true } hold && !hold.Live(this))CompletePaid(hold,false);
        ContinuePersonalEnd();
    }

    private void AbandonPaidContinuation()
    {
        closingTurn=null;
        if(heldPlay is not {} hold)return;
        heldPlay=null;hold.Closed=true;
        // The scope is shutting down. Its original views and operation are owned by the closing battle.
        world.CancelPaidAction(hold.Play,"原战斗在已付款的出牌前置期间关闭。");world.EndVisual(hold.Play);
    }

    private void ResumePaid(PaidContinuation hold)
    {
        if(!ReferenceEquals(heldPlay,hold) || hold.Closed || !hold.Outcome.HasValue)return;
        bool run=hold.Outcome.Value && hold.Live(this);
        if(hold.Waited)releasedInputFrame=UnityEngine.Time.frameCount;
        hold.Closed=true;heldPlay=null;
        var attempt=hold.Attempt;
        var play=hold.Play;
        if(!run)world.CancelPaidAction(play,"已付款的出牌前置未完成或原出牌条件已失效。");
        var oldResuming=resumingItem;
        resumingItem=attempt.Item;
        attempts.Push(attempt);
        var previousEffect=(CombatCardService.CurrentPlayId,CombatCardService.CurrentEffectStep);
        int depth=effects.Count;
        using var cause=play.Cause.Enter();
        try
        {
            if(hold.SameBoard(this) && hold.OwnsControl(this))
                InvokePaidTail(hold,run);
        }
        catch(Exception error)
        {
            world.CancelPaidAction(play,"已付款的原生尾段未完整返回。"+error.GetBaseException().Message);
            Diag.For(world.Log,"combat.paid-tail-failed")?.Write(("play",play.Play),("reason",error.GetBaseException().Message));
        }
        finally
        {
            if(Active()==attempt)attempts.Pop();
            while(effects.Count>depth)effects.Pop();
            world.EndEffect(previousEffect);resumingItem=oldResuming;
            if(ReferenceEquals(current,this) && world.Current.Equals(play.Battle.Scope))FinishOriginal(attempt);
        }
    }

    private static void InvokePaidTail(PaidContinuation hold,bool run)
    {
        var item=hold.Attempt.Item;
        var early=hold.Attempt.EarlyCallbacks;
        var result=hold.Result;
        if(!run)
        {
            early=DispositionOnly(early);
            result=(false,DispositionOnly(result.Callbacks));
            if(early==null && result.Callbacks==null && hold.InWait)
                result.Callbacks=()=>item.InternalThrow();
        }
        if(item is AttackCardItem attack)
        {
            var old=Selected.GetValue(attack);
            var scriptTarget=hold.Executor.Target;
            try
            {
                if(run){Selected.SetValue(attack,hold.Target);hold.Executor.Target=hold.Target;}
                early?.Invoke();
                AttackTail(attack,result);
            }
            finally
            {
                if(attack!=null && ReferenceEquals(attack.dataConfig,hold.Data))
                {Selected.SetValue(attack,old);hold.Executor.Target=scriptTarget;}
            }
        }
        else
        {
            // UseCardDirectly clears Target as soon as the public wrapper returns.
            var previous=hold.Executor.Target;
            try
            {
                if(run)hold.Executor.Target=hold.ScriptTarget;
                early?.Invoke();
                CommonTail(item,result);
            }
            finally
            {
                if(item!=null && ReferenceEquals(item.dataConfig,hold.Data))hold.Executor.Target=previous;
            }
        }
    }

    internal static Action? DispositionOnly(Action? callbacks)
    {
        if(callbacks==null)return null;
        Action? disposition=null;
        foreach(Action part in callbacks.GetInvocationList())
        {
            // Generated closure numbers also identify Instant and Combo in other builds.
            // Keep only the game's own return, discard and burn actions.
            var method=part.Method;
            var type=method.DeclaringType;
            if(type!=typeof(CommonCardItem) && type?.DeclaringType!=typeof(CommonCardItem))continue;
            if(method==AccessTools.DeclaredMethod(typeof(CommonCardItem),"ReturnToDrawPile",Type.EmptyTypes) ||
                PatchProcessor.ReadMethodBody(method).Any(i=>i.Value is MethodInfo call &&
                    call.DeclaringType==typeof(CardItem) && call.Name is nameof(CardItem.InternalThrow) or nameof(CardItem.InternalBurning)))
                disposition+=part;
        }
        return disposition;
    }
}
