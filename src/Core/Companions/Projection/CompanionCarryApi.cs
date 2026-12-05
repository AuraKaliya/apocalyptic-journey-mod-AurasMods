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
