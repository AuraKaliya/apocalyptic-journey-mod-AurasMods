using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class RankAccount
        {
            public int Schema=1;
            public string Track="",Player="",Career="",Branch="";
            public int Level;
            public Dictionary<string,RankAdvance> Advances=new Dictionary<string,RankAdvance>(StringComparer.Ordinal);
        }
        private sealed class RankAdvance
        {
            public string Operation="",Definition="",Signature="";
            public int Step,Before,After;
            public int[] CapsBefore=Array.Empty<int>(),CapsAfter=Array.Empty<int>();
        }
        private class RankView
        {
            public string Track="",Signature="",Player="",Career="",Branch="",Room="",Seat="";
            public int Level,Maximum,Birth;public long Members;
            public CareerRankSnapshot Public()=>new CareerRankSnapshot(Track,Branch,Career,new OwnerRef(OwnerKind.Player,Player),Level,Maximum);
        }
        private sealed class RankMember:RankView
        {
            public static implicit operator OriginalBody(RankMember m)=>new OriginalBody
            {Scope=m.Scope,Player=m.Player,Seat=m.Seat,Room=m.Room,Track=m.Track,Birth=m.Birth,Members=m.Members,Save=m.Save,Role=m.Role,Body=m.Body};
            internal ScopeRef Scope;internal SaveInfo Save=null!;internal RoleTable Role=null!;internal StatusManager Body=null!;
            internal RankAccount Account=null!;internal RankDeclaration TrackRule=null!;internal CareerRankBranch Rule=null!;
            internal int OpeningMax;internal bool Projected;
        }
        private readonly Dictionary<(ScopeRef Scope,string Track,string Player),RankMember> rankRoster=new Dictionary<(ScopeRef,string,string),RankMember>();
        private readonly Dictionary<(ScopeRef Scope,string Track),RankView> rankViews=new Dictionary<(ScopeRef,string),RankView>();
        private readonly Dictionary<(ScopeRef Scope,string Player),int> rankOpeningHealth=new Dictionary<(ScopeRef,string),int>();
        private readonly HashSet<ScopeRef> originalRankBattles=new HashSet<ScopeRef>();
        private void RankScopeChanged(ScopeChange change)
        {
            if(change.Kind!=ScopeChangeKind.Opened||change.Scope.Kind!=ScopeKind.Battle||change.Source!="Fight_Start.Init"||
                !IsFieldAuthority||FightManager.Instance is not FightManager fight||fight.IsFake||fight.statuses==null)return;
            originalRankBattles.Add(change.Scope);
            foreach(var pair in fight.statuses)
            {
                var u=pair.Value;
                if(u!=null&&(u.fatherObject is FightPlayer||u.fatherObject is OtherPlayer)&&pair.Key==u.InstanceId&&u.MaxHp>0)
                    rankOpeningHealth.TryAdd((change.Scope,pair.Key),u.MaxHp);
            }
        }
        private readonly HashSet<(ScopeRef Scope,string Message)> rankWarnings=new HashSet<(ScopeRef,string)>();
        private static string RankHash(params object[] parts)=>AtomicFileStore.Key(JsonConvert.SerializeObject(parts));
        private static string OriginalRankRole(string member)=>"Aura.CareerRank.Role/"+AtomicFileStore.Key(member);
        private static string RankStorage(string track,string member)=>"Aura.CareerRank/1/"+RankHash(track,member);
        private void RankWarn(ScopeRef scope,string reason)
        {if(rankWarnings.Add((scope,reason)))Diag.For(log, "career.rank-unavailable")?.Write(("battle", scope.InstanceId), ("reason", reason));}
        private bool RankSeat(ScopeRef scope,string seat,string room,long members)
        {
            var m=network.CurrentMembership;
            return scopes.IsLive(scope)&&cards.Current.Equals(scope)&&m.RoomId==room&&m.Generation==members&&
                fieldSlots.TryGetValue(scope,out var slot)&&slot.Nonce==seat;
        }
        private void BindRankOriginalRoles(SaveInfo save,Dictionary<string,RoleTable> roles)
        {
            if(rankTracks.Count==0||save.GameVars==null||!ReferenceEquals(save.roleTable,roles))return;
            var added=new List<string>();
            foreach(var row in roles)
            {
                string key=OriginalRankRole(row.Key);
                if(row.Value?.Id!=row.Key||save.GameVars.ContainsKey(key)||row.Value.Career?.data==null||
                    !row.Value.Career.data.TryGetValue("Id",out var career)||!ValidId(career))continue;
                save.GameVars.Add(key,career);added.Add(key);
            }
            if(added.Count==0)return;
            try{NativeAdventureSave.Write(save);}
            catch(Exception e){foreach(string k in added)save.GameVars.Remove(k);Diag.For(log, "career.rank-original-unavailable")?.Write(("reason", e.GetBaseException()));}
        }
        private static RankAccount ReadRankAccount(SaveInfo save,string member,RankDeclaration track,string originalCareer)
        {
            string k=RankStorage(track.Key,member);
            if(save.GameVars.TryGetValue(k,out string serialized))
            {
                var account=JsonConvert.DeserializeObject<RankAccount>(serialized);
                if(account==null||account.Schema!=1||account.Track!=track.Key||account.Player!=member||!ValidId(account.Career)||
                    !ValidId(account.Branch)||account.Level<0||account.Level>track.Spec.Maximum||account.Advances==null||
                    account.Advances.Any(p=>p.Value==null||!Guid.TryParseExact(p.Value.Operation,"N",out _)||p.Value.Step<1||p.Value.Before<0||
                        p.Value.After<p.Value.Before||p.Value.After-p.Value.Before>1||p.Value.CapsBefore?.Length!=3||p.Value.CapsAfter?.Length!=3||
                        p.Key!=RankHash(track.Key,member,p.Value.Operation,p.Value.Step)))
                    throw new FormatException("Unsupported or incomplete rank data for "+member+"/"+track.Key);
                return account;
            }
            var branch=track.Spec.Branches.FirstOrDefault(b=>b.Career==originalCareer)??track.Spec.Branches.Single(b=>b.Career=="");
            int level=0;
            if(track.Spec.LegacyPrefix.Length>0)
            {
                var sanitized=OwnerSuffix(member.Trim());
                if(save.roleTable.Keys.Count(x=>OwnerSuffix(x.Trim())==sanitized)==1)
                {
                    string prefix=track.Spec.LegacyPrefix;
                    var keys=new[]{prefix+"_Pool_"+OwnerSuffix(branch.Id)+"_"+sanitized,prefix+"_Role_"+OwnerSuffix(originalCareer)+"_"+sanitized};
                    foreach(string old in keys)if(save.GameVars.TryGetValue(old,out var val))
                    {
                        if(!int.TryParse(val,NumberStyles.Integer,CultureInfo.InvariantCulture,out level)||level<0||level>track.Spec.Maximum)
                            throw new FormatException("Invalid legacy rank at "+old);
                        break;
                    }
                }
            }
            return new RankAccount{Track=track.Key,Player=member,Career=originalCareer,Branch=branch.Id,Level=level};
        }
        private RankMember? GetRankMember(ScopeRef scope,RankDeclaration track,string member,bool allowDeadSource=false)
        {
            if(!IsFieldAuthority||!scopes.IsLive(scope)||!cards.Current.Equals(scope)||FightManager.Instance is not FightManager fight||fight.IsFake||
                fight.statuses==null||!fight.statuses.TryGetValue(member,out var body)||body==null||!allowDeadSource&&!Living(fight,body)||FieldOwner(body)!=member||
                !(body.fatherObject is FightPlayer||body.fatherObject is OtherPlayer))return null;
            var room=network.CurrentMembership;var slot=FieldSlot(scope);var save=GameSaveManager.GetNowSave();
            if(save?.GameVars==null||save.roleTable==null||!save.roleTable.TryGetValue(member,out var role)||role?.Id!=member||role.Career?.data==null)return null;
            var key=(scope,track.Key,member);
            if(rankRoster.TryGetValue(key,out var cached)&&ReferenceEquals(cached.Body,body)&&ReferenceEquals(cached.Save,save)&&ReferenceEquals(cached.Role,role)&&
                ReferenceEquals(cached.TrackRule,track)&&cached.Seat==slot.Nonce)return cached;
            try
            {
                if(!save.GameVars.TryGetValue(OriginalRankRole(member),out var original)&&!role.Career.data.TryGetValue("Id",out original)||!ValidId(original))return null;
                var account=ReadRankAccount(save,member,track,original);
                var rule=track.Spec.Branches.FirstOrDefault(b=>b.Id==account.Branch);
                if(rule==null)throw new InvalidOperationException("The saved branch is no longer available: "+account.Branch);
                ObserveFieldBody(body);if(!fieldBodies.TryGetValue((scope,member),out var identity)||!ReferenceEquals(identity.Status,body))return null;
                if(!rankOpeningHealth.TryGetValue((scope,member),out int initial))initial=0;
                var participant=new RankMember{Scope=scope,Track=track.Key,Signature=track.Signature,Player=member,Career=account.Career,Branch=rule.Id,
                    Level=account.Level,Maximum=track.Spec.Maximum,Room=room.RoomId,Members=room.Generation,Seat=slot.Nonce,Birth=identity.Birth,OpeningMax=initial,
                    TrackRule=track,Rule=rule,Role=role,Body=body,Save=save,Account=account};
                rankRoster[key]=participant;return participant;
            }
            catch(Exception e){RankWarn(scope,e.GetBaseException().Message);return null;}
        }
        private static int[] RankCaps(RoleTable r)=>new[]{r.MainVarUpperBound,r.SecondaryVarUpperBound,r.OtherVarUpperBound};
        private static void SetRankCaps(RoleTable r,int[] c)
        {r.MainVarUpperBound=c[0];r.SecondaryVarUpperBound=c[1];r.OtherVarUpperBound=c[2];}
        private bool advancingRank;
        private void RaiseRank(RankMember member,string play,int step)
        {
            if(member.Projected||advancingRank||!RankSeat(member.Scope,member.Seat,member.Room,member.Members)||!ReferenceEquals(member.Save,GameSaveManager.GetNowSave()))return;
            string op=RankHash(member.Track,member.Player,play,step);
            var track=member.TrackRule;
            RankAccount original;
            try{original=ReadRankAccount(member.Save,member.Player,track,member.Career);}
            catch(Exception e){RankWarn(member.Scope,"invalid original progression "+e.GetBaseException().Message);return;}
            if(original.Career!=member.Career||original.Branch!=member.Branch){RankWarn(member.Scope,"original progression branch changed");return;}
            member.Account=original;member.Level=original.Level;
            if(original.Advances.TryGetValue(op,out var prior))
            {
                if(prior.Operation!=play||prior.Step!=step||prior.Definition!=track.Spec.SourceCard)RankWarn(member.Scope,"conflicting rank receipt "+op);
                return;
            }
            var before=RankCaps(member.Role);
            bool overflow=original.Level==track.Spec.Maximum;
            var after=before.Select(cap=>overflow?(int)Math.Min(int.MaxValue,(long)Math.Max(0,cap)+track.Spec.OverflowOriginCapIncrease):cap).ToArray();
            var proof=new RankAdvance{Operation=play,Step=step,Definition=track.Spec.SourceCard,Signature=track.Signature,Before=original.Level,
                After=overflow?original.Level:original.Level+1,CapsBefore=before,CapsAfter=after};
            string key=RankStorage(track.Key,member.Player);bool had=member.Save.GameVars.TryGetValue(key,out var previous);
            advancingRank=true;
            try
            {
                original.Advances.Add(op,proof);original.Level=proof.After;
                if(overflow)SetRankCaps(member.Role,after);
                member.Save.GameVars[key]=JsonConvert.SerializeObject(original);NativeAdventureSave.Write(member.Save);
            }
            catch(Exception e)
            {
                original.Advances.Remove(op);original.Level=proof.Before;
                if(overflow)SetRankCaps(member.Role,before);
                if(had)member.Save.GameVars[key]=previous;else member.Save.GameVars.Remove(key);
                RankWarn(member.Scope,"原命阶写入失败 "+op+" "+e.GetBaseException().Message);return;
            }
            finally{advancingRank=false;}
            member.Level=proof.After;
            Diag.For(log, "career.rank-committed")?.Write(
                ("player", member.Player), ("action", play), ("step", step),
                ("branch", member.Branch), ("before", proof.Before), ("after", proof.After),
                ("caps", string.Join(",",after)));
            if(overflow)OrderRankCaps(member,op,before,after);
            else EmitRank(member,member,RankMoment.TierReached,"tier/"+member.Level,exactLevel:member.Level);
            network.ProjectionsChanged();
        }
    }
}
