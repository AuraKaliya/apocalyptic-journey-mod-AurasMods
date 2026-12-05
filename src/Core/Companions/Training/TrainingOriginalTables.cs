using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private readonly Dictionary<(string Collection,string Registration,string Training,string Elements,string Reactions),TrainingTable> knownSchoolTables=new();
    private readonly Dictionary<(string Catalog,string Source),ActionTable> knownIntentTables=new();
    private static PublishedResourceRef OriginalReference(string term,ResourceId expected)
    {
        int version=term.IndexOf('@'),digest=term.LastIndexOf('#');
        if(version<=0||digest<=version+1||!ResourceId.TryParse(term.Substring(0,version),out var id)||!id.Equals(expected)||
            !Version.TryParse(term.Substring(version+1,digest-version-1),out var v)||!Digest(term.Substring(digest+1)))
            throw new InvalidDataException("原始发布身份、版本或摘要无法核实。");
        return new PublishedResourceRef(id,v,term.Substring(digest+1));
    }
    private TrainingTable OriginalSchoolTable(string collection,string training,string elements)
    {
        var holders=trainingTables.Values.Where(t=>t.Original.Definition.Collection==collection&&t.Holders.Any(h=>h.IsActive)&&
            training.StartsWith(t.Original.Definition.Training.Id+"@",StringComparison.Ordinal)&&elements.StartsWith(t.Original.Definition.Elements.Id+"@",StringComparison.Ordinal)).ToArray();
        if(holders.Length!=1)throw new InvalidDataException("原培养目录所有者不可用或不唯一。");
        var active=holders[0];var original=active.Original;var spec=original.Definition;
        if(training==spec.Training.ToString()&&elements==spec.Elements.ToString())return active;
        var key=(collection,original.Id,training,elements,spec.Reactions?.ToString()??"");if(knownSchoolTables.TryGetValue(key,out var cached))return cached;
        var tr=OriginalReference(training,spec.Training.Id);var el=OriginalReference(elements,spec.Elements.Id);
        var older=new CompanionTrainingCatalog(spec.LocalId,collection,tr,el);
        if(spec.Reactions is PublishedResourceRef program)older=older.WithElementReactions(program);
        var history=ReadTrainingTable(active.Holders.First(s=>s.IsActive),new CompanionTrainingRegistration(original.Id,original.Revision.Value,older));
        return knownSchoolTables[key]=history;
    }
    private ActionTable OriginalIntentTable(string collection,string source)
    {
        var holders=actionTables.Values.Where(t=>t.Registration.Definition.Collection==collection&&t.Holders.Any(h=>h.IsActive)&&
            source.StartsWith(t.Registration.Definition.Source.Id+"@",StringComparison.Ordinal)).ToArray();
        if(holders.Length!=1)throw new InvalidDataException("原行动目录所有者不可用或不唯一。");
        var active=holders[0];var original=active.Registration;
        if(original.Definition.Source.ToString()==source)return active;
        var key=(original.Id,source);if(knownIntentTables.TryGetValue(key,out var cached))return cached;
        var src=OriginalReference(source,original.Definition.Source.Id);
        return knownIntentTables[key]=ReadActionTable(active.Holders.First(s=>s.IsActive),new CompanionIntentRegistration(original.Id,original.Revision.Value,
            new CompanionIntentCatalog(original.Definition.LocalId,collection,src)));
    }
    private (TrainingTable,TrainingRow,CompanionIntentProfile) ResolveSchoolSources(string collection,string species,string variant,string? source,string? training,string? elements)
    {
        if(string.IsNullOrEmpty(source)&&string.IsNullOrEmpty(training)&&string.IsNullOrEmpty(elements))
        {
            var (active,row)=Require(FindTraining(collection,species,variant));return(active,row,Require(FindIntentProfile(collection,species,variant,false)));
        }
        if(string.IsNullOrEmpty(source)||string.IsNullOrEmpty(training)||string.IsNullOrEmpty(elements))throw new InvalidDataException("已有个体未保存完整的三份发布身份。");
        var table=OriginalSchoolTable(collection,training!,elements!);var actions=OriginalIntentTable(collection,source!);
        if(!table.Rows.TryGetValue((species,variant),out var old)&&!table.Rows.TryGetValue((species,"*"),out old))throw new InvalidDataException("原培养档里缺少该种族/变体。");
        string body=SpeciesKey(species);
        if(!actions.Profiles.TryGetValue((body,variant),out var profile)&&!actions.Profiles.TryGetValue((body,"*"),out profile))
            throw new InvalidDataException("原意图档里缺少该种族/变体。");
        if(old.Profile!=profile.Id||old.Enemy!=species)throw new InvalidDataException("两份原历史表指向不同身体。");
        return(table,old,profile);
    }
    private Result<CompanionIntentProfile> DeploymentIntentProfile(Actor actor)
    {
        var s=actor.Data.School;if(s==null)return FindIntentProfile(actor.Data.Collection,actor.Data.Species,actor.Data.IntentVariant,false);
        try{return Result<CompanionIntentProfile>.Success(ResolveSchoolSources(actor.Data.Collection,actor.Data.Species,actor.Data.IntentVariant,s.IntentSource,s.TrainingSource,s.ElementSource).Item3);}
        catch(Exception e){return Fail<CompanionIntentProfile>(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
    }
}
