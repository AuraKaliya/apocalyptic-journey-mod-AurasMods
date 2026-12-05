using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class TrainingRow
    {
        internal string Species="",Profile="",Enemy="",Variant="",Element="",Passive="";
        internal string[] Defaults=Array.Empty<string>();
    }
    private sealed class PassiveRule
    {
        internal string Id="",Handler="",Type="",Pool="",Name="",Description="";
        internal int Percent,Threshold,Value,Secondary,Max;
    }
    private sealed class TrainingTable
    {
        internal CompanionTrainingRegistration Original=null!;
        internal ElementRules? Reactions;
        internal readonly HashSet<SessionAccess> Holders=new();
        internal readonly HashSet<string> Elements=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,PassiveRule> Passives=new(StringComparer.Ordinal);
        internal readonly Dictionary<(string Enemy,string Variant),TrainingRow> Rows=new();
    }
    private readonly Dictionary<string,TrainingTable> trainingTables=new(StringComparer.Ordinal);
    private readonly Dictionary<(string Collection,string Kind,string Variant),string> selectedTrainingTables=new();
    private long trainingVersion;
    internal ICompanionTrainingApi BindTraining(SessionAccess session)=>new DevelopmentApi(this,session);

    private sealed partial class DevelopmentApi:ICompanionTrainingApi
    {
        public Result<CompanionTrainingRegistration> RegisterTraining(CompanionTrainingCatalog catalog)=>world.SetTrainingTable(actor,catalog,null);
        public Result<CompanionTrainingRegistration> UpdateTraining(CompanionTrainingRegistration original,CompanionTrainingCatalog catalog)=>
            original==null?Fail<CompanionTrainingRegistration>(CoreErrorCode.InvalidInput,"更新须使用原培养目录。"):world.SetTrainingTable(actor,catalog,original);
        public Result<Unit> WithdrawTraining(CompanionTrainingRegistration original)
        {
            var permitted=actor.CheckControl();if(!permitted.IsSuccess)return permitted;
            if(original==null||!world.trainingTables.TryGetValue(original.Id,out var table)||!ReferenceEquals(original,table.Original)||!table.Holders.Contains(actor))
                return Fail<Unit>(CoreErrorCode.StaleRevision,"培养目录的原声明或修订不符。");
            world.DropTraining(original.Id,actor);return Ok();
        }
        public Result<CompanionBirthProfile> GetBirthProfile(string collection,string species,string variant)
        {
            var allowed=actor.CheckRead(actor.Runtime);if(!allowed.IsSuccess)return Result<CompanionBirthProfile>.Failure(allowed.Error);
            return world.ReadBirth(collection,species,variant);
        }
        public Result<IReadOnlyList<string>> ListCollections()
        {
            var allowed=actor.CheckRead(actor.Runtime);if(!allowed.IsSuccess)return Result<IReadOnlyList<string>>.Failure(allowed.Error);
            return Result<IReadOnlyList<string>>.Success(Array.AsReadOnly(world.trainingTables.Values.Select(t=>t.Original.Definition.Collection)
                .Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal).ToArray()));
        }
    }
    private void DropTraining(string key,SessionAccess holder)
    {if(trainingTables.TryGetValue(key,out var table)&&table.Holders.Remove(holder)&&table.Holders.Count==0)trainingTables.Remove(key);}
    private Result<CompanionTrainingRegistration> SetTrainingTable(SessionAccess actor,CompanionTrainingCatalog spec,CompanionTrainingRegistration? original)
    {
        var allowed=actor.CheckControl();if(!allowed.IsSuccess)return Result<CompanionTrainingRegistration>.Failure(allowed.Error);
        if(spec==null||!IntentName(spec.LocalId)||spec.LocalId.Contains("/")||!Named(spec.Collection)||
            !spec.Training.Id.Provider.Equals(actor.Provider)||!spec.Elements.Id.Provider.Equals(actor.Provider)||
            !Digest(spec.Training.Sha256)||!Digest(spec.Elements.Sha256)||spec.Reactions.HasValue&&
            (!spec.Reactions.Value.Id.Provider.Equals(actor.Provider)||!Digest(spec.Reactions.Value.Sha256)))return Fail<CompanionTrainingRegistration>(CoreErrorCode.InvalidInput,"需要本提供者的已核实发布原件。");
        string key=actor.Provider.Value+"/"+spec.LocalId;trainingTables.TryGetValue(key,out var old);
        if(original!=null&&(old==null||!ReferenceEquals(original,old.Original)||!old.Holders.Contains(actor)))
            return Fail<CompanionTrainingRegistration>(CoreErrorCode.StaleRevision,"培养原声明或模块持有关系已变更。");
        if(old!=null)
        {
            var before=old.Original.Definition;
            if(before.Collection==spec.Collection&&before.Training.Equals(spec.Training)&&before.Elements.Equals(spec.Elements)&&Nullable.Equals(before.Reactions,spec.Reactions))
            {if(old.Holders.Add(actor))actor.OnClose(()=>DropTraining(key,actor));return Result<CompanionTrainingRegistration>.Success(old.Original);}
            if(original==null||before.Collection!=spec.Collection)return Fail<CompanionTrainingRegistration>(CoreErrorCode.Conflict,"同一培养目录已经以其他内容注册。");
        }
        try
        {
            var registration=new CompanionTrainingRegistration(key,checked(trainingVersion+1),spec);
            var table=ReadTrainingTable(actor,registration);if(old!=null)table.Holders.UnionWith(old.Holders);
            if(table.Holders.Add(actor))actor.OnClose(()=>DropTraining(key,actor));trainingTables[key]=table;trainingVersion++;
            if(table.Reactions!=null)retainedElements.TryAdd(table.Reactions.Source,table.Reactions);
            return Result<CompanionTrainingRegistration>.Success(registration);
        }
        catch(Exception e){return Fail<CompanionTrainingRegistration>(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
    }
    private TrainingTable ReadTrainingTable(SessionAccess session,CompanionTrainingRegistration registration)
    {
        var api=EquipmentResources?.Invoke(session)??throw new InvalidDataException("培养原件来源未开启。");
        JObject Open(PublishedResourceRef id,int schema)
        {
            var file=Require(api.ResolveResource(id,session.Runtime));var bytes=Require(api.ReadPublished(id,session.Runtime));
            if(file.Descriptor.Kind!=ResourceKind.Text||bytes.Length>4*1024*1024)throw new InvalidDataException("培养文件类型或大小不符合声明。");
            var data=JObject.Parse(AtomicFileStore.ReadUtf8(bytes));if((int?)data["schemaVersion"]!=schema)throw new InvalidDataException("培养或元素结构版本不支持。");return data;
        }
        var spec=registration.Definition;var training=Open(spec.Training,2);var elements=Open(spec.Elements,1);
        var table=new TrainingTable{Original=registration};
        if(spec.Reactions is PublishedResourceRef program)table.Reactions=ReadElementRules(program,Open(program,1));
        foreach(var node in IntentArray(training,"passives",2048))
        {
            var row=new PassiveRule{Id=IntentKey(node,"id"),Handler=(string?)node["handlerId"]??IntentKey(node,"effectKind"),Type=(string?)node["intentType"]??"",
                Pool=IntentKey(node,"pool"),Name=(string?)node["displayName"]??"",Description=(string?)node["description"]??"",
                Percent=IntentNumber(node,"numericBonusPercent",0,0,75),Threshold=IntentNumber(node,"threshold",0,0,10000),
                Value=IntentNumber(node,"value",0,0,10000),Secondary=IntentNumber(node,"secondaryValue",0,0,10000),Max=IntentNumber(node,"maximumStacks",0,0,10000)};
            if(!TrainingHandler(row.Handler)||!table.Passives.TryAdd(row.Id,row))throw new InvalidDataException("不支持或重复的培养被动 "+row.Id+"/"+row.Handler);
        }
        var validElements=new HashSet<string>(IntentIds(elements,"elements"),StringComparer.Ordinal);
        if(validElements.Count==0||validElements.Any(v=>!ElementPrograms.Contains(v)))throw new InvalidDataException("培养的元素处理来源欠缺。");
        table.Elements.UnionWith(validElements);
        var assignments=new Dictionary<(string Kind,string Variant),(string Species,string Element)>();
        foreach(var node in IntentArray(elements,"profiles",4096))
        {
            var value=IntentKey(node,"element");var variant=IntentKey(node,"variantId",true);
            if(!validElements.Contains(value)||!assignments.TryAdd((IntentKey(node,"nativeEnemyId"),variant),(IntentKey(node,"speciesId"),value)))
                throw new InvalidDataException("元素身份或种族引用无效。");
        }
        foreach(var node in IntentArray(training,"speciesProfiles",4096))
        {
            var row=new TrainingRow{Species=IntentKey(node,"speciesId"),Profile=IntentKey(node,"profileId"),Enemy=IntentKey(node,"nativeEnemyId"),Variant=IntentKey(node,"variantId",true),
                Passive=IntentKey(node,"initialPassiveId"),Defaults=IntentIds(node,"defaultIntentIds")};
            if(row.Defaults.Length is <1 or >3||!table.Passives.ContainsKey(row.Passive)||!assignments.TryGetValue((row.Enemy,row.Variant),out var typing)||
                typing.Species!=row.Species||!table.Rows.TryAdd((row.Enemy,row.Variant),row))throw new InvalidDataException("出生意图、被动、元素或种族原件冲突 "+row.Enemy);
            row.Element=typing.Element;
        }
        return table;
    }
    private static bool TrainingHandler(string kind)=>kind is "opening-calibration" or "exploit-opening" or "emergency-barrier" or "stable-structure" or "efficient-casting" or
        "recovery-loop" or "alternating-tactics" or "guardian-contract" or "mana-tide" or "desperate-echo" or "swift-calculation" or "combo-resonance" or
        "species.rhythm" or "species.interference-feedback" or "species.guard-cycle" or "species.low-health-drive" or "species.alternating-drive" or "species.waiting-drive" or
        "species.shielded-drive" or "species.debuff-hunter" or "species.owner-guard" or "species.first-hit-ward" or "species.mana-balance" or "species.momentum";
    private static readonly HashSet<string> ElementPrograms=new(StringComparer.Ordinal){"pyro","hydro","geo","dendro","electro","cryo","anemo"};
    private Result<(TrainingTable Table,TrainingRow Row)> FindTraining(string collection,string species,string variant)
    {
        if(!Named(collection)||!IntentName(species)||!IntentName(variant,true))return Fail<(TrainingTable,TrainingRow)>(CoreErrorCode.InvalidInput,"缺少收藏、原物种或变体。");
        foreach(string at in new[]{variant,"*"}.Distinct(StringComparer.Ordinal))
        {
            var rows=trainingTables.Values.Where(t=>t.Original.Definition.Collection==collection).SelectMany(t=>t.Rows.Values
                .Where(r=>r.Variant==at&&(r.Enemy==species||r.Species==species)).Select(r=>(Table:t,Row:r))).ToArray();
            if(rows.Length==0)continue;var seat=(collection,species,at);
            if(rows.Length==1){selectedTrainingTables[seat]=rows[0].Table.Original.Id;return Result<(TrainingTable,TrainingRow)>.Success(rows[0]);}
            if(selectedTrainingTables.TryGetValue(seat,out var old)&&rows.FirstOrDefault(r=>r.Table.Original.Id==old) is var keep&&keep.Table!=null)
                return Result<(TrainingTable,TrainingRow)>.Success(keep);
            return Fail<(TrainingTable,TrainingRow)>(CoreErrorCode.Conflict,"多个来源同时声明了该物种的出生资料 "+species);
        }
        return Fail<(TrainingTable,TrainingRow)>(CoreErrorCode.SourceUnavailable,"缺少该物种与变体的专属出生原件 "+species+"/"+variant);
    }
    partial void VerifyBirthElement(TrainingTable table,TrainingRow row,ref bool ready);
    private Result<CompanionBirthProfile> ReadBirth(string collection,string species,string variant,bool requireBattleProgram=true)
    {
        var candidate=FindTraining(collection,species,variant);if(!candidate.IsSuccess)return Result<CompanionBirthProfile>.Failure(candidate.Error);
        var (table,row)=candidate.Value;var intent=FindIntentProfile(collection,row.Enemy,variant,false);if(!intent.IsSuccess)return Result<CompanionBirthProfile>.Failure(intent.Error);
        if(intent.Value.Id!=row.Profile||intent.Value.EnemyId!=SpeciesKey(row.Enemy))
            return Fail<CompanionBirthProfile>(CoreErrorCode.SourceUnavailable,"物种的出生表与实际意图来源不同 "+row.Species);
        try
        {
            foreach(string id in row.Defaults)
            {
                var action=FindDeclaredAction(intent.Value,id);
                if(action==null||action.Wait||action.Reserved)throw new InvalidDataException("原出生意图尚未登记 "+id);
                CarrySource(DataType.EnemyCard,action.Card);CarrySource(DataType.EnemyCard,action.Adapter);
                var original=GameConfigManager.Instance.DataConfigCache[action.Adapter];
                foreach(string key in IntentScripts)
                {
                    var op=key.Substring(0,key.Length-"Script".Length);
                    if(!original.data.TryGetValue(key,out string code)||code.Trim()!="CS.Aura.Core.Companions.CompanionIntentBridge."+op+"(self);"||
                        !original.scriptExecutor.ScriptDict.TryGetValue(key,out var script)||script==null)throw new InvalidDataException("出生动作执行器尚未就绪 "+action.Adapter+"/"+key);
                }
                foreach(var effect in action.Effects.Where(e=>e.Kind=="buff.apply"))CarrySource(DataType.Buff,effect.Buff);
            }
            bool elementReady=false;VerifyBirthElement(table,row,ref elementReady);
            if(requireBattleProgram&&!elementReady)return Fail<CompanionBirthProfile>(CoreErrorCode.SourceUnavailable,"原元素的战斗反应实现尚未就绪 "+row.Element);
            return Result<CompanionBirthProfile>.Success(new CompanionBirthProfile(row.Species,row.Enemy,variant,row.Defaults,row.Passive,row.Element,intent.Value.Source,table.Original.Definition));
        }
        catch(Exception e){return Fail<CompanionBirthProfile>(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
    }
}
