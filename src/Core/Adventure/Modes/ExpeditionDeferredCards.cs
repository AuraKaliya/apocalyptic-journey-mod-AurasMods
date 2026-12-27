using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Data.Save;
using Newtonsoft.Json;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes;

internal enum DeferredCardAction { AwaitReceipt, RecordOwnership, NoSpace, GiveDeck, GiveReserve }

// The grant and its costs finish together. An overflow card is a distinct
// entitlement to the original physical instance, never another random draw.
internal sealed class ExpeditionDeferredCard
{
    internal const string Pending="deferred";
    public string Decision="",Member="",Step="",Definition="",Instance="",Rule="";
    internal bool ValidFor(string player)=>Member==player&&Decision.Length==64&&Step.Length==64&&
        Guid.TryParseExact(Step.Substring(0,32),"N",out var id)&&id.ToString()==Instance&&
        !string.IsNullOrWhiteSpace(Definition)&&!string.IsNullOrWhiteSpace(Rule);

    internal bool Matches(ExpeditionAssetStep step)=>step.Id==Step&&step.Kind==ExpeditionEffect.GiveCards&&
        step.Definition==Definition&&step.Instance==Instance&&step.Rule==Rule&&step.Native.SequenceEqual(new[]{Pending});
    internal bool Received(NativeModes.CardMark mark)=>mark.Id==Instance&&mark.Definition==Definition&&
        mark.Life>0&&(!mark.Absent||mark.Life>1);

    internal DeferredCardAction Decide(string owner,string? existing,bool recorded,bool deckRoom,bool reserveRoom)
    {
        if(!ValidFor(owner))throw new InvalidOperationException("待领原牌与本人的身份不符。");
        if(existing!=null&&existing!=Definition)
            throw new InvalidOperationException("待领实牌的身份与现有牌组冲突。");
        if(recorded)return DeferredCardAction.AwaitReceipt;
        if(existing!=null)return DeferredCardAction.RecordOwnership;
        if(deckRoom)return DeferredCardAction.GiveDeck;
        return reserveRoom?DeferredCardAction.GiveReserve:DeferredCardAction.NoSpace;
    }
    internal DeferredCardAction Plan(RoleTable role,bool recorded,out DataConfig? found)
    {
        found=role.cardList.Concat(role.UnCardList).SingleOrDefault(c=>c.InstanceID==Instance);
        return Decide(role.Id,found==null?null:found.data["Id"]??throw new InvalidOperationException("待领实牌缺少定义。"),
            recorded,role.cardList.Count<role.CardTopCount,role.UnCardList.Count<role.MaxAlCardCount);
    }
}

internal sealed partial class ExpeditionChoiceBook
{
    [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)]
    public List<ExpeditionDeferredCard>? Deferred;
    internal ExpeditionDeferredCard[] DeferredFor(string member)=>Deferred?.Where(c=>c.Member==member).ToArray()??
        Array.Empty<ExpeditionDeferredCard>();
    internal bool ValidDeferred()=>Deferred==null||Deferred.All(c=>c!=null&&c.ValidFor(c.Member)&&
        Rows.TryGetValue(c.Decision,out var row)&&row.Proofs.ContainsKey(c.Member)&&
        row.Approvals.TryGetValue(c.Member,out var approved)&&approved.Plan.Order==row.Operation(c.Member)&&
        approved.Plan.Player==c.Member&&approved.Plan.Steps.Any(c.Matches))&&
        Deferred.Select(c=>c.Step).Distinct(StringComparer.Ordinal).Count()==Deferred.Count;
    internal void ReserveCards(ExpeditionDecision row,string actor,ExpeditionApproval approval)
    {
        foreach(var s in approval.Plan.Steps.Where(s=>s.Kind==ExpeditionEffect.GiveCards&&s.Native.SequenceEqual(new[]{ExpeditionDeferredCard.Pending})))
        {
            var card=new ExpeditionDeferredCard{Decision=row.Id,Member=actor,Step=s.Id,Definition=s.Definition,Instance=s.Instance,Rule=s.Rule};
            if(!card.ValidFor(actor)||approval.Plan.Order!=row.Operation(actor)||approval.Plan.Player!=actor)
                throw new InvalidOperationException("待领原牌与受益人或原操作不符。");
            var earlier=Deferred?.SingleOrDefault(item=>item.Step==s.Id);
            if(earlier!=null)
            {
                if(earlier.Member!=actor||earlier.Decision!=row.Id||!earlier.Matches(s))
                    throw new InvalidOperationException("同一待领操作出现了不同的实牌。");
                continue;
            }
            (Deferred??=new List<ExpeditionDeferredCard>()).Add(card);
        }
    }
}

