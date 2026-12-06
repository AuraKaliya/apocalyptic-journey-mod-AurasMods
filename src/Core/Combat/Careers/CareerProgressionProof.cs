using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Core.Combat.Cards;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class RankStepProof
        {
            public string Room="",Player="",Play="",Track="",Signature="",Definition="";
            public long Members;public int Step,Birth;
        }
        private sealed class RankProofDelivery
        {
            internal RankStepProof Proof=null!;internal NetworkTicket? Ticket;internal double Retry;
        }
        private readonly Dictionary<(ScopeRef Scope,string Player,string Play,int Step),RankStepProof> rankProofs=new Dictionary<(ScopeRef,string,string,int),RankStepProof>();
        private readonly Dictionary<(ScopeRef Scope,string Player,string Play),PublicCardPlay> rankPayments=new Dictionary<(ScopeRef,string,string),PublicCardPlay>();
        private readonly Dictionary<(ScopeRef Scope,string Play,int Step),RankProofDelivery> rankPendingProofs=new Dictionary<(ScopeRef,string,int),RankProofDelivery>();
        // Both peers match the original actor, native body and role to the same immutable provider terms.
        private readonly Dictionary<(ScopeRef Scope,string Signature),RankDeclaration> pastRankRules=new Dictionary<(ScopeRef,string),RankDeclaration>();
        private static string RankAdmission(string play,string card,RankView state,RankDeclaration rule)=>
            RankHash("rank-paid",play,card,state.Room,state.Members,state.Seat,state.Player,state.Birth,state.Career,state.Branch,rule.Provider,rule.Key,rule.Signature);
        private string[] FreezeNativeRankRules(ScopeRef battle,OwnerRef player,string play,string definition)
        {
            var sources=new List<(RankDeclaration Rule,string Token)>();
            if(!player.Equals(scopes.LocalPlayer)||FightPlayer.Instance?.Status is not StatusManager body||!IsLocalBuffOwner(body))return Array.Empty<string>();
            ObserveFieldBody(body);
            if(!fieldBodies.TryGetValue((battle,player.Id),out var original)||!ReferenceEquals(original.Status,body))return Array.Empty<string>();
            foreach(var rule in rankTracks.Values.OrderBy(r=>r.Key,StringComparer.Ordinal))
            {
                if(!rule.Holders.Any(s=>s.IsActive))continue;
                RankView? state;
                if(IsFieldAuthority)state=GetRankMember(battle,rule,player.Id);
                else rankViews.TryGetValue((battle,rule.Key),out state);
                if(state==null||state.Signature!=rule.Signature||state.Birth!=original.Birth||!RankSeat(battle,state.Seat,state.Room,state.Members))continue;
                sources.Add((rule,RankAdmission(play,definition,state,rule)));
            }
            rankPlays[(battle,player.Id,play)]=sources.Select(s=>s.Rule).ToArray();
            return sources.Select(s=>s.Token).OrderBy(s=>s,StringComparer.Ordinal).ToArray();
        }
        private RankDeclaration[] ResolvePaidRankRules(ScopeRef battle,PublicCardPlay play)
        {
            var local=rankTracks.Values.Concat(pastRankRules.Where(p=>p.Key.Scope.Equals(battle)).Select(p=>p.Value));
            return local.GroupBy(r=>(r.Key,r.Signature)).Select(g=>g.First()).Where(r=>r.Holders.Any(h=>h.IsActive)&&
                GetRankMember(battle,r,play.Player.Id) is RankMember actor&&play.ProgressionSources.Contains(RankAdmission(play.PlayId,play.Definition,actor,r))).ToArray();
        }
        private void ConfigureRankProof()
        {
            cards.CaptureProgressionSources=(scope,player,play,card)=>FreezeNativeRankRules(scope,player,play,card)
                .Concat(FreezePaidGear(scope,player,play,card)).Distinct().OrderBy(s=>s,StringComparer.Ordinal).ToArray();
            Result<Unit> Check(NetworkActionContext<RankStepProof> c)
            {
                var p=c.Payload;var room=network.CurrentMembership;
                if(p==null||!room.Connected||!room.IsHost||p.Room!=room.RoomId||p.Members!=room.Generation||p.Player!=c.Player.Id||!scopes.IsLive(c.Scope)||
                    !Guid.TryParseExact(p.Play,"N",out _)||p.Step<1||p.Step>4096||p.Birth<1||c.IntentId!=ProofIntent(p))return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Invalid original rank card step.");
                var known=rankPlays.TryGetValue((c.Scope,p.Player,p.Play),out var original)?original:
                    rankTracks.Values.Concat(pastRankRules.Where(k=>k.Key.Scope.Equals(c.Scope)).Select(k=>k.Value)).ToArray();
                if(!known.Any(r=>r.Key==p.Track&&r.Signature==p.Signature&&r.Spec.SourceCard==p.Definition&&r.Holders.Any(h=>h.IsActive)))
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The original rank card declaration is unavailable.");
                if(rankProofs.TryGetValue((c.Scope,p.Player,p.Play,p.Step),out var prior)&&!SameProof(prior,p))
                    return Result<Unit>.Failure(CoreErrorCode.Conflict,"The same physical rank step has different original data.");
                return Result<Unit>.Success(Unit.Value);
            }
            var result=commands.RegisterNetworkAction<RankStepProof>(new NetworkActionSpec("ObserveRankSource",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
                "Career.OriginalRankCard.v1","Career.BindRankProof.v1","Career.RankProof.v1"),Check,(stage,c)=>{
                    var p=c.Payload;
                    var write=transactions.StageMemory(system,stage,"rank/source/"+ProofIntent(p),()=>Check(c),()=>{
                        rankProofs.TryAdd((c.Scope,p.Player,p.Play,p.Step),p);
                    },()=>TryOriginalRankStep(c.Scope,p));
                    return write.IsSuccess?NetworkCommandWire.TextReceipt(ProofIntent(p)):Result<string>.Failure(write.Error);
                });
            if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);
        }
        private static bool SameProof(RankStepProof a,RankStepProof b)=>a.Room==b.Room&&a.Members==b.Members&&a.Player==b.Player&&a.Track==b.Track&&
            a.Play==b.Play&&a.Step==b.Step&&a.Signature==b.Signature&&a.Definition==b.Definition&&a.Birth==b.Birth;
        private static string ProofIntent(RankStepProof p)=>"rank-step/"+p.Play+"/"+p.Step.ToString(CultureInfo.InvariantCulture);
        internal void ObserveRankSource(ScriptExecutor? executor)
        {
            if(executor?.Self is not StatusManager native||FightManager.Instance is not FightManager fight||fight.IsFake||!Living(fight,native)||
                !ReferenceEquals(native,FightPlayer.Instance?.Status)||!IsLocalBuffOwner(native)||
                CombatCardService.CurrentEffectStep is not string step||CombatCardService.CurrentPlayId is not string play||!step.StartsWith(play+"/",StringComparison.Ordinal)||
                !int.TryParse(step.Substring(play.Length+1),NumberStyles.None,CultureInfo.InvariantCulture,out int index)||index<1||index>4096||
                cards.Current is not ScopeRef scope||!scopes.IsLive(scope))return;
            string player=scopes.LocalPlayer.Id;
            if(!rankPlays.TryGetValue((scope,player,play),out var rules))return;
            var rule=rules.FirstOrDefault(r=>r.Spec.SourceCard==executor.Id&&r.Holders.Any(h=>h.IsActive));if(rule==null)return;
            ObserveFieldBody(native);if(!fieldBodies.TryGetValue((scope,player),out var body)||!ReferenceEquals(body.Status,native))return;
            var room=network.CurrentMembership;
            var p=new RankStepProof{Play=play,Player=player,Step=index,Room=room.RoomId,Members=room.Generation,Birth=body.Birth,Track=rule.Key,Signature=rule.Signature,Definition=executor.Id};
            if(IsFieldAuthority){rankProofs.TryAdd((scope,player,play,index),p);TryOriginalRankStep(scope,p);}
            else rankPendingProofs.TryAdd((scope,play,index),new RankProofDelivery{Proof=p});
        }
        private void TryOriginalRankStep(ScopeRef scope,RankStepProof p)
        {
            var room=network.CurrentMembership;
            if(!IsFieldAuthority||p.Room!=room.RoomId||p.Members!=room.Generation||!rankPayments.TryGetValue((scope,p.Player,p.Play),out var payment)||
                payment.Definition!=p.Definition||!payment.SuccessfulEffectSteps.Contains(p.Step)||!rankPlays.TryGetValue((scope,p.Player,p.Play),out var original))return;
            var track=original.FirstOrDefault(r=>r.Key==p.Track&&r.Signature==p.Signature&&r.Holders.Any(h=>h.IsActive));if(track==null)return;
            var member=GetRankMember(scope,track,p.Player);
            if(member!=null&&member.Birth==p.Birth)
            {
                foreach(int index in payment.SuccessfulEffectSteps)
                {
                    if(!rankProofs.TryGetValue((scope,p.Player,p.Play,index),out var evidence)||evidence.Birth!=p.Birth||evidence.Track!=p.Track||evidence.Signature!=p.Signature)break;
                    RaiseRank(member,p.Play,index);
                    if(!member.Account.Advances.ContainsKey(RankHash(member.Track,member.Player,p.Play,index)))break;
                }
            }
            else RankWarn(scope,p.Play+"/"+p.Step+" original rank actor unavailable");
        }
        private void PumpRankProofs(ScopeRef scope)
        {
            var room=network.CurrentMembership;
            foreach(var k in rankPendingProofs.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())
            {
                var job=rankPendingProofs[k];var p=job.Proof;
                if(!room.Connected||room.RoomId!=p.Room||room.Generation!=p.Members){rankPendingProofs.Remove(k);continue;}
                if(job.Retry>UnityEngine.Time.realtimeSinceStartup)continue;job.Retry=UnityEngine.Time.realtimeSinceStartup+.4;
                if(job.Ticket!=null)
                {
                    var result=commands.GetNetworkResult(job.Ticket);
                    if(result.IsSuccess&&result.Value.Status!=OperationStatus.Accepted)
                    {if(result.Value.Status!=OperationStatus.Committed)RankWarn(scope,ProofIntent(p)+" "+result.Value.Status);rankPendingProofs.Remove(k);continue;}
                }
                var sent=commands.SubmitNetworkAction(new NetworkActionRequest<RankStepProof>(system.Provider.Value+"/ObserveRankSource",1,scope,ProofIntent(p),p));
                if(sent.IsSuccess)job.Ticket=sent.Value;
            }
        }
    }
}
