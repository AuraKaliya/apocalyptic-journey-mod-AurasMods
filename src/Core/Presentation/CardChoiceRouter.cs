using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Combat.Cards;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Presentation;

internal sealed partial class ChoiceRouter
{
    internal void AfterCardsReleased(Action action)=>mainThread.Enqueue(action);
    internal CombatCardService? Cards;
    internal Func<ScopeRef,string?,string?,Func<CombatCardView,bool>?>? HandSuggestion;
    internal Action<ScopeRef,string,string,string,CardSelectionResult>? RecordCards;
    internal Action<ScopeRef,string,string,string,long>? RecordPickup;
    private void SelectionEvent(SessionAccess owner,ScopeRef battle,string operation,string status,int candidates,int selected)
        =>Diag.For(log,"gui.cards.selection")?.Write(("provider",owner.Provider),("module",owner.Module),
            ("scope",battle.InstanceId),("scopeKind",ScopeKind.Battle),("operation",operation),("status",status),
            ("candidates",candidates),("selected",selected));

    internal void RecordSelection(SessionAccess owner,ScopeRef battle,string operation,string title,string status,CardSelectionResult outcome)
    {
        SelectionEvent(owner,battle,operation,status,outcome.Candidates.Count,outcome.Selected.Count);
        RecordCards?.Invoke(battle,operation,title,status,outcome);
    }

    internal sealed class CardOffer
    {
        internal CardSelectionRequest Spec=null!;
        internal Func<bool> Live=null!;
        internal Func<CombatCardView,bool> Eligible=null!;
        internal Func<CombatCardView,bool>? Suggested;
        internal Action<CardSelectionResult> Complete=null!;
        internal CombatCardView[] Shown=Array.Empty<CombatCardView>();
        internal HashSet<(string,string)> Original=new();
        internal Action Release=()=>{};
        internal readonly List<string> Picked=new();
        internal int Focus;
        internal float Scroll;
        internal void Rebind(CombatCardView[] current)
        {
            // A suspended choice can return with a different pile order. Never
            // transfer focus to a namesake just because it took the same slot.
            var before=Focus>=0&&Focus<Shown.Length?Shown[Focus]:null;
            int next=before==null?-1:Array.FindIndex(current,c=>c.InstanceId==before.InstanceId&&c.NativeId==before.NativeId);
            if(next<0||next!=Focus)Scroll=0;
            Focus=Math.Max(0,next);
            Shown=current;
        }
        internal long RetryAfter;
        internal int Attempts;
        internal int Revision;
        internal bool Toggle(string id)
        {
            if(Picked.Remove(id))return false;
            if(Max==1)Picked.Clear();
            if(Picked.Count>=Max)return false;
            Picked.Add(id);
            return Spec.CompleteAtLimit&&Picked.Count==Max;
        }
        internal int Min=>Math.Min(Spec.Minimum,Shown.Length);
        internal int Max=>Math.Min(Spec.Maximum,Shown.Length);
    }

    private sealed partial class Service
    {
        public Result<Unit> ChooseCards(ScopeRef battle,CardSelectionRequest request,Func<CombatCardView,bool> eligible,Action<CardSelectionResult> complete)
            =>router.RequestCards(owner,battle,request,eligible,complete,()=>true);
    }

    private Result<CombatCardView[]> Candidates(SessionAccess owner,ScopeRef battle,CardOffer offer,bool quote=false)
    {
        if(!owner.IsActive||!scopes.IsLive(battle)||!offer.Live()||Cards==null)
            return Result<CombatCardView[]>.Failure(CoreErrorCode.ScopeClosed,"原战斗、行动者或目标已失效。");
        return Cards.SelectionSnapshot(owner,battle,c=>
            (offer.Spec.RefreshPool||offer.Original.Count==0||offer.Original.Contains((c.InstanceId,c.NativeId)))&&offer.Eligible(c),
            quote,offer.Spec.RequiresBattleDeck,offer.Spec.WaitForPool);
    }

