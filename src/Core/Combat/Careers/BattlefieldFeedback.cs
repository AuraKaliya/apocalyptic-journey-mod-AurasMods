using System;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Combat.Careers;

// Public scalars only. Local assets still require the same provider and usage binding.
internal struct FieldDisplayValues
{
    public string Provider;
    public int Maximum,Percent,Bonus;
    internal bool Valid(int stacks)=>!string.IsNullOrEmpty(Provider)&&Maximum is >=1 and <=100000&&
        stacks>0&&stacks<=Maximum&&Percent is >=0 and <=100&&Bonus is >=0 and <=100000;
}

[Flags]
internal enum FieldCue { None=0, Enter=1, Increase=2, Applied=4, Healing=8, Bonus=16, Charged=32, Bloom=64, Crystal=128 }

// Last observed sequence per kind. A projection may coalesce several reactions between two frames.
// No recipient, body, hit count or private benefit is included.
internal struct FieldFeedback
{
    public long Revision,Sequence,Charged,Bloom,Crystal,Settlement;
    public int Round;
    public FieldCue Effects;

    internal static FieldCue Confirmed(string outcome,int before,int after,bool healingReturned,int hp,int recovered,
        bool bonusReturned,int priorBonus,int afterBonus)
    {
        if(outcome=="NativeReturned"&&before>=0&&after>before)return FieldCue.Applied;
        if(outcome!="HealingObserved"||!healingReturned)return FieldCue.None;
        var result=hp>=0&&recovered>hp?FieldCue.Healing:FieldCue.None;
        if(bonusReturned&&priorBonus>=0&&afterBonus>priorBonus)result|=FieldCue.Bonus;
        return result;
    }

    internal bool Settle(long revision,int round,FieldCue effects)
    {
        if(round<=Round||effects==FieldCue.None)return false;
        Revision=revision;Round=round;Effects=effects;Settlement=++Sequence;return true;
    }
    internal bool React(long revision,string effect)
    {
        switch(effect)
        {
            case "charged":Charged=++Sequence;break;
            case "bloom":Bloom=++Sequence;break;
            case "crystal":Crystal=++Sequence;break;
            default:return false;
        }
        Revision=revision;return true;
    }
    internal FieldCue Since(long revision,long seen)
    {
        if(Revision!=revision||Sequence<=seen)return FieldCue.None;
        var result=Settlement>seen?Effects:FieldCue.None;
        if(Charged>seen)result|=FieldCue.Charged;
        if(Bloom>seen)result|=FieldCue.Bloom;
        if(Crystal>seen)result|=FieldCue.Crystal;
        return result;
    }
}

// Owned by a single local battle, never by a pooled widget or a scenery lease.
internal struct FieldCursor
{
    private string? nonce,field;
    private long revision,sequence,entered;
    private int stacks;
    private bool opening;
    internal bool Connected=>nonce!=null;
    internal string? Session=>nonce;
    internal long Activation=>entered;
    internal long Revision=>revision;
    internal void Reset(bool nativeOpening=false){this=default;opening=nativeOpening;}
    internal FieldCue Observe(string session,BattleFieldSnapshot current,long activation,FieldFeedback feedback)
    {
        bool same=nonce==session;
        if(same&&(current.Revision<revision||current.Revision==revision&&feedback.Sequence<sequence))return FieldCue.None;
        bool live=same||opening;
        FieldCue cue=FieldCue.None;
        if(live&&current.Stacks>0&&current.Field.Length>0)
        {
            if(field!=current.Field||entered!=activation)cue=FieldCue.Enter;
            else if(current.Stacks>stacks)cue=FieldCue.Increase;
            cue|=feedback.Since(current.Revision,same&&revision==current.Revision?sequence:0);
        }
        nonce=session;opening=false;field=current.Field;revision=current.Revision;entered=activation;
        stacks=current.Stacks;sequence=feedback.Sequence;
        return cue;
    }
}

internal sealed partial class CareerRuleService
{
    internal long FieldFeedbackVersion {get;private set;}
    private bool sendFieldFeedback;
    private const string FieldChannel="Combat.CareerFields.v1";

