using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Companions.Collection;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        // One private snapshot per save. Map reads and native battle entry also use this
        // boundary if the authoritative identity arrived after the adventure opened.
        private readonly HashSet<(ScopeRef Scope,string Player,string Collection,string Save)> pinnedTeams=new();
        private Result<Unit> PinRoster(ScopeRef adventure,string collection,string save)
        {
            int capacity=collections?.CarryCapacity(collection)??0;
            if(capacity==0)return Ok();
            var key=(adventure,scopes.LocalPlayer.Id,collection,save);
            if(pinnedTeams.Contains(key))return Ok();
            var ready=PrepareInitialRoster(collection);if(!ready.IsSuccess)return ready;
            var own=collections!.RosterFile(scopes.LocalPlayer);if(!own.IsSuccess)return Result<Unit>.Failure(own.Error);
            var exists=own.Value.ReadDevelopment(collection,d=>Result<bool>.Success(d.Body["carry"]?["adventures"]?[save] is JArray));
            if(!exists.IsSuccess)return Result<Unit>.Failure(exists.Error);
            if(!exists.Value)
            {
                var saved=own.Value.ChangeDevelopment(collection,"Core","Companions.Carry","carry-start/"+save,"carry-start",new JArray(save,capacity),d=>{
                    CaptureCollectionFile.Roster(d.Body,capacity,save);
                    return Result<(string,long,long)>.Success((save,d.Revision,checked(d.Revision+1)));
                });
                if(!saved.IsSuccess)return Result<Unit>.Failure(saved.Error);
            }
            pinnedTeams.Add(key);
            return Ok();
        }
        private long nextRosterCheck;
        internal void PinAdventureTeams(bool opening=false)
        {
            long now=DateTime.UtcNow.Ticks;
            if((!opening&&now<nextRosterCheck)||!scopes.ProfileReady)return;
            nextRosterCheck=now+TimeSpan.TicksPerSecond;
            foreach(var scope in scopes.OfKind(ScopeKind.Adventure))
            {
                var save=AdventureKey(scope);if(!save.IsSuccess)continue;
                foreach(var collection in developmentRules.Values.Select(x=>x.Registration.Rule)
                    .Where(x=>x.Kind==CompanionRuleKind.Deployment).Select(x=>x.Collection).Distinct())
                {
                    var result=PinRoster(scope,collection,save.Value);
                    if(!result.IsSuccess){GrowthIssue(new InvalidOperationException(result.Error.Message));nextRosterCheck=now+10*TimeSpan.TicksPerSecond;}
                }
            }
        }
        internal ICompanionCarryApi BindCarry(SessionAccess actor)=>new DevelopmentApi(this,actor);
        private sealed partial class DevelopmentApi:ICompanionCarryApi
        {
            public Result<CompanionCarryRoster> GetRoster(string collection,ScopeRef? adventure)
            {
                var key=RosterKey(adventure);if(!key.IsSuccess)return Result<CompanionCarryRoster>.Failure(key.Error);
                int cap=world.collections?.CarryCapacity(collection)??0;
                if(cap==0)return Fail<CompanionCarryRoster>(CoreErrorCode.SourceUnavailable,"该收藏未注册携带队。");
                return Read(collection,d=>Result<CompanionCarryRoster>.Success(new CompanionCarryRoster(collection,d.Revision,CaptureCollectionFile.Roster(d.Body,cap,key.Value).Values<string>())));
            }
            private Result<string?> RosterKey(ScopeRef? adventure)
            {
                if(adventure==null)return Result<string?>.Success(null);
                var read=actor.CheckRead(adventure.Value);if(!read.IsSuccess)return Result<string?>.Failure(read.Error);
                var save=world.AdventureKey(adventure.Value);return save.IsSuccess?Result<string?>.Success(save.Value):Result<string?>.Failure(save.Error);
            }
            public Result<CompanionDevelopmentReceipt> SetRoster(string collection,ScopeRef? adventure,Revision expected,IReadOnlyList<string?> slots,string intent)
            {
                var key=RosterKey(adventure);if(!key.IsSuccess)return Result<CompanionDevelopmentReceipt>.Failure(key.Error);
                int cap=world.collections?.CarryCapacity(collection)??0;
                if(cap==0||slots==null||slots.Count!=cap)return Fail<CompanionDevelopmentReceipt>(CoreErrorCode.InvalidInput,"携带队的容量不同。");
                var cells=slots.ToArray();var distinct=cells.Where(s=>s!=null).ToArray();
                if(distinct.Any(s=>!Named(s))||distinct.Distinct(StringComparer.Ordinal).Count()!=distinct.Length)return Fail<CompanionDevelopmentReceipt>(CoreErrorCode.InvalidInput,"同一个个体只能占用一个携带位。");
                string? liveDefault=null;
                if(adventure==null&&world.scopes.OfKind(ScopeKind.Adventure).Cast<ScopeRef?>().SingleOrDefault() is ScopeRef active)
                {
                    var current=world.AdventureKey(active);if(!current.IsSuccess)return Result<CompanionDevelopmentReceipt>.Failure(current.Error);liveDefault=current.Value;
                }
                var request=new JArray(cells.Select(s=>(JToken)new JValue(s)));
                return Edit(collection,intent,"carry-roster",new JArray(new JValue(key.Value),expected.Value,request),d=>
                {
                    if(d.Revision!=expected.Value)return Fail<(string,long,long)>(CoreErrorCode.StaleRevision,"收藏或队伍已变化。");
                    foreach(string? id in distinct){var settled=d.Settled(id!);if(!settled.IsSuccess)return Result<(string,long,long)>.Failure(settled.Error);}
                    if(liveDefault!=null)CaptureCollectionFile.Roster(d.Body,cap,liveDefault);
                    var run=CaptureCollectionFile.Roster(d.Body,cap,key.Value);
                    for(int i=0;i<cap;i++)run[i]=new JValue(cells[i]);
                    if(key.Value!=null&&(string?)d.Party[key.Value] is string selected&&!cells.Contains(selected,StringComparer.Ordinal))d.Party[key.Value]=JValue.CreateNull();
                    return Change(key.Value??"default",d.Revision,checked(d.Revision+1));
                });
            }
        }
    }
}
