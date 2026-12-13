using System;
using System.Collections.Generic;
using System.Linq;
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
        private sealed class RankDeclaration
        {
            internal string Provider="",Key="",Signature="";
            internal long Revision;
            internal CareerRankTrack Spec=null!;
            internal readonly HashSet<SessionAccess> Holders=new HashSet<SessionAccess>();
        }
        private readonly Dictionary<string,RankDeclaration> rankTracks=new Dictionary<string,RankDeclaration>(StringComparer.Ordinal);
        private long rankRevision;

        internal ICareerProgressionApi BindProgressions(SessionAccess owner)=>new RankReader(this,owner);
        private sealed class RankReader:ICareerProgressionApi
        {
            private readonly CareerRuleService world;
            private readonly SessionAccess owner;
            internal RankReader(CareerRuleService world,SessionAccess owner){this.world=world;this.owner=owner;}
            public Result<Revision> RegisterTrack(CareerRankTrack t)=>world.DeclareRank(owner,t,null);
            public Result<Revision> UpdateTrack(CareerRankTrack t,Revision revision)=>world.DeclareRank(owner,t,revision);
            public Result<Unit> WithdrawTrack(string id,Revision expected)
            {
                var can=owner.CheckControl();if(!can.IsSuccess)return can;
                string key=owner.Provider.Value+"/"+id;
                if(!world.rankTracks.TryGetValue(key,out var track))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Missing progression track.");
                if(track.Revision!=expected.Value)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The progression track was updated.");
                world.DropRank(track);return Result<Unit>.Success(Unit.Value);
            }
            public Result<CareerRankSnapshot> GetOwnTrack(ScopeRef battle,string provider,string id)
            {
                var can=owner.CheckRead(battle);if(!can.IsSuccess)return Result<CareerRankSnapshot>.Failure(can.Error);
                if(battle.Kind!=ScopeKind.Battle||!world.cards.Current.Equals(battle))
                    return Result<CareerRankSnapshot>.Failure(CoreErrorCode.ScopeClosed,"The supplied battle is not active.");
                string key=provider+"/"+id;
                if(world.rankTracks.TryGetValue(key,out var track)&&world.IsFieldAuthority&&
                    world.GetRankMember(battle,track,owner.LocalPlayer.Id) is RankMember source)return Result<CareerRankSnapshot>.Success(source.Public());
                if(world.rankViews.TryGetValue((battle,key),out var view)&&world.RankSeat(battle,view.Seat,view.Room,view.Members)&&view.Player==owner.LocalPlayer.Id)
                    return Result<CareerRankSnapshot>.Success(view.Public());
                return Result<CareerRankSnapshot>.Failure(CoreErrorCode.SourceUnavailable,"No current host observation for this player's rank.");
            }
            public Result<CareerRankReceipt> GetOwnAdvance(ScopeRef adventure,string provider,string id,string play,int step)
                =>world.ReadOwnAdvance(owner,adventure,provider,id,play,step);
        }
        private static readonly HashSet<string> RankLabels=new HashSet<string>(new[]{"Name","Name_en","Name_zh-Hant","Name_ja","Description","Description_en","Description_zh-Hant","Description_ja"},StringComparer.Ordinal);
        private static bool ValidRank(string provider,CareerRankTrack t)
        {
            if(t==null||!ValidId(t.Id)||!ValidId(t.Version)||!ValidId(t.SourceCard)||!ValidId(t.DisplayBuff)||
                !t.SourceCard.StartsWith(provider+"_",StringComparison.Ordinal)||!t.DisplayBuff.StartsWith(provider+"_",StringComparison.Ordinal)||
                t.Maximum<1||t.Maximum>100||t.OverflowOriginCapIncrease<0||t.OverflowOriginCapIncrease>10000||
                t.LegacyPrefix==null||t.LegacyPrefix.Length>0&&(!ValidId(t.LegacyPrefix)||!t.LegacyPrefix.StartsWith(provider,StringComparison.Ordinal))||
                t.Branches.Count<1||t.Branches.Count>64||t.Branches.Any(b=>b==null||!ValidId(b.Id)||b.Career==null||b.Career.Length>0&&!ValidId(b.Career)||
                    b.Effects.Count>128||b.Display.Any(p=>!RankLabels.Contains(p.Key)||p.Value==null||p.Value.Length>8000)))return false;
            if(t.Branches.Count(b=>b.Career.Length==0)!=1||t.Branches.Select(b=>b.Id).Distinct().Count()!=t.Branches.Count||
                t.Branches.Select(b=>b.Career).Distinct().Count()!=t.Branches.Count)return false;
            return t.Branches.SelectMany(b=>b.Effects).All(e=>e!=null&&(e.Threshold>0||e.Threshold==0&&e.Moment==RankMoment.Named)&&e.Threshold<=t.Maximum&&e.FlatBonus>=0&&e.Minimum>=0&&e.Amount>0&&e.Amount<=100000&&
                Enum.IsDefined(typeof(RankMoment),e.Moment)&&Enum.IsDefined(typeof(RankRecipient),e.Recipient)&&Enum.IsDefined(typeof(RankAmountBasis),e.Basis)&&
                Enum.IsDefined(typeof(RankBenefit),e.Benefit)&&(e.Benefit==RankBenefit.Buff?ValidId(e.Buff):e.Buff=="")&&
                (e.Moment==RankMoment.Named?ValidId(e.Signal):e.Signal=="")&&(e.RequiredField==""||ValidId(e.RequiredField)));
        }
        private Result<Revision> DeclareRank(SessionAccess owner,CareerRankTrack spec,Revision? expected)
        {
            var can=owner.CheckControl();if(!can.IsSuccess)return Result<Revision>.Failure(can.Error);
            if(!ValidRank(owner.Provider.Value,spec))return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"Invalid rank source, branch, benefit or legacy namespace.");
            string key=owner.Provider.Value+"/"+spec.Id;
            if(rankTracks.Values.Any(r=>r.Key!=key&&(r.Spec.SourceCard==spec.SourceCard||r.Spec.DisplayBuff==spec.DisplayBuff)))
                return Result<Revision>.Failure(CoreErrorCode.Conflict,"Another progression already owns the source card or display marker.");
            string signature=AtomicFileStore.Key(JsonConvert.SerializeObject(new{spec.Id,spec.Version,spec.SourceCard,spec.DisplayBuff,spec.Maximum,
                spec.OverflowOriginCapIncrease,spec.LegacyPrefix,branches=spec.Branches.OrderBy(b=>b.Id,StringComparer.Ordinal).Select(b=>new{
                    b.Id,b.Career,b.Effects,display=b.Display.OrderBy(p=>p.Key,StringComparer.Ordinal)})}));
            rankTracks.TryGetValue(key,out var old);
            if(expected.HasValue&&(old==null||old.Revision!=expected.Value.Value))return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"The progression declaration changed.");
            if(old!=null&&old.Signature!=signature&&!expected.HasValue)return Result<Revision>.Failure(CoreErrorCode.Conflict,"Registering a different progression requires explicit update.");
            if(old==null||old.Signature!=signature)
            {
                if(old!=null)DropRank(old);
                rankTracks[key]=old=new RankDeclaration{Provider=owner.Provider.Value,Key=key,Signature=signature,Revision=++rankRevision,Spec=spec};
            }
            var rule=old;
            if(rule.Holders.Add(owner))owner.OnClose(()=>{rule.Holders.Remove(owner);if(rule.Holders.Count==0&&rankTracks.TryGetValue(key,out var live)&&ReferenceEquals(live,rule))DropRank(rule);});
            return Result<Revision>.Success(new Revision(rule.Revision));
        }
        private void DropRank(RankDeclaration r)
        {
            foreach(var battle in scopes.OfKind(ScopeKind.Battle))pastRankRules[(battle,r.Signature)]=r;
            rankTracks.Remove(r.Key);
            foreach(var k in rankMarkers.Keys.Where(k=>k.Key==r.Key).ToArray())ClearRankMarker(k);
            foreach(var k in rankPublic.Keys.Where(k=>k.Key==r.Key).ToArray())rankPublic.Remove(k);
            foreach(var key in seatRanks.Keys.Where(k=>k.Track==r.Key).ToArray())seatRanks.Remove(key);
            foreach(var key in rankRoster.Keys.Where(k=>k.Track==r.Key).ToArray())rankRoster.Remove(key);
            foreach(var key in rankViews.Keys.Where(k=>k.Track==r.Key).ToArray())rankViews.Remove(key);
            network.ProjectionsChanged();
        }
    }
}
