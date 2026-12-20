using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Aura.Core.Companions.Collection;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    internal ICompanionIndexApi BindIndex(Hosting.Modules.SessionAccess actor) => new DevelopmentApi(this,actor);

    private sealed partial class DevelopmentApi : ICompanionIndexApi,ICompanionProfileIndexApi
    {
        public Result<IReadOnlyList<CompanionIndexEntry>> ReadIndex(string collection)=>ReadProfiles(collection,"");
        public Result<IReadOnlyList<CompanionIndexEntry>> ReadProfiles(string collection,string deployment)
        {
            var check=actor.CheckRead(actor.Runtime);
            if(!check.IsSuccess)return Result<IReadOnlyList<CompanionIndexEntry>>.Failure(check.Error);
            if(string.IsNullOrWhiteSpace(collection))
                return Fail<IReadOnlyList<CompanionIndexEntry>>(CoreErrorCode.InvalidInput,"需要指定收藏。");
            var ready=world.PrepareInitialRoster(collection);
            if(!ready.IsSuccess)return Result<IReadOnlyList<CompanionIndexEntry>>.Failure(ready.Error);
            return Read<IReadOnlyList<CompanionIndexEntry>>(collection, doc =>
            {
                int capacity=world.collections?.CarryCapacity(collection) ?? 0;
                var slots=capacity>0 ? CompanionRosters.Roster(doc.Body,capacity,null).Values<string>().ToArray()
                    : Array.Empty<string?>();
                var rows=new List<CompanionIndexEntry>();
                var rule=string.IsNullOrEmpty(deployment)?null:world.Rule(collection,deployment,CompanionRuleKind.Deployment) is {IsSuccess:true} found?found.Value:null;
                foreach (var entry in doc.Individuals.Properties())
                {
                    var item=(JObject)entry.Value;
                    if ((bool?)item["settled"]==false) continue;
                    string species=(string)item["species"]!;
                    string name=(string?)item["originalForm"]?["name"] ?? species;
                    int? level=null,rank=null,aptitude=null;string element="";
                    try
                    {
                        var state=world.IndividualTraining(collection,item,entry.Name);
                        name=world.Field(state.Row.Enemy,"Name",name);
                        level=state.Level;element=state.Element;
                        if(rule?.Rule.Growth!=null)
                        {
                            var growth=ReadGrowth(item,entry.Name,rule);
                            if(growth.IsSuccess)aptitude=growth.Value.Aptitude;
                            if(rule.Rule.Growth.Ascension is {} policy)rank=RankOf(policy,OriginalAscension(item,policy).Value);
                        }
                    }
                    catch (Exception e) when (e is InvalidDataException or InvalidOperationException or
                        FormatException or OverflowException or InvalidCastException or KeyNotFoundException)
                    { /* Preserve the archived name when a training definition is unavailable. */ }
                    var position=Array.IndexOf(slots,entry.Name);
                    rows.Add(new CompanionIndexEntry(entry.Name,species,name,level,position<0 ? null : position+1){
                        Animation=(string?)item["originalForm"]?["animation"],
                        Element=element,Rank=rank,Aptitude=aptitude,Locked=OriginalLocked(item),Equipped=(item["equipment"] as JObject)?.Count>0,
                        Variant=(string?)item["birth"]?["variant"]??(string?)item["originalForm"]?["variant"]??species});
                }
                return Result<IReadOnlyList<CompanionIndexEntry>>.Success(rows.AsReadOnly());
            });
        }
    }
}