    internal Result<Unit> RequestCards(SessionAccess owner,ScopeRef battle,CardSelectionRequest request,Func<CombatCardView,bool> eligible,
        Action<CardSelectionResult> complete,Func<bool> live,Action? release=null)
        =>RequestCards(owner,battle,request,eligible,complete,live,release,null);
    internal Result<Unit> RequestCards(SessionAccess owner,ScopeRef battle,CardSelectionRequest request,Func<CombatCardView,bool> eligible,
        Action<CardSelectionResult> complete,Func<bool> live,Action? release,Func<CombatCardView,bool>? suggested)
    {
        if(request==null||eligible==null||complete==null||battle.Kind!=ScopeKind.Battle)
            return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"需要战斗、选牌规则和结果处理器。");
        var check=owner.CheckWrite(battle);if(!check.IsSuccess)return check;
        var offer=new CardOffer{Spec=request,Eligible=eligible,Complete=complete,Live=live,Suggested=suggested};
        var read=Candidates(owner,battle,offer);
        if(!read.IsSuccess&&read.Error.Code!=CoreErrorCode.SourceUnavailable)return Result<Unit>.Failure(read.Error);
        if(read.IsSuccess)offer.Shown=read.Value;
        if(read.IsSuccess&&offer.Shown.Length==0)
        {
            var empty=new CardSelectionResult(false,read.Value,read.Value,read.Value);
            try
            {
                complete(empty);
                RecordSelection(owner,battle,Guid.NewGuid().ToString("N"),request.Title,"Empty",empty);
            }
            finally { release?.Invoke(); }
            return Result<Unit>.Success(Unit.Value);
        }
        offer.Original=offer.Shown.Select(c=>(c.InstanceId,c.NativeId)).ToHashSet();
        var def=new ChoiceRequest("Cards/"+Guid.NewGuid().ToString("N"),battle,request.Title,
            new[]{new ChoiceOption("Cards",request.Title)},request.CancelLabel!=null,true,false);
        var opened=Bind(owner).Request(def,_=>Result<Unit>.Failure(CoreErrorCode.Conflict,"请使用当前选牌请求。"));
        if(!opened.IsSuccess)return Result<Unit>.Failure(opened.Error);
        if(release!=null)offer.Release=release;
        entries[opened.Value].Cards=offer;Revision++;
        return Result<Unit>.Success(Unit.Value);
    }

    // Called on activation/resumption and on submit. Never scan the deck in idle frames.
    internal bool PrepareCards(Entry entry,Action<string>? failed=null)
    {
        if(entry!=Active||entry.Cards is not CardOffer offer||entry.Submitting)return false;
        if((long)System.Diagnostics.Stopwatch.GetTimestamp()<offer.RetryAfter)return false;
        var read=Candidates(entry.Owner,entry.Parent,offer,true);
        if(!read.IsSuccess)
        {
            if(read.Error.Code==CoreErrorCode.SourceUnavailable&&(offer.Spec.WaitForPool||offer.Attempts++<12))
            {offer.RetryAfter=(long)System.Diagnostics.Stopwatch.GetTimestamp()+System.Diagnostics.Stopwatch.Frequency*15/100;return false;}
            Finish(entry,ChoiceStatus.Invalidated,reason:read.Error.Message);failed?.Invoke(read.Error.Message);return false;
        }
        offer.Attempts=0;offer.RetryAfter=0;
        if(offer.Original.Count==0)offer.Original=read.Value.Select(c=>(c.InstanceId,c.NativeId)).ToHashSet();
        var surviving=read.Value.Select(c=>(c.InstanceId,c.NativeId)).ToHashSet();
        offer.Picked.RemoveAll(id=>!offer.Shown.Any(c=>c.InstanceId==id&&surviving.Contains((id,c.NativeId))));
        offer.Rebind(read.Value);offer.Revision++;
        if(offer.Shown.Length!=0)
        {
            SelectionEvent(entry.Owner,entry.Parent,entry.State.Request.InstanceId,"Presented",offer.Shown.Length,offer.Picked.Count);
            return true;
        }
        SubmitCards(entry,Array.Empty<string>(),false);
        return false;
    }
    internal void RetireCards(Entry entry)
    {
        if(queue.Contains(entry)&&!entry.Submitting)Finish(entry,ChoiceStatus.Invalidated,reason:"ActorEnded");
    }

    internal Result<ChoiceState> SubmitCards(Entry entry,IReadOnlyList<string> ids,bool cancel)
    {
        if(entry!=Active||entry.Submitting||entry.Cards is not CardOffer offer||!entry.Owner.CheckControl().IsSuccess)
            return Result<ChoiceState>.Failure(CoreErrorCode.Conflict,"选牌窗口已失效。");
        if(cancel&&offer.Spec.CancelLabel==null)return Result<ChoiceState>.Failure(CoreErrorCode.NotAuthorized,"本次选牌需要完成选择。");
        using var trace=Diag.Owner(log)?.ResumeTrace(entry.Trace);
        entry.Submitting=true;
        try
        {
            var read=Candidates(entry.Owner,entry.Parent,offer);
            if(!read.IsSuccess)
            {
                if(read.Error.Code==CoreErrorCode.SourceUnavailable)
                {
                    // Retrying an automatic submit must require a fresh choice.
                    if(offer.Spec.CompleteAtLimit)offer.Picked.Clear();
                    offer.Revision++;Revision++;
                }
                else Finish(entry,ChoiceStatus.Invalidated,reason:read.Error.Message);
                return Result<ChoiceState>.Failure(read.Error);
            }
            var now=read.Value;
            var valid=now.ToDictionary(c=>c.InstanceId,StringComparer.Ordinal);
            var shown=offer.Shown.ToDictionary(c=>c.InstanceId,StringComparer.Ordinal);
            var remaining=now.Where(c=>offer.Original.Contains((c.InstanceId,c.NativeId))).ToArray();
            CombatCardView? first=null;
            if(cancel&&offer.Spec.SelectFirstShownOnCancel&&offer.Shown.FirstOrDefault() is CombatCardView top&&
                valid.TryGetValue(top.InstanceId,out var candidate)&&top.NativeId==candidate.NativeId)first=candidate;
            if(now.Length>0&&((cancel&&(offer.Spec.SelectFirstShownOnCancel?first==null:remaining.Length==0))||(!cancel&&
                (ids.Count<Math.Min(offer.Spec.Minimum,now.Length)||ids.Count>offer.Spec.Maximum||ids.Distinct().Count()!=ids.Count||
                 ids.Any(id=>!shown.TryGetValue(id,out var old)||!valid.TryGetValue(id,out var item)||old.NativeId!=item.NativeId)))))
            {
                SelectionEvent(entry.Owner,entry.Parent,entry.State.Request.InstanceId,"Reselect",now.Length,0);
                offer.Picked.Clear();offer.Rebind(now);offer.Revision++;Revision++;
                if(remaining.Length==0)offer.Original=now.Select(c=>(c.InstanceId,c.NativeId)).ToHashSet();
                return Result<ChoiceState>.Failure(CoreErrorCode.StaleRevision,"候选牌已变化，请重新选择。");
            }
            var selected=first!=null?new[]{first}:cancel||now.Length==0?Array.Empty<CombatCardView>():ids.Select(id=>valid[id]).ToArray();
            var outcome=new CardSelectionResult(cancel,selected,now,remaining);
            offer.Complete(outcome);
            RecordSelection(entry.Owner,entry.Parent,entry.State.Request.InstanceId,offer.Spec.Title,now.Length==0?"Empty":cancel?"Cancelled":"Selected",outcome);
            if(queue.Contains(entry))Finish(entry,cancel?ChoiceStatus.Cancelled:ChoiceStatus.Submitted);
            return Result<ChoiceState>.Success(entry.State);
        }
        catch(Exception ex)
        {
            // The continuation may already have applied an effect. Never offer a second execution.
            if(queue.Contains(entry))Finish(entry,ChoiceStatus.Invalidated,reason:ex.GetBaseException().Message);
            return Result<ChoiceState>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);
        }
        finally{entry.Submitting=false;}
    }
}
