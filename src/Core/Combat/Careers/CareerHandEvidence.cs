using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class HandStamp
        {
            public string Token="",Digest="",Room="";
            public int Count;
            public long Sequence,Membership;
        }
        private sealed class HandPicture
        {
            internal HandStamp Stamp=null!;
            internal IReadOnlyDictionary<string,CardItem> Items=null!;
        }
        private sealed class HandOutcome
        {
            public string Intent="",Token="";
            public bool Applied;
            public int Count;
            public string Reason="";
        }
        private readonly Dictionary<ScopeRef,HandPicture> originalHands=new Dictionary<ScopeRef,HandPicture>();
        private readonly Dictionary<ScopeRef,string> sentHands=new Dictionary<ScopeRef,string>();
        private readonly Dictionary<(ScopeRef Scope,string Member),HandStamp> peerHands=new Dictionary<(ScopeRef,string),HandStamp>();
        private readonly Dictionary<(ScopeRef Scope,string Intent,string Member),HandOutcome> deliveredHands=new Dictionary<(ScopeRef,string,string),HandOutcome>();
        private readonly HashSet<(ScopeRef Scope,string Intent,string Member)> displayedHands=new HashSet<(ScopeRef,string,string)>();
        private static bool SameStamp(HandStamp a,HandStamp b)=>a.Token==b.Token&&a.Digest==b.Digest&&a.Count==b.Count&&a.Sequence==b.Sequence&&a.Room==b.Room&&a.Membership==b.Membership;
        private static Result<Unit> Refuse(string reason)=>Result<Unit>.Failure(CoreErrorCode.StaleRevision,reason);
        private void RegisterHandEvidence(OperationCoordinator operations)
        {
            var r=commands.RegisterNetworkAction<HandStamp>(new NetworkActionSpec("CareerHandEvidence",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
                "Career.HandEvidence.Validate.1","Career.HandEvidence.Store.1"),ValidateStamp,(stage,c)=>
            {
                var saved=operations.StageMemory(system,stage,"career-hand-evidence/"+c.Player.Id,()=>ValidateStamp(c),()=>peerHands[(c.Scope,c.Player.Id)]=c.Payload);
                return saved.IsSuccess?Result<string>.Success("{}"):Result<string>.Failure(saved.Error);
            });
            if(!r.IsSuccess)throw new InvalidOperationException(r.Error.Message);
            var result=commands.RegisterNetworkAction<HandOutcome>(new NetworkActionSpec("CareerHandOutcome",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
                "Career.HandOutcome.Validate.1","Career.HandOutcome.Store.1"),ValidateOutcome,(stage,c)=>
            {
                var saved=operations.StageMemory(system,stage,"career-hand-result/"+c.Player.Id+"/"+c.Payload.Intent,()=>ValidateOutcome(c),
                    ()=>deliveredHands[(c.Scope,c.Payload.Intent,c.Player.Id)]=c.Payload,()=>
                    {
                        if(c.Payload.Intent.StartsWith(scopes.LocalPlayer.Id+"/",StringComparison.Ordinal))PresentHandReport(c.Scope,c.Player.Id,c.Payload);
                        network.ProjectionsChanged();
                    });
                return saved.IsSuccess?Result<string>.Success("{}"):Result<string>.Failure(saved.Error);
            });
            if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);
        }
        private Result<Unit> ValidateStamp(NetworkActionContext<HandStamp> c)
        {
            var p=c.Payload;var room=network.CurrentMembership;
            if(p==null||!room.Connected||p.Room!=room.RoomId||p.Membership!=room.Generation||!Guid.TryParseExact(p.Token,"N",out _)||
                p.Digest==null||p.Digest.Length!=64||!p.Digest.All(Uri.IsHexDigit)||p.Count<0||p.Count>4096||p.Sequence<1)
                return Refuse("Hand evidence belongs to a different room or is incomplete.");
            if(peerHands.TryGetValue((c.Scope,c.Player.Id),out var old)&&old.Membership==p.Membership&&
                (old.Sequence>p.Sequence||old.Sequence==p.Sequence&&!SameStamp(old,p)))return Refuse("A newer physical hand revision is already recorded.");
            return Result<Unit>.Success(Unit.Value);
        }
        private Result<Unit> ValidateOutcome(NetworkActionContext<HandOutcome> c)
        {
            var p=c.Payload;if(p==null||string.IsNullOrEmpty(p.Intent)||!marks.TryGetValue((c.Scope,p.Intent,c.Player.Id),out var m)||
                m.Membership!=network.CurrentMembership.Generation||m.Room!=network.CurrentMembership.RoomId||p.Token!=(m.Hand?.Token??"")||
                p.Count!=(p.Applied?m.Hand?.Count??-1:0)||p.Reason==null||p.Reason.Length>512)
                return Refuse("This member has no matching original hand award.");
            if(deliveredHands.TryGetValue((c.Scope,p.Intent,c.Player.Id),out var old)&&(old.Count!=p.Count||old.Applied!=p.Applied||old.Token!=p.Token))
                return Refuse("The member already reported a different checked outcome.");
            return Result<Unit>.Success(Unit.Value);
        }
        private HandPicture? ObserveHand(ScopeRef scope,bool publish,bool invalidate=false)
        {
            var room=network.CurrentMembership;
            if(!room.Connected||!cards.Current.Equals(scope)||UIManager.Instance?.GetUI<FightUI>("FightUI")==null||FightUI.cardItemList==null)return null;
            var items=new Dictionary<string,CardItem>(StringComparer.Ordinal);
            foreach(var item in FightUI.cardItemList.ToArray())
            {
                if(item==null||item.dataConfig==null||cards.GetBattleCardId(item) is not string id||items.ContainsKey(id))return null;
                items.Add(id,item);
            }
            string digest=AtomicFileStore.Key(JsonConvert.SerializeObject(items.Keys.OrderBy(s=>s,StringComparer.Ordinal)));
            originalHands.TryGetValue(scope,out var old);
            if(old==null||invalidate||old.Stamp.Room!=room.RoomId||old.Stamp.Membership!=room.Generation||old.Stamp.Digest!=digest)
            {
                old=new HandPicture{Items=items,Stamp=new HandStamp{Room=room.RoomId,Membership=room.Generation,Count=items.Count,
                    Sequence=(old?.Stamp.Sequence??0)+1,Token=Guid.NewGuid().ToString("N"),Digest=digest}};
                originalHands[scope]=old;
            }
            else old.Items=items;
            if(room.IsHost)peerHands[(scope,room.LocalMember)]=old.Stamp;
            else if(publish&&(!sentHands.TryGetValue(scope,out var token)||token!=old.Stamp.Token))
            {
                var send=commands.SubmitNetworkAction(new NetworkActionRequest<HandStamp>(system.Provider.Value+"/CareerHandEvidence",1,scope,"hand-"+old.Stamp.Token,old.Stamp));
                if(send.IsSuccess)sentHands[scope]=old.Stamp.Token;
            }
            return old;
        }
        private Marked[] FreezeRecipients(ScopeRef scope,Declaration rule)
        {
            var room=network.CurrentMembership;ObserveHand(scope,false);
            return room.Members.Select(member=>
            {
                peerHands.TryGetValue((scope,member),out var stamp);
                if(stamp!=null&&(stamp.Room!=room.RoomId||stamp.Membership!=room.Generation))stamp=null;
                return new Marked{Provider=rule.Provider,Member=member,Room=room.RoomId,Membership=room.Generation,Hand=stamp,
                    Tags=rule.Spec.PartyHandTags.ToArray(),Once=rule.Spec.OnceHandTags.ToArray()};
            }).ToArray();
        }
        private void ReportHand(ScopeRef scope,string intent,Marked mark,bool applied,int count,string reason)
        {
            var report=new HandOutcome{Intent=intent,Token=mark.Hand?.Token??"",Applied=applied,Count=count,Reason=reason};
            if(network.CurrentMembership.IsHost)deliveredHands[(scope,intent,mark.Member)]=report;
            else commands.SubmitNetworkAction(new NetworkActionRequest<HandOutcome>(system.Provider.Value+"/CareerHandOutcome",1,scope,
                "result-"+AtomicFileStore.Key(intent),report));
            PresentHandReport(scope,mark.Member,report);
        }
        private void PresentHandReport(ScopeRef scope,string member,HandOutcome receipt)
        {
            if(!displayedHands.Add((scope,receipt.Intent,member)))return;
            Diag.For(log, "career.party-hands")?.Write(
                ("scope", scope.InstanceId), ("intent", receipt.Intent), ("member", member),
                ("count", receipt.Count), ("result", (receipt.Applied?"Applied":"NeedsReconciliation")), ("reason", receipt.Reason));
            if(!receipt.Applied)UIManager.Instance?.GetUI<CaptionUI>("CaptionUI")?.ShowCaption(member+" · "+receipt.Reason,CaptionStyle.Top,3f,1.5f,3);
        }
        private static void NativeHandChanged(ModHookContext input)
        {
            var w=CareerScriptBridge.Current;
            if(w?.cards.Current is ScopeRef scope){w.ObserveHand(scope,false);foreach(var entry in w.active.Values)entry.RecordDeck?.Invalidate();}
        }
        private void ReleaseHandEvidence(ScopeRef scope)
        {
            originalHands.Remove(scope);sentHands.Remove(scope);
            foreach(var k in peerHands.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())peerHands.Remove(k);
            foreach(var k in deliveredHands.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())deliveredHands.Remove(k);
            displayedHands.RemoveWhere(k=>k.Scope.Equals(scope));
        }
        private void CloseHandEvidence(){peerHands.Clear();originalHands.Clear();sentHands.Clear();deliveredHands.Clear();displayedHands.Clear();}
    }
}