internal sealed partial class NativeModes
{
    private string deferredNotice="";
    private void InsertExpeditionCard(RoleTable role,string definition,string instance,string destination,bool deferred=false)
    {
        var asset=new OpeningAsset{Definition=definition,Instance=instance}.Create(DataType.Card);
        if(installedPlan?.Expedition?.CardRules is {} rules)WriteAcquiredTag(role,asset,rules,OwnerIdentity(role));
        if(destination=="deck"&&role.cardList.Count<role.CardTopCount)role.cardList.Add(asset);
        else if(destination=="reserve"&&role.UnCardList.Count<role.MaxAlCardCount)role.UnCardList.Add(asset);
        else throw new InvalidOperationException("原生收牌位置已改变。");
        if(!ExpeditionGrant.PhysicalCards(role).Any(c=>ReferenceEquals(c,asset)))
            throw new InvalidOperationException("原生赠牌没有进入角色。");
        if(deferred)ObserveCardLife(role,asset,installedPlan!.Expedition!.CardRules,false);
    }

    // A later native removal still proves delivery. The original ID cannot be
    // reissued if an upload or the host's acknowledgement arrived late.
    private bool CardConfirmed(ExpeditionDeferredCard card)=>confirmedCards.TryGetValue(card.Member,out var proof)&&
        proof.Save==World.CurrentSave&&proof.Mode==installedPlan!.ModeId&&proof.Owner==card.Member&&
        proof.Cards.Any(card.Received);

    private void SettleDeferredCards(ExpeditionFloor floor)
    {
        if(LocalFinale()!=null||installedPlan?.Expedition?.Choices==null)return;
        ExpeditionDeferredCard[] pending;
        if(World.IsRemote)
        {
            if(!replicaChoicesScope.Equals(World.ActiveScope)||remoteProgress.Run!=floor.Run)return;
            pending=remoteProgress.Deferred;
        }
        else
        {
            var source=ChoiceBook(floor);
            if(source.Deferred?.Any(CardConfirmed)==true)
            {
                var book=source.ForEdit();
                book.Deferred!.RemoveAll(CardConfirmed);
                PersistDecisions(floor,book);
                source=book;
            }
            pending=source.DeferredFor(World.LocalMember);
        }
        if(pending.Length==0){deferredNotice="";return;}
        if(!World.HostAccess.HasLocalPlayer||RoleTable.Instance is not RoleTable role||!role.IsStarted||
            role.Id!=World.LocalMember||HoldsRoleForOriginalOperation(role.Id)||!ExpeditionGrant.Identified(role))return;
        ObserveCardCollections(role);
        int inserted=0,waiting=0,unavailable=0;
        foreach(var card in pending)
        {
            var life=Life(role,card.Instance);
            if(life!=null&&life.Definition!=card.Definition)throw new InvalidOperationException("待领实牌与本人存取凭据不符。");
            var action=card.Plan(role,life!=null,out var found);
            switch(action)
            {
                case DeferredCardAction.AwaitReceipt:continue;
                case DeferredCardAction.RecordOwnership:ObserveCardLife(role,found!,installedPlan.Expedition.CardRules,false);continue;
                case DeferredCardAction.NoSpace:waiting++;continue;
            }
            if(!ExpeditionGrant.PublishedCard(card.Definition)||World.OpeningSource(DataType.Card,card.Definition)!=card.Rule)
            {waiting++;unavailable++;continue;}
            string destination=action==DeferredCardAction.GiveDeck?"deck":"reserve";
            InsertExpeditionCard(role,card.Definition,card.Instance,destination,true);
            inserted++;
        }
        if(inserted!=0)GameSaveManager.UpdateRoles(role);
        string notice=waiting>0?"还有 "+waiting+" 张赠牌待领。"+(unavailable>0?"原卡来源恢复后会继续补领。":"腾出空位后回到地图自动领取。"):"";
        if(inserted>0||notice.Length>0&&notice!=deferredNotice)
            UIManager.Instance?.ShowTip((inserted>0?"已补领 "+inserted+" 张赠牌。":"")+notice);
        deferredNotice=notice;
    }
}
