#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Combat.Cards;
using Witch.Core;
using Witch.UI.Window;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Combat.Cards
{
    internal sealed partial class NativeCombatCards
    {
        private static NativeCombatCards? current;
        private Func<CommonCardItem,bool>? originalGate;
        private readonly Stack<NativeAttempt> attempts=new Stack<NativeAttempt>();
        private readonly Stack<(string? play,string? step)> effects=new Stack<(string?,string?)>();
        private sealed class NativeAttempt
        {
            internal CommonCardItem Item=null!;
            internal CombatCardService.PlayAttempt? Play;
            internal bool Overlay,HadOnce,InPayment,PaidObserved,AcceptanceReported;
            internal string? Once;
            internal int Before,Argument;
            internal Delegate[] DelayedBaseline=Array.Empty<Delegate>();
            internal PaidContinuation? Prelude;
            internal PaidContinuation? TimelockSource;
        }
        private static bool UsesCostMessage(MethodInfo method)
        {
            if(method.DeclaringType?.DeclaringType!=typeof(CommonCardItem))return false;
            var il=method.GetMethodBody()?.GetILAsByteArray();if(il==null)return false;
            for(int i=0;i+4<il.Length;i++)if(il[i]==0x72)
                try{if(method.Module.ResolveString(BitConverter.ToInt32(il,i+1))=="NoPowerWhenTry")return true;}catch(ArgumentException){}
            return false;
        }
        internal void Attach()
        {
            if(ReferenceEquals(current,this))return;
            current?.Detach();
            int index=CommonCardItem.UseChecker.FindIndex(d=>UsesCostMessage(d.Method));
            if(index<0)throw new InvalidOperationException("Native payment eligibility gate not found in Witch "+Hosting.ReviewedHost.RecordBuild+".");
            InstallPaidHooks();EnsurePropertyHooks();current=this;
            originalGate=CommonCardItem.UseChecker[index];CommonCardItem.UseChecker[index]=Gate;
            CommonCardItem.UseChecker.Add(FreezeDebit);
            ModHookRegistry.AddBefore("CommonCardItem.TrueUse",Starting);
            ModHookRegistry.AddBefore("AttackCardItem.TrueUse",Starting);
            ModHookRegistry.AddAfter("CommonCardItem.TrueUse",Finished);
            ModHookRegistry.AddAfter("AttackCardItem.TrueUse",Finished);
            ModHookRegistry.AddBefore("CardItem.get_Tags",AfterPriceRead);
            ModHookRegistry.AddAfter("CommonCardItem.TryUse",AfterTry);
            ModHookRegistry.AddBefore("FightPlayer.set_CurPowerCount",BeforePayment);
            ModHookRegistry.AddAfter("FightPlayer.set_CurPowerCount",AfterPayment);
            ModHookRegistry.AddBefore("CardItem.RunScript",BeforeEffect);
            ModHookRegistry.AddAfter("CardItem.RunScript",AfterEffect);
            ModHookRegistry.AddBefore("NarrationManager.Play",ObserveFullDraw);
            ModHookRegistry.AddBefore("FightUI.CreateCardItem",BeforeNativeEntry);
            ModHookRegistry.AddAfter("FightUI.CreateCardItem",AfterNativeEntry);
            ModHookRegistry.AddBefore("FightUI.UpdateCardItemPos",BeforeHandLayout);
            ModHookRegistry.AddBefore("FightUI.CreateCardItemInternal",Building);
            ModHookRegistry.AddAfter("FightUI.CreateCardItemInternal",Built);
            ModHookRegistry.AddBefore("Fight_PlayerTurn.Init",BeginningTurn);
            ModHookRegistry.AddAfter("Fight_PlayerTurn.Init",Turn);
            ModHookRegistry.AddAfter("CardItem.DataUpdate",Redraw);
            ModHookRegistry.AddAfter("DisplayCard.DataUpdate",RedrawPile);
            ModHookRegistry.AddBefore("CardItem.TransformToConfiguredType",Rebinding);
            ModHookRegistry.AddAfter("CardItem.InternalThrow",SlotReleased);
            ModHookRegistry.AddAfter("CardItem.Devoured",c=>Call(h=>h.world.Pump()));
            ModHookRegistry.AddBefore("CardItem.InternalThrow",Leaving);
            ModHookRegistry.AddBefore("CardItem.InternalBurning",Leaving);
            ModHookRegistry.AddAfter("CardItem.InternalBurning",Burned);
        }
        internal void Detach()
        {
            paidHooks?.UnpatchAll(PaidPatch);paidHooks=null;
            propertyHooks?.UnpatchAll(PropertyPatch);propertyHooks=null;
            if(ReferenceEquals(current,this))current=null;
            int i=CommonCardItem.UseChecker.IndexOf(Gate);
            if(i>=0 && originalGate!=null)CommonCardItem.UseChecker[i]=originalGate;
            CommonCardItem.UseChecker.Remove(FreezeDebit);EndBattle();
        }
        internal void EndBattle()
        {
            AbandonPaidContinuation();
            foreach(var attempt in attempts)Restore(attempt);
            provenOrigins.Clear();propertyViews.Clear();overlays.Clear();
            attempts.Clear();effects.Clear();known.Clear();identities.Clear();bindings.Clear();adventureIds.Clear();creating.Clear();
            turnStarts.Clear();numerics.Clear();specifics.Clear();creationBaselines.Clear();construction.Clear();StopObserving();world.EndEffect((null,null));turn=0;
        }
        private static void Call(Action<NativeCombatCards> action)
        {var h=current;if(h==null)return;try{action(h);}catch(Exception e){Diag.For(h.world.Log, "combat.card-native-failed")?.Write(("reason", e.GetBaseException()));}}
        internal bool PlayInProgress=>attempts.Count!=0||heldPlay!=null;
        private NativeAttempt? Active(CardItem? item=null)=>attempts.Count!=0&&(item==null||ReferenceEquals(attempts.Peek().Item,item))?attempts.Peek():null;
        private static void Starting(ModHookContext c)=>Call(h=>
        {
            if(!(c.Target is CommonCardItem item))return;
            var a=new NativeAttempt{Item=item};h.attempts.Push(a);
            if(item.dataConfig==null)return;
            var selected=item is AttackCardItem?Selected.GetValue(item) as StatusManager:null;
            var initialTarget=selected??(item is AttackCardItem?EnemyManager.Instance?.enemyList.FirstOrDefault()?.Status as StatusManager:null);
            a.Play=h.world.BeginPlay(h.ControlId(item),initialTarget?.InstanceId);
            if(a.Play!=null)h.world.RecordVisualStart(a.Play,item);
            if(a.Play?.Target!=null && item is AttackCardItem && (selected!=null || a.Play.Target!=initialTarget?.InstanceId))
            {
                var actual=FightManager.Instance.statuses.Values.FirstOrDefault(s=>s.InstanceId==a.Play.Target);
                if(actual!=null && LegalTarget(item,actual)){Selected.SetValue(item,actual);item.scriptExecutor.Target=actual;}
            }
            if(a.Play!=null && a.Play.Delayed)a.DelayedBaseline=item.status?.GetBuff("buff_timelock")?.effectList.Select(x=>x.Item2.GetInvocationList()[0]).ToArray()??Array.Empty<Delegate>();
            // Late registrants can append ordinary eligibility checks. Freeze only after the last such check ran.
            int tail=CommonCardItem.UseChecker.IndexOf(h.FreezeDebit);
            if(tail>=0 && tail!=CommonCardItem.UseChecker.Count-1){CommonCardItem.UseChecker.RemoveAt(tail);CommonCardItem.UseChecker.Add(h.FreezeDebit);}
        });
        private bool Gate(CommonCardItem item)
        {
            var p=Active(item)?.Play;
            if(p?.Reason==CombatCardService.PendingNativeCost||p==null&&world.Current is Aura.Core.Api.Hosting.ScopeRef scope&&!world.PriceReady(scope))
            {
                Witch.UI.UIManager.Instance?.GetUI<Witch.UI.Window.CaptionUI>("CaptionUI")?.ShowCaption(CombatCardService.PendingNativeCost,CaptionStyle.Top,2f,1f,1);
                return false;
            }
            if(p==null)return originalGate!(item);
            if(p.Reason.Length!=0)return false;
            if(p.Cost.Contributions.Count==0)return originalGate!(item);
            if(p.Cost.CanPay && FightPlayer.Instance.CurPowerCount>=Math.Max(p.Cost.Threshold,p.Cost.Debit))return true;
            AudioManager.Instance.PlayEffect("Sounds/NewSounds/7月/费用不足弹窗音效");UIManager.Instance.ShowTip("费用不足");
            Singleton<NarrationManager>.Instance.Play(22);Singleton<EventCenter>.Instance.EventTrigger("NoPowerWhenTry"+item.status.InstanceId);
            return false;
        }
        private bool FreezeDebit(CommonCardItem item)
        {
            var a=Active(item);var p=a?.Play;
            if(a==null || p==null || p.Reason.Length!=0)return true;
            try{if(!p.Battle.Costs.Reserve(p.Cost,p.Play)){p.Reason="An earlier accepted card reserved this single-use declaration.";return false;}}
            catch(Exception e){p.Reason="The run discount could not be reserved: "+e.GetBaseException().Message;return false;}
            // Native TryUse calculates the debit after all registered UseChecker callbacks return.
            // Its first Tags access after that calculation precedes the Action event and native setter.
            a.InPayment=true;
            if(p.Cost.Debit==p.Cost.NativeDebit)return true;
            var v=item.dataConfig.Vars;a.HadOnce=v.TryGetValue("OnceExCost",out a.Once);
            int nativeBase=(int)(Int(item.data,"Expend")*(FightPlayer.Instance.Status.dynamicVariables.TryGetValue("CardCost",out var m)?m:1f));
            v["OnceExCost"]=(p.Cost.Debit-Math.Min(nativeBase,4)-Int(v,"TotalExCost")-Int(v,"ExCost")).ToString(CultureInfo.InvariantCulture);
            a.Overlay=true;return true;
        }
        private static void Restore(NativeAttempt a)
        {
            if(!a.Overlay)return;a.Overlay=false;
            if(a.Item==null || a.Item.dataConfig==null)return;
            if(a.HadOnce)a.Item.dataConfig.Vars["OnceExCost"]=a.Once!;else a.Item.dataConfig.Vars.Remove("OnceExCost");
        }
        private static void AfterPriceRead(ModHookContext c)=>Call(h=>{var a=h.Active(c.Target as CardItem);if(a!=null)Restore(a);});
        private static void AfterTry(ModHookContext c)=>Call(h=>
        {
            var a=h.Active(c.Target as CardItem);
            if(a==null)return;
            Restore(a);a.InPayment=false;
            if(!a.AcceptanceReported && a.Play is { Paid:true } play)
            {
                a.AcceptanceReported=true;
                h.world.ConfirmPayment(play);
                h.world.ObservePayment(play,Aura.Core.Api.Capabilities.CardSignalKind.PlayAccepted);
            }
        });
        private static void BeforePayment(ModHookContext c)=>Call(h=>
        {
            var a=h.Active();if(a?.Play==null || !a.InPayment || a.PaidObserved || !(c.Target is FightPlayer fp) || c.Arguments.Length==0)return;
            int before=fp.CurPowerCount;int value=(int)c.Arguments[0];
            // Other listeners may change energy during Action. Only the write issued directly by TryUse is its debit.
            if(value!=before-a.Play.Cost.Debit || !InNativePayment())return;
            a.Before=before;a.Argument=value;a.PaidObserved=true;
        });
        private static bool InNativePayment()
        {
            var frames=new System.Diagnostics.StackTrace().GetFrames();
            if(frames==null)return false;
            var caller=frames.Select(f=>f.GetMethod()).SkipWhile(m=>m?.DeclaringType!=typeof(FightPlayer) || m.Name!="set_CurPowerCount").Skip(1).FirstOrDefault();
            return caller?.DeclaringType==typeof(CommonCardItem) && caller.Name.EndsWith("TryUse",StringComparison.Ordinal);
        }
        private static void AfterPayment(ModHookContext c)=>Call(h=>
        {var a=h.Active();if(a?.Play!=null && a.PaidObserved && !a.Play.Paid && c.Target is FightPlayer fp)h.world.Paid(a.Play,a.Before,fp.CurPowerCount);});
        private static void BeforeEffect(ModHookContext c)=>Call(h=>
        {if(c.Arguments.Length==0)return;
         h.ObserveScript(c.Target as CardItem,c.Arguments[0] as string);
         if(!Equals(c.Arguments[0],"UseScript"))return;
         var a=h.Active(c.Target as CardItem);if(a?.Play?.Paid==true)h.effects.Push(h.world.StartEffect(a.Play));});
        private static void AfterEffect(ModHookContext c)=>Call(h=>
        {if(c.Arguments.Length>0 && Equals(c.Arguments[0],"UseScript") && h.Active(c.Target as CardItem)?.Play is { Paid:true } p && h.effects.Count>0)
            {try{h.world.Resolved(p);}finally{h.world.EndEffect(h.effects.Pop());}}});
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Delegate,object> claimedDelays=new();
        private static void Finished(ModHookContext c)=>Call(h=>
        {
            var a=h.Active(c.Target as CardItem);if(a==null)return;h.attempts.Pop();Restore(a);
            if(a.Prelude is {} prelude)
            {
                prelude.Returned=true;
                if(prelude.Outcome.HasValue)h.ResumePaid(prelude);
                else prelude.Waited=true;
                return;
            }
            h.FinishOriginal(a);
        });
        private void FinishOriginal(NativeAttempt a)
        {
            var h=this;
            var p=a.Play;if(p==null)return;
            int pendingVisualSteps=0;
            if(p.Paid && p.PreludeFailure==null && p.Delayed && a.Item?.status?.GetBuff("buff_timelock")?.effectList is { } queue)
                for(int i=0;i<queue.Count;i++)
                {
                    var entry=queue[i];if(!ReferenceEquals(entry.Item1,a.Item.dataConfig) ||
                        a.DelayedBaseline.Any(d=>ReferenceEquals(d,entry.Item2.GetInvocationList()[0])) ||
                        entry.Item2.GetInvocationList().Any(d=>h.claimedDelays.TryGetValue(d,out _)))continue;
                    var action=entry.Item2;var originalExecutor=a.Item.scriptExecutor;pendingVisualSteps++;p.PendingEffects++;
                    bool SameScope()=>ReferenceEquals(current,h)&&h.world.Current.Equals(p.Battle.Scope);
                    bool Live()=>SameScope()&&(a.TimelockSource is not {} paid||paid.SameBoard(h)&&paid.TargetLive());
                    void ReleaseSlot()
                    {
                        p.PendingEffects--;pendingVisualSteps--;
                        if(!SameScope())return;
                        if(pendingVisualSteps==0)h.world.EndVisual(p);
                        h.world.Settle(p);
                    }
                    void WithTarget(Action execute)
                    {
                        if(a.TimelockSource is not {} paid){execute();return;}
                        var previous=originalExecutor.Target;
                        try{originalExecutor.Target=paid.Attempt.Item is AttackCardItem?paid.Target:paid.ScriptTarget;execute();}
                        finally{originalExecutor.Target=previous;}
                    }
                    void FirstUse()
                    {
                        using var cause=p.Cause.Enter();
                        var prior=(CombatCardService.CurrentPlayId,CombatCardService.CurrentEffectStep);
                        try
                        {
                            prior=h.world.StartEffect(p);
                            WithTarget(()=>h.BlueprintDelay(p,originalExecutor,action));
                            h.world.Resolved(p);
                        }
                        catch{p.DelayedFault=true;if(a.TimelockSource!=null)h.world.CancelPaidAction(p,"已付款的延迟脚本未完整返回。");throw;}
                        finally{h.world.EndEffect(prior);ReleaseSlot();}
                    }
                    void ExpireUnsettled()
                    {
                        p.DelayedFault=true;
                        if(SameScope())h.world.CancelPaidAction(p,"延迟脚本执行前，原战斗主体或目标已失效。");
                        ReleaseSlot();
                    }
                    queue[i]=(entry.Item1,BindTimelock(Live,FirstUse,()=>WithTarget(action),ExpireUnsettled));
                    h.claimedDelays.Add(queue[i].Item2,new object());
                }
            try{h.world.Finish(p);}finally{if(pendingVisualSteps==0||!p.Finished)h.world.EndVisual(p);}
            h.world.Pump();
        }
        // timekeeper_8 and timekeeper_13 can deliberately invoke the same slot twice. Replays
        // execute in their caller's action context; the original paid operation settles once.
        private static Action BindTimelock(Func<bool> live,Action first,Action repeat,Action expireUnsettled)
        {
            bool claimed=false,retired=false;
            return ()=>
            {
                if(retired)return;
                if(!live()){retired=true;if(!claimed)expireUnsettled();return;}
                if(claimed){repeat();return;}
                claimed=true;
                try{first();}catch{retired=true;throw;}
            };
        }
        private readonly Dictionary<DataConfig,Stack<HashSet<CardItem>>> creationBaselines=new Dictionary<DataConfig,Stack<HashSet<CardItem>>>();
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CardItem,object> countedViews=new System.Runtime.CompilerServices.ConditionalWeakTable<CardItem,object>();
        private sealed class Construction
        {
            internal DataConfig Data=null!;
            internal CardItem? View;
            internal CombatCardService.Arrival? Fact;
        }
        private readonly Stack<Construction> construction=new();
        private static void BeforeHandLayout(ModHookContext c)=>Call(h=>
        {
            if(h.construction.Count==0)return;
            var frame=h.construction.Peek();
            if(frame.View!=null || !h.creationBaselines.TryGetValue(frame.Data,out var stack) || stack.Count==0)return;
            var old=stack.Peek();
            var cards=FightUI.cardItemList.Where(v=>v!=null && ReferenceEquals(v.dataConfig,frame.Data) &&
                !old.Contains(v) && !h.countedViews.TryGetValue(v,out _)).Take(2).ToArray();
            if(cards.Length!=1)return;
            frame.View=cards[0];
            h.countedViews.Add(frame.View,new object());
            var id=h.ControlId(frame.View);
            h.queuedIds.Remove(frame.Data);
            frame.Fact=h.world.RegisteredHand(id,Definition(frame.Data));
        });
        private static void Building(ModHookContext c)=>Call(h=>
        {
            if(c.Arguments.Length!=1||c.Arguments[0] is not DataConfig d)return;
            h.construction.Push(new Construction{Data=d});
            if(!h.creationBaselines.TryGetValue(d,out var stack))h.creationBaselines[d]=stack=new Stack<HashSet<CardItem>>();
            stack.Push(new HashSet<CardItem>(FightUI.cardItemList.Where(v=>v!=null&&ReferenceEquals(v.dataConfig,d))));h.creating.Add(d);
        });
        private static void Built(ModHookContext c)=>Call(h=>
        {
            if(c.Arguments.Length!=1 || !(c.Arguments[0] is DataConfig d))return;
            if(!h.creationBaselines.TryGetValue(d,out var stack)||stack.Count==0)return;
            var old=stack.Pop();if(stack.Count==0){h.creationBaselines.Remove(d);h.creating.Remove(d);}
            var frame=h.construction.Count!=0 && ReferenceEquals(h.construction.Peek().Data,d)?h.construction.Pop():null;
            if(frame?.Fact!=null)
            {
                h.world.Entered(frame.Fact.Fact.InstanceId,frame.Fact.Fact.NativeId,frame.Fact);
                if(frame.View!=null && FightUI.cardItemList.Contains(frame.View)){h.DrawCost(frame.View,false);h.DrawProperties(frame.View);}
                return;
            }
            var built=FightUI.cardItemList.Where(v=>v!=null&&ReferenceEquals(v.dataConfig,d)&&!old.Contains(v)&&!h.countedViews.TryGetValue(v,out _)).ToArray();
            if(built.Length==1)
            {
                var control=built[0];h.countedViews.Add(control,new object());var id=h.ControlId(control);h.queuedIds.Remove(d);h.world.Entered(id,Definition(d));if(control!=null && FightUI.cardItemList.Contains(control)){h.DrawCost(control,false);h.DrawProperties(control);}
            }
        });
        private readonly Stack<Aura.Core.Api.Hosting.ScopeRef?> turnStarts=new();
        // IsReset is cleared inside Init. Expire before synchronous listeners, but preserve the
        // native return boundary for releasing deferred draws and refreshing the hand.
        private static void BeginningTurn(ModHookContext c)=>Call(h=>
        {
            var scope=h.IsLocalBattle(h.world.Player) && !(FightUI.IsReset && UI!=null)?h.world.Current:null;
            h.turnStarts.Push(scope);
            if(!scope.HasValue)return;
            h.turn++;h.world.ExpireTurn();
        });
        private static void Turn(ModHookContext c)=>Call(h=>
        {
            if(h.turnStarts.Count==0 || h.turnStarts.Pop() is not {} scope || !h.world.Current.Equals(scope) ||
                !h.IsLocalBattle(h.world.Player))return;
            h.world.Pump();h.RefreshCosts();
        });
        private static void RedrawPile(ModHookContext c)=>Call(h=>{if(c.Target is DisplayCard item)h.DrawProperties(item);});
        private static void Redraw(ModHookContext c)=>Call(h=>{if(c.Target is CardItem item){h.DrawCost(item,false);h.DrawProperties(item);}});
        private static void Rebinding(ModHookContext c)=>Call(h=>{if(c.Target is CardItem item && item.dataConfig!=null && FightUI.cardItemList.Contains(item))h.ControlId(item);});
        private static void Leaving(ModHookContext c)=>Call(h=>{if(c.Target is CardItem item && item.dataConfig!=null)h.leaving.Push((item.dataConfig,h.ControlId(item)));});
        private static void SlotReleased(ModHookContext c)=>Call(h=>{if(h.leaving.Count>0)h.leaving.Pop();h.world.Pump();});
        private static void Burned(ModHookContext c)=>Call(h=>
        {
            if(c.Target is CardItem item&&h.leaving.Count>0&&ReferenceEquals(h.leaving.Peek().data,item.dataConfig))
            {
                var left=h.leaving.Pop();
                // Native BurnCard listeners run before the hand and battle roster are updated. They may return this exact card to a pile.
                if(item.hasDone&&h.Read(h.world.Player).Find(left.id)==null&&!h.roster.Any(s=>s.Id==left.id))
                    h.removedInstances[left.id]=left.data;
            }
            h.world.Pump();
        });
    }
}
