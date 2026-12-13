using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class RankRound
        {
            internal readonly string Id=Guid.NewGuid().ToString("N");
            internal readonly HashSet<string> Begun=new HashSet<string>(StringComparer.Ordinal);
            internal bool PartyBegun;
        }
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Fight_PlayerTurn,RankRound> rankRounds=
            new System.Runtime.CompilerServices.ConditionalWeakTable<Fight_PlayerTurn,RankRound>();
        private readonly HashSet<(ScopeRef Scope,string Key)> rankEvents=new HashSet<(ScopeRef,string)>();
        private readonly Dictionary<(ScopeRef Scope,string Player,string Play),RankDeclaration[]> rankPlays=new Dictionary<(ScopeRef,string,string),RankDeclaration[]>();
        private string[] RankParty()
        {
            var m=network.CurrentMembership;
            return m.Connected?m.Members.Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray():new[]{scopes.LocalPlayer.Id};
        }
        private void CaptureRankPlay(ScopeRef scope,PublicCardPlay play)
        {
            if(!IsFieldAuthority||!play.NativeAdventure||!cards.Current.Equals(scope)||!scopes.IsLive(scope)||FightManager.Instance==null||FightManager.Instance.IsFake)return;
            var admission=(scope,play.Player.Id,play.PlayId);
            if(!rankPlays.TryGetValue(admission,out var tracks))rankPlays.Add(admission,tracks=ResolvePaidRankRules(scope,play));
            rankPayments[admission]=play;
            if(play.SuccessfulEffectSteps.Count==0)return;
            foreach(var definition in tracks)
            {
                if(!definition.Holders.Any(h=>h.IsActive))continue;
                var actor=GetRankMember(scope,definition,play.Player.Id);if(actor==null)continue;
                if(definition.Spec.SourceCard==play.Definition)
                    foreach(int s in play.SuccessfulEffectSteps)if(rankProofs.TryGetValue((scope,play.Player.Id,play.PlayId,s),out var proof))TryOriginalRankStep(scope,proof);
                foreach(var source in RankParty().Select(p=>GetRankMember(scope,definition,p,allowDeadSource:true)).Where(p=>p!=null).ToArray())
                    EmitRank(source!,actor,RankMoment.PlayerAction,play.PlayId);
            }
        }
        internal Action? BeginRankRound(string name,bool fromNetwork)
        {
            ObserveGearOwnerRound(name,fromNetwork);
            if(!name.StartsWith("StartRound",StringComparison.Ordinal)||name.StartsWith("StartRoundEnd",StringComparison.Ordinal))return null;
            var fight=FightManager.Instance;
            if(!IsFieldAuthority||fight==null||fight.IsFake||!fight.isServer||fight.fightType!=FightType.Player||fight.statuses==null||
                NativeTurn.GetValue(fight) is not Fight_PlayerTurn turn||!nativeFieldTurns.TryGetValue(turn,out var arm)||
                !ReferenceEquals(arm.Fight,fight)||!cards.Current.Equals(arm.Scope)||!scopes.IsLive(arm.Scope))return null;
            string actor=name.Substring("StartRound".Length);
            if(!fight.statuses.TryGetValue(actor,out var unit)||!Living(fight,unit)||FieldOwner(unit)!=actor||
                (fromNetwork?unit.fatherObject is not OtherPlayer||!arm.RemoteStarts.Contains(actor):
                !ReferenceEquals(FightPlayer.Instance?.Status,unit)||unit.state!=IStatusManager.State.Default))return null;
            var round=rankRounds.GetValue(turn,_=>new RankRound());
            if(!round.Begun.Add(actor))return null;
            if(fromNetwork)WitnessRemoteHolder(arm.Scope,unit);
            var equipment=AdmitGearOwnerRound(arm.Scope,actor,round.Id,unit);
            bool party=!round.PartyBegun;round.PartyBegun=true;
            var ready=new List<(RankMember Source,RankMember Actor,RankMoment Moment)>();
            foreach(var r in rankTracks.Values.ToArray())
            {
                var acting=GetRankMember(arm.Scope,r,actor);if(acting==null)continue;
                ready.Add((acting,acting,RankMoment.HolderTurn));
                if(!party)continue;
                foreach(string p in RankParty())if(GetRankMember(arm.Scope,r,p,allowDeadSource:true) is RankMember member)ready.Add((member,acting,RankMoment.TeamTurn));
            }
            return ()=>{
                equipment?.Invoke();
                foreach(var e in ready)
                    if(Living(fight,e.Actor.Body)&&(e.Moment==RankMoment.TeamTurn||Living(fight,e.Source.Body))&&RankSeat(arm.Scope,e.Actor.Seat,e.Actor.Room,e.Actor.Members))
                        EmitRank(e.Source,e.Actor,e.Moment,round.Id);
            };
        }
        private void RestoreRankTiers(RankMember m)
        {
            for(int i=1;i<=m.Level;i++)EmitRank(m,m,RankMoment.TierReached,"tier/"+i,exactLevel:i);
        }
        private void EmitRank(RankMember source,RankMember actor,RankMoment moment,string original,string signal="",int exactLevel=0)
        {
            var track=source.TrackRule;var scope=source.Scope;
            if(!track.Holders.Any(h=>h.IsActive)||!RankSeat(scope,source.Seat,source.Room,source.Members))return;
            string field=FieldSlot(scope).State.Field;
            var party=RankParty().Select(p=>GetRankMember(scope,track,p)).Where(p=>p!=null).ToDictionary(p=>p!.Player,p=>p!,StringComparer.Ordinal);
            for(int i=0;i<source.Rule.Effects.Count;i++)
            {
                var e=source.Rule.Effects[i];
                if(e.Moment!=moment||source.Level<e.Threshold||exactLevel>0&&e.Threshold!=exactLevel||e.Signal!=signal||
                    e.RequiredField.Length>0&&field!=e.RequiredField)continue;
                IEnumerable<string> members=e.Recipient==RankRecipient.Party?party.Keys:new[]{e.Recipient==RankRecipient.Actor?actor.Player:source.Player};
                foreach(string id in members)
                {
                    if(!party.TryGetValue(id,out var recipient))continue;
                    string key=RankHash(track.Key,source.Branch,source.Player,moment==RankMoment.TierReached?scope.InstanceId:original,original,moment,i,id);
                    if(!rankEvents.Add((scope,key)))continue;
                    try
                    {
                        long amount=e.Amount;
                        if(e.Basis!=RankAmountBasis.Fixed)
                        {
                            int basis=e.Basis==RankAmountBasis.StartingMaxHealthPercent?recipient.OpeningMax:CurrentRankMaximum(recipient);
                            if(basis<=0){RankWarn(scope,key+" 原生生命证据不足");continue;}
                            amount=(long)basis*e.Amount/100;
                        }
                        amount=Math.Min(int.MaxValue,Math.Max(e.Minimum,amount+e.FlatBonus));
                        if(amount>0)OrderRankBenefit(recipient,e,(int)amount,key);
                    }
                    catch(Exception error){RankWarn(scope,key+" "+error.GetBaseException().Message);}
                }
            }
        }
        private sealed partial class AuthorityTurn:ICareerProgressionSource
        {
            public Result<CareerRankSnapshot> ReadRank(string track)
            {
                Check();
                if(Work.Seat!=null)return Result<CareerRankSnapshot>.Failure(CoreErrorCode.SourceUnavailable,"该队友没有独立的冒险成长记录。");
                if(world.rankTracks.TryGetValue(Work.Owner.Provider.Value+"/"+track,out var d)&&d.Holders.Contains(Work.Owner)&&
                    world.GetRankMember(Work.Scope,d,Work.Member) is RankMember member)return Result<CareerRankSnapshot>.Success(member.Public());
                return Result<CareerRankSnapshot>.Failure(CoreErrorCode.SourceUnavailable,"This original player's progression is unavailable.");
            }
            public Result<Unit> PublishRankSignal(string track,string signal,string step)
            {
                Check();
                if(Work.Seat!=null)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"该队友没有独立的冒险成长记录。");
                if(!ValidId(signal)||!ValidId(step)||!world.rankTracks.TryGetValue(Work.Owner.Provider.Value+"/"+track,out var d)||!d.Holders.Contains(Work.Owner))
                    return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"The original provider does not own this track or signal.");
                var m=world.GetRankMember(Work.Scope,d,Work.Member);
                if(m==null)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The original native recipient is unavailable.");
                if(!d.Spec.Branches.Any(b=>b.Effects.Any(e=>e.Moment==RankMoment.Named&&e.Signal==signal)))
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"The progression signal is undeclared.");
                world.EmitRank(m,m,RankMoment.Named,RankHash(Work.Key,step),signal);
                return Result<Unit>.Success(Unit.Value);
            }
        }
    }
}
