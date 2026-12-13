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
        public string Capture="";
        internal TrainingOffer PublicSelection()
        {
            var result=(TrainingOffer)MemberwiseClone();result.Capture="";return result;
        }
    }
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
        return new TrainingOffer{Personal=s.Individual,Species=view.Species,Profile=view.Profile,Element=view.Element,Passive=view.Passive,Equipped=view.EquippedIntents.ToArray(),
            Capture=s.TrainingCapture,
            Speed=view.Speed,Revision=view.Revision.Value,IntentSource=s.TrainingSources[0],TrainingSource=s.TrainingSources[1],ElementSource=s.TrainingSources[2]};
    }
    private static TrainingOffer OfferTraining(TrainingState s)=>new(){Personal=s.Individual,Species=s.Row.Species,Profile=s.Row.Profile,Element=s.Element,Passive=s.Passive,
        Equipped=s.Equipped.ToArray(),Capture=s.Capture,Speed=s.Speed,Revision=s.Revision,IntentSource=s.IntentSource,TrainingSource=s.TrainingSource,ElementSource=s.ElementSource};
    private static string SchoolTerm(TrainingOffer s)=>Hash("school-v1",s.Personal,s.Species,s.Profile,s.Element,s.Passive,
        string.Join("/",s.Equipped),Invariant(s.Speed),Invariant(s.Revision),s.IntentSource,s.TrainingSource,s.ElementSource,s.Capture);
    private Result<Unit> AdmitTraining(DeployRequest offer,WireUnit unit)
    {
        var s=offer.School;string variant=offer.GrowthForm?.Variant??offer.Species;
        if(s==null)return HasBirthDeclaration(offer.Collection,offer.Species,variant)?Fail<Unit>(CoreErrorCode.SourceUnavailable,"本人未提供本次出战的已选能力。"):Ok();
        if(!Named(s.Personal)||s.Revision!=offer.Revision||s.Speed is <80 or >120||s.Equipped==null||s.Equipped.Length is <1 or >3||
            s.Equipped.Any(id=>!IntentName(id))||s.Equipped.Distinct(StringComparer.Ordinal).Count()!=s.Equipped.Length)
            return Fail<Unit>(CoreErrorCode.InvalidInput,"出战所报的速度、修订或装备技能无效。");
        if(!Named(s.Capture)||s.Personal!=offer.Individual||Hash(unit.Owner,offer.Collection,s.Capture)!=offer.Individual)
            return Denied("原捕获、本人或收藏个体不符。");
        TrainingTable table;TrainingRow row;CompanionIntentProfile action;
        try{(table,row,action)=ResolveSchoolSources(offer.Collection,offer.Species,variant,s.IntentSource,s.TrainingSource,s.ElementSource);}
        catch(Exception e){return Fail<Unit>(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
        if(s.Species!=row.Species||s.Profile!=row.Profile||s.IntentSource!=action.Source.ToString()||
            s.TrainingSource!=table.Original.Definition.Training.ToString()||s.ElementSource!=table.Original.Definition.Elements.ToString()||
            !table.Passives.ContainsKey(s.Passive)||!table.Elements.Contains(s.Element)||s.Equipped.Any(i=>FindDeclaredAction(action,i) is not {Reserved:false,Wait:false}))
            return Fail<Unit>(CoreErrorCode.Conflict,"出战资料无法复核原种族、元素、被动或每个实际技能。");
        int level=Math.Max(1,offer.GrowthLevel);
        var eligibility=new TrainingState{Table=table,Row=row,Intent=action,Individual=s.Personal,Level=level};
        GrowAbilities(eligibility.Learned,action.PveAttack.Concat(action.PveDefense).Concat(row.Defaults));
        GrowAbilities(eligibility.Passives,new[]{row.Passive});GenerateTrainingPlan(eligibility);
        foreach(var unlocked in eligibility.Plan.Where(n=>n.Level<=level))GrowAbilities(unlocked.Passive?eligibility.Passives:eligibility.Learned,new[]{unlocked.Id});
        int speed=TrainingRoll(s.Personal+":"+row.Profile+":speed",80,120);
        if(s.Speed!=speed||!eligibility.Passives.Contains(s.Passive)||s.Equipped.Any(id=>!eligibility.Learned.Contains(id)))
            return Denied("当前原个体的速度、等级或固有/成长习得依据无法支持提交的装配。");
        unit.School=s.PublicSelection();unit.TrainedActions=s.Equipped.ToArray();unit.Initiative=checked(unit.Initiative+s.Speed-100);return Ok();
        Result<Unit> Denied(string reason)
        {
            Diag.For(log, "companion.training-origin-rejected")?.Write(
                ("owner", unit.Owner), ("individual", offer.Individual), ("capture", s.Capture),
                ("reason", reason));
            return Fail<Unit>(CoreErrorCode.NotAuthorized,reason);
        }
    }
}
