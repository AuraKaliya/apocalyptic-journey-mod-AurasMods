using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class BoardListener:IDisposable
        {
            private readonly SessionAccess owner;private Action? remove;
            internal BoardListener(SessionAccess owner,Action remove){this.owner=owner;this.remove=remove;}
            public void Dispose(){var cleanup=remove;if(cleanup==null)return;remove=null;cleanup();owner.RemoveCleanup(Dispose);}
        }
        private sealed class PartyRule
        {
            internal Declaration Rule=null!;internal string Version="";internal string? ResetOnBuffRemoved;internal HashSet<string> Ids=null!;
            internal readonly Dictionary<SessionAccess,Func<CareerPartyCard,CareerPartyResult>> Holders=new Dictionary<SessionAccess,Func<CareerPartyCard,CareerPartyResult>>();
        }
        private sealed class TeamOrder
        {
            public string Id="",Room="",Receiver="",Play="",Payer="",Rule="";
            public long Membership;
            public int Count,Step;
            internal int Accounted,Attempt;
            internal OperationId? Current;
            internal CoreErrorCode? PriorFailure;
            internal CareerDrawStatus Status;
            internal string Reason="";
            internal double Retry;
            internal readonly List<OperationId> Batches=new List<OperationId>();
            internal CareerDrawReceipt Receipt()=>new CareerDrawReceipt(Id,Play,Count,Accounted,Status,Reason,Batches);
        }
        private readonly Dictionary<string,PartyRule> partyRules=new Dictionary<string,PartyRule>(StringComparer.Ordinal);
        private readonly Dictionary<(ScopeRef Scope,string Rule,string Player),string> publicBoard=new Dictionary<(ScopeRef,string,string),string>();
        private readonly Dictionary<(ScopeRef Scope,string Rule,string Player,string Play),int> paidSteps=new Dictionary<(ScopeRef,string,string,string),int>();
        private readonly Dictionary<(ScopeRef Scope,string Id),TeamOrder> teamOrders=new Dictionary<(ScopeRef,string),TeamOrder>();
        private readonly Dictionary<(ScopeRef Scope,string Id),TeamOrder> localOrders=new Dictionary<(ScopeRef,string),TeamOrder>();
        private readonly Dictionary<(ScopeRef Scope,string Id),TeamOrder> terminalOrders=new Dictionary<(ScopeRef,string),TeamOrder>();
        private IDisposable? teamChannel;
        private Result<Unit> RegisterPartyCards(SessionAccess caller,string career,string version,IReadOnlyList<string> definitions,Func<CareerPartyCard,CareerPartyResult> resolve,string? resetOnBuffRemoved)
        {
            var ok=caller.CheckControl();if(!ok.IsSuccess)return ok;
            if(!ValidId(career)||!ValidId(version)||resolve==null||definitions==null||definitions.Count==0||definitions.Count>256||
                definitions.Distinct().Count()!=definitions.Count||!declarations.TryGetValue(career,out var d)||d.Provider!=caller.Provider.Value||
                !d.Handlers.ContainsKey(caller)||definitions.Except(d.Spec.Cards,StringComparer.Ordinal).Any()||resetOnBuffRemoved!=null&&!d.Spec.Buffs.Contains(resetOnBuffRemoved))
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"The party card rule must use the provider's original, registered card definitions.");
            if(partyRules.TryGetValue(career,out var previous)&&previous.Rule==d)
            {
                if(previous.Version!=version||previous.ResetOnBuffRemoved!=resetOnBuffRemoved||!previous.Ids.SetEquals(definitions))return Result<Unit>.Failure(CoreErrorCode.Conflict,"A different public-card transition is registered for this career.");
            }
            else partyRules[career]=previous=new PartyRule{Rule=d,Version=version,ResetOnBuffRemoved=resetOnBuffRemoved,Ids=new HashSet<string>(definitions,StringComparer.Ordinal)};
            if(!previous.Holders.ContainsKey(caller))
            {
                previous.Holders.Add(caller,resolve);
                caller.OnClose(()=>{previous.Holders.Remove(caller);if(previous.Holders.Count==0&&partyRules.TryGetValue(career,out var row)&&row==previous)partyRules.Remove(career);});
            }
            return Result<Unit>.Success(Unit.Value);
        }
        private void ConfigurePartyCards()
        {
            cards.RecordPayment+=PartyPayment;
            teamChannel=network.RegisterMemberProjection("Combat.CareerPartyDraws.v1",(scope,member)=>
            {
                var room=network.CurrentMembership;
                return teamOrders.Where(k=>k.Key.Scope.Equals(scope)&&k.Value.Receiver==member&&k.Value.Room==room.RoomId&&k.Value.Membership==room.Generation)
                    .ToDictionary(k=>k.Key.Id,k=>JsonConvert.SerializeObject(k.Value),StringComparer.Ordinal);
            },(scope,changes)=>
            {
                var room=network.CurrentMembership;if(!room.Connected||room.IsHost)return;
                foreach(var entry in changes.Where(c=>c.Value!=null))
                {
                    var row=JsonConvert.DeserializeObject<TeamOrder>(entry.Value!);
                    if(row!=null&&row.Id==entry.Key&&row.Receiver==room.LocalMember&&row.Room==room.RoomId&&row.Membership==room.Generation&&
                        row.Count>0&&row.Count<=4096&&row.Step>0&&ValidId(row.Play)&&ValidId(row.Rule)&&ValidId(row.Payer)&&!terminalOrders.ContainsKey((scope,row.Id))&&!localOrders.ContainsKey((scope,row.Id)))
                        localOrders[(scope,row.Id)]=row;
                }
            });
        }
        private void PartyPayment(ScopeRef scope,PublicCardPlay card)
        {
            var room=network.CurrentMembership;
            if(!scopes.IsLive(scope)||card.ExecutedEffects==0||!(room.Connected?room.IsHost:system.IsAuthority))return;
            foreach(var p in partyRules.Values.Where(p=>p.Ids.Contains(card.Definition)).ToArray())
            {
                if(!declarations.TryGetValue(p.Rule.Spec.Career,out var original)||original!=p.Rule)continue;
                var handler=p.Holders.FirstOrDefault(x=>x.Key.IsActive);if(handler.Value==null)continue;
                string id=p.Rule.Spec.Career+"/"+p.Version;var payer=(scope,id,card.Player.Id);var playback=(scope,id,card.Player.Id,card.PlayId);
                paidSteps.TryGetValue(playback,out int done);
                for(int step=done+1;step<=card.ExecutedEffects;step++)
                {
                    paidSteps[playback]=step;publicBoard.TryGetValue(payer,out var prior);
                    try
                    {
                        CareerPartyResult result;
                        using(ExecutionGuard.Restrict(handler.Key))result=handler.Value(new CareerPartyCard(card.Definition,card.PlayId,step,prior??""));
                        if(result==null||result.State==null||result.State.Length>1048576||result.DrawEach<0||result.DrawEach>4096)
                            throw new InvalidOperationException("The public card transition returned an invalid state or draw count.");
                        publicBoard[payer]=result.State;if(result.DrawEach==0)continue;
                        foreach(string member in room.Connected?room.Members:new[]{scopes.LocalPlayer.Id})
                        {
                            if(!AliveMember(member))continue;
                            var order=new TeamOrder{Room=room.RoomId,Membership=room.Generation,Receiver=member,Payer=card.Player.Id,Rule=id,Play=card.PlayId,Step=step,Count=result.DrawEach};
                            order.Id=AtomicFileStore.Key(JsonConvert.SerializeObject(new[]{id,card.Player.Id,card.PlayId,step.ToString(System.Globalization.CultureInfo.InvariantCulture),member}));
                            teamOrders[(scope,order.Id)]=order;if(member==scopes.LocalPlayer.Id)localOrders[(scope,order.Id)]=order;
                        }
                        network.ProjectionsChanged();
                    }
                    catch(Exception ex){Diag.For(log, "career.team-rule-rejected")?.Write(("career", id), ("play", card.PlayId), ("reason", ex.GetBaseException()));}
                }
            }
        }
        private void PartyBuffRemoved(ScriptExecutor script)
        {
            var room=network.CurrentMembership;
            if(!(room.Connected?room.IsHost:system.IsAuthority)||cards.Current is not ScopeRef scope||script.Self is not StatusManager unit)return;
            string? player=null;
            if(ReferenceEquals(unit,FightPlayer.Instance?.Status))player=scopes.LocalPlayer.Id;
            else if(unit.fatherObject is OtherPlayer)
            {
                var owners=TempDataManager.Instance?.RoleStatusMap?.Where(p=>p.Value!=null&&p.Value.Contains(unit.InstanceId)).Select(p=>p.Key).Distinct().ToArray();
                if(owners?.Length==1)player=owners[0];
            }
            if(player==null)return;
            foreach(var p in partyRules.Values.Where(r=>r.ResetOnBuffRemoved==script.Id))
                publicBoard.Remove((scope,p.Rule.Spec.Career+"/"+p.Version,player));
        }
        private bool AliveMember(string player)
        {
            var units=FightManager.Instance?.statuses;var ids=TempDataManager.Instance?.RoleStatusMap;if(units==null)return false;
            var matches=units.Values.Where(u=>u!=null&&(u.fatherObject is FightPlayer||u.fatherObject is OtherPlayer)&&
                (u.InstanceId==player||player==scopes.LocalPlayer.Id&&ReferenceEquals(u,FightPlayer.Instance?.Status)||
                ids!=null&&ids.TryGetValue(player,out var members)&&members.Contains(u.InstanceId))).Distinct().ToArray();
            return matches.Length==1&&matches[0].CurHp>0&&matches[0].state!=IStatusManager.State.Dead;
        }
        private void ReleasePartyCards(ScopeRef scope)
        {
            foreach(var k in publicBoard.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())publicBoard.Remove(k);
            foreach(var k in paidSteps.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())paidSteps.Remove(k);
            foreach(var k in teamOrders.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())teamOrders.Remove(k);
            foreach(var k in localOrders.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())localOrders.Remove(k);
            foreach(var k in terminalOrders.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())terminalOrders.Remove(k);
        }
        private void ClosePartyCards()
        {cards.RecordPayment-=PartyPayment;teamChannel?.Dispose();partyRules.Clear();publicBoard.Clear();paidSteps.Clear();localOrders.Clear();teamOrders.Clear();terminalOrders.Clear();}
    }
}
