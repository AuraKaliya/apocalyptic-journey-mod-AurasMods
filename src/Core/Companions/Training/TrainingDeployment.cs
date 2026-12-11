using System;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class TrainingOffer
    {
        public string Personal="",Species="",Profile="",Element="",Passive="",IntentSource="",TrainingSource="",ElementSource="";
        public int Speed;public long Revision;
        public string[] Equipped=Array.Empty<string>();
        public TrainingOrigin Origin=new();
        internal TrainingOffer PublicSelection()
        {
            var result=(TrainingOffer)MemberwiseClone();result.Origin=new TrainingOrigin();return result;
        }
    }
    private sealed class TrainingOrigin
    {
        public string Capture="";
        public string[] Learned=Array.Empty<string>(),Passives=Array.Empty<string>();
        public SavedSchoolNode[] OriginalPlan=Array.Empty<SavedSchoolNode>();
        public int OriginalSpeed;
        internal static TrainingOrigin From(TrainingState s)=>new(){Capture=s.Capture,Learned=s.ImportedIntents.ToArray(),
            Passives=s.ImportedPassives.ToArray(),OriginalSpeed=s.ImportedSpeed,
            OriginalPlan=s.Capture.StartsWith("import/",StringComparison.Ordinal)?s.Plan.Select(n=>new SavedSchoolNode{Level=n.Level,Stage=n.Stage,Passive=n.Passive,Ability=n.Id}).ToArray():Array.Empty<SavedSchoolNode>()};
        internal string Term()=>Hash(Capture,Invariant(OriginalSpeed),string.Join("/",Learned),string.Join("/",Passives),
            string.Join("/",OriginalPlan.OrderBy(n=>n.Stage).Select(n=>Hash(Invariant(n.Stage),Invariant(n.Level),n.Passive?"p":"a",n.Ability))));
    }
    private sealed class SavedSchoolNode {public int Stage,Level;public string Ability="";public bool Passive;}
    private bool HasBirthDeclaration(string collection,string enemy,string variant)=>trainingTables.Values.Any(t=>t.Original.Definition.Collection==collection&&
        (t.Rows.ContainsKey((enemy,variant))||t.Rows.ContainsKey((enemy,"*"))));
    private JObject? BirthInventory(string collection,string enemy,string variant)
    {
        if(!HasBirthDeclaration(collection,enemy,variant))return null;
        var result=ReadBirth(collection,enemy,variant,false);
        if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);
        var b=result.Value;
        return new JObject{["species"]=b.SpeciesId,["definition"]=b.NativeEnemyId,["variant"]=b.Variant,
            ["actions"]=new JArray(b.InitialIntents),["passive"]=b.InitialPassive,["element"]=b.Element,
            ["intentSource"]=b.IntentSource.ToString(),["trainingSource"]=b.TrainingSource.ToString(),["elementSource"]=b.ElementSource.ToString()};
    }
    private static TrainingOffer OfferTraining(CompanionLoadout s)
    {
        var view=s.Abilities!;
        return new TrainingOffer{Personal=s.TrainingUid,Species=view.Species,Profile=view.Profile,Element=view.Element,Passive=view.Passive,Equipped=view.EquippedIntents.ToArray(),
            Origin=Newtonsoft.Json.JsonConvert.DeserializeObject<TrainingOrigin>(s.TrainingOrigin)??throw new InvalidOperationException("没有原个体的培养依据。"),
            Speed=view.Speed,Revision=view.Revision.Value,IntentSource=s.TrainingSources[0],TrainingSource=s.TrainingSources[1],ElementSource=s.TrainingSources[2]};
    }
    private static TrainingOffer OfferTraining(TrainingState s)=>new(){Personal=s.Uid,Species=s.Row.Species,Profile=s.Row.Profile,Element=s.Element,Passive=s.Passive,
        Equipped=s.Equipped.ToArray(),Origin=TrainingOrigin.From(s),Speed=s.Speed,Revision=s.Revision,IntentSource=s.IntentSource,TrainingSource=s.TrainingSource,ElementSource=s.ElementSource};
    private static string SchoolTerm(TrainingOffer s)=>Hash("school-v1",s.Personal,s.Species,s.Profile,s.Element,s.Passive,
        string.Join("/",s.Equipped),Invariant(s.Speed),Invariant(s.Revision),s.IntentSource,s.TrainingSource,s.ElementSource,s.Origin.Term());
    private Result<Unit> AdmitTraining(DeployRequest offer,WireUnit unit)
    {
        var s=offer.School;string variant=offer.GrowthForm?.Variant??offer.Species;
        if(s==null)return HasBirthDeclaration(offer.Collection,offer.Species,variant)?Fail<Unit>(CoreErrorCode.SourceUnavailable,"本人未提供本次出战的已选能力。"):Ok();
        if(!Named(s.Personal)||s.Revision!=offer.Revision||s.Speed is <80 or >120||s.Equipped==null||s.Equipped.Length is <1 or >3||
            s.Equipped.Any(id=>!IntentName(id))||s.Equipped.Distinct(StringComparer.Ordinal).Count()!=s.Equipped.Length)
            return Fail<Unit>(CoreErrorCode.InvalidInput,"出战所报的速度、修订或装备技能无效。");
        var original=s.Origin;
        if(original==null||!Named(original.Capture)||Hash(unit.Owner,offer.Collection,original.Capture)!=offer.Individual||
            original.Learned==null||original.Passives==null||original.Learned.Length>256||original.Passives.Length>256||
            original.Learned.Concat(original.Passives).Any(id=>!IntentName(id))||original.OriginalPlan==null||original.OriginalPlan.Length>5||
            original.OriginalPlan.Any(n=>n==null||n.Stage is <1 or >5||n.Level is <1 or >10000||!IntentName(n.Ability))||
            original.OriginalPlan.Select(n=>n.Stage).Distinct().Count()!=original.OriginalPlan.Length)
            return Denied("原捕获、本人或收藏个体不符。");
        bool imported=original.Capture.StartsWith("import/",StringComparison.Ordinal);
        if(imported?original.Capture!="import/"+Hash(s.Personal):s.Personal!=offer.Individual||original.OriginalSpeed!=0||original.Learned.Length!=0||original.Passives.Length!=0||original.OriginalPlan.Length!=0)
            return Denied("旧 UID 或原学习证据不属于本人的这一个体。");
        TrainingTable table;TrainingRow row;CompanionIntentProfile action;
        try{(table,row,action)=ResolveSchoolSources(offer.Collection,offer.Species,variant,s.IntentSource,s.TrainingSource,s.ElementSource);}
        catch(Exception e){return Fail<Unit>(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
        if(s.Species!=row.Species||s.Profile!=row.Profile||s.IntentSource!=action.Source.ToString()||
            s.TrainingSource!=table.Original.Definition.Training.ToString()||s.ElementSource!=table.Original.Definition.Elements.ToString()||
            !table.Passives.ContainsKey(s.Passive)||!table.Elements.Contains(s.Element)||s.Equipped.Any(i=>FindDeclaredAction(action,i) is not {Reserved:false,Wait:false}))
            return Fail<Unit>(CoreErrorCode.Conflict,"出战资料无法复核原种族、元素、被动或每个实际技能。");
        int level=Math.Max(1,offer.GrowthLevel);
        var eligibility=new TrainingState{Table=table,Row=row,Intent=action,Uid=s.Personal,Level=level};
        GrowAbilities(eligibility.Learned,action.PveAttack.Concat(action.PveDefense).Concat(row.Defaults));
        GrowAbilities(eligibility.Passives,new[]{row.Passive});GenerateTrainingPlan(eligibility);
        foreach(var unlocked in eligibility.Plan.Where(n=>n.Level<=level))GrowAbilities(unlocked.Passive?eligibility.Passives:eligibility.Learned,new[]{unlocked.Id});
        if(imported)
        {
            GrowAbilities(eligibility.Learned,original.Learned);GrowAbilities(eligibility.Passives,original.Passives);
            foreach(var node in original.OriginalPlan.Where(n=>n.Level<=level))GrowAbilities(node.Passive?eligibility.Passives:eligibility.Learned,new[]{node.Ability});
        }
        int speed=imported&&original.OriginalSpeed is >=80 and <=120?original.OriginalSpeed:TrainingRoll(s.Personal+":"+row.Profile+":speed",80,120);
        if(s.Speed!=speed||!eligibility.Passives.Contains(s.Passive)||s.Equipped.Any(id=>!eligibility.Learned.Contains(id)))
            return Denied("当前原个体的速度、等级或固有/成长习得依据无法支持提交的装配。");
        unit.School=s.PublicSelection();unit.TrainedActions=s.Equipped.ToArray();unit.Initiative=checked(unit.Initiative+s.Speed-100);return Ok();
        Result<Unit> Denied(string reason)
        {
            Diag.For(log, "companion.training-origin-rejected")?.Write(
                ("owner", unit.Owner), ("individual", offer.Individual), ("capture", original?.Capture),
                ("reason", reason));
            return Fail<Unit>(CoreErrorCode.NotAuthorized,reason);
        }
    }
}