    internal FieldDisplayValues ActiveDisplay(ScopeRef scope,BattleFieldSnapshot state)
    {
        if(!fieldSlots.TryGetValue(scope,out var slot)||!ReferenceEquals(slot.State,state))return default;
        var values=IsFieldAuthority?FieldDisplay(state.Field):slot.Display;
        return values.Valid(state.Stacks)?values:default;
    }
    internal FieldCue ObserveFeedback(ScopeRef scope,BattleFieldSnapshot state,ref FieldCursor cursor)
    {
        if(!fieldSlots.TryGetValue(scope,out var slot)||!ReferenceEquals(slot.State,state))return FieldCue.None;
        return cursor.Observe(slot.Nonce,state,slot.Activation,slot.Feedback);
    }

    private bool CurrentOrder(Slot slot,FieldOrder order,int round)
    {
        var permit=order.Permit;
        return order.Round==round&&permit.Nonce==slot.Nonce&&permit.Room==slot.Room&&permit.Members==slot.Membership&&
            permit.Field==slot.State.Field&&permit.Revision==slot.State.Revision&&permit.Stacks==slot.State.Stacks&&
            fieldRules.TryGetValue(permit.Field,out var rule)&&permit.Signature==rule.Signature;
    }
    private static FieldCue Observed(OwnerReceipt receipt,FieldPermit permit)=>
        receipt.Permit!=permit.Id||receipt.Actor!=permit.Member?FieldCue.None:
        FieldFeedback.Confirmed(receipt.Outcome,receipt.Prior,receipt.After,receipt.HealStatus=="Returned",
            receipt.HealthBefore,receipt.HealthAfter,permit.CapAmount>0&&receipt.BonusStatus=="Returned",receipt.BonusBefore,receipt.BonusAfter);

    private void ConfirmOpening(Slot slot,RoundWindow window)
    {
        var effects=FieldCue.None;
        foreach(string id in window.Orders)
        {
            var key=(window.Scope,id);
            if(!fieldOrders.TryGetValue(key,out var order)||!CurrentOrder(slot,order,window.Number)||
                !fieldCompletions.TryGetValue(key,out var receipt)||!receipt.Round)continue;
            effects|=Observed(receipt,order.Permit);
            if(!string.IsNullOrEmpty(receipt.ChildOverflow)&&fieldCompletions.TryGetValue((window.Scope,receipt.ChildOverflow),out var child)&&
                child.ParentOrder==id)effects|=Observed(child,order.Permit);
        }
        if(slot.Feedback.Settle(slot.State.Revision,window.Number,effects))FieldFeedbackVersion++;
    }

    // Native execution may already have resumed. A delayed parent or its overflow can still
    // acknowledge the current opening once, without altering the frozen gameplay snapshot.
    private void ConfirmLateReceipt(ScopeRef scope,OwnerReceipt receipt)
    {
        var id=receipt.Round?receipt.Id:receipt.ParentOrder;
        if(string.IsNullOrEmpty(id)||!fieldSlots.TryGetValue(scope,out var slot)||slot.Opening is not {Frozen:true} facts||
            opening is not {} window||!scope.Equals(window.Scope)||window.Number!=facts.Round||
            UnityEngine.Time.realtimeSinceStartupAsDouble>window.FeedbackUntil||
            !fieldOrders.TryGetValue((scope,id),out var order)||!CurrentOrder(slot,order,facts.Round)||
            !receipt.Round&&(!fieldCompletions.TryGetValue((scope,id),out var parent)||parent.ChildOverflow!=receipt.Id)||
            !slot.Feedback.Settle(slot.State.Revision,facts.Round,Observed(receipt,order.Permit)))return;
        FieldFeedbackVersion++;sendFieldFeedback=true;
    }

    internal void ConfirmElementField(ScopeRef scope,BattleFieldSnapshot? original,string effect)
    {
        if(original==null||!IsFieldAuthority||!scopes.IsLive(scope)||!fieldSlots.TryGetValue(scope,out var slot)||
            slot.Room!=network.CurrentMembership.RoomId||slot.Membership!=network.CurrentMembership.Generation||
            original.Field!=slot.State.Field||original.Revision!=slot.State.Revision||original.Stacks<=0||
            !slot.Feedback.React(original.Revision,effect))return;
        FieldFeedbackVersion++;sendFieldFeedback=true;
    }
}
