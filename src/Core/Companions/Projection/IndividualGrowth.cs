using System;
using System.Globalization;
using System.IO;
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
        internal ICompanionGrowthApi BindGrowth(SessionAccess access)=>new DevelopmentApi(this,access);
        private sealed class FormGrowthEvidence
        {public string Source="",Variant="";public int Rarity,Health,Attack,Armor;}

        private sealed partial class DevelopmentApi:ICompanionGrowthApi
        {
            public Result<CompanionGrowthSnapshot> GetGrowth(string collection,string individual,string deploymentRule,int? previewLevel=null)
            {
                var declaration=world.Rule(collection,deploymentRule,CompanionRuleKind.Deployment);
                if(!declaration.IsSuccess)return Result<CompanionGrowthSnapshot>.Failure(declaration.Error);
                return Read(collection,doc=>
                {
                    var original=doc.Settled(individual);
                    return original.IsSuccess?ReadGrowth(original.Value,individual,declaration.Value,previewLevel):
                        Result<CompanionGrowthSnapshot>.Failure(original.Error);
                });
            }
        }

        private static bool ValidGrowth(CompanionGrowthPlan p)
        {
            static bool Range(double n,double max)=>n>=0&&n<=max;
            static bool Origins(CompanionOrigins v)=>v!=null&&new[]{v.Magic,v.Spirit,v.Luck,v.Perception}.All(n=>n>=0&&n<=1000);
            static bool Formula(OriginConversion x)=>x!=null&&new[]{x.Basis,x.Magic,x.Spirit,x.Luck,x.Perception}.All(n=>Range(n,1000));
            return (p.Ascension==null||ValidAscension(p.Ascension))&&p.MaximumLevel>=2&&p.MaximumLevel<=1000&&p.BaseExperience>=1&&p.BaseExperience<=100000&&p.LinearExperience>=0&&p.LinearExperience<=10000&&
                p.QuadraticDivisor>=1&&p.QuadraticDivisor<=10000&&Range(p.AptitudeMean,100)&&Range(p.AptitudeDeviation,100)&&
                p.DefaultAptitude>=0&&p.DefaultAptitude<=100&&Range(p.MinimumGrowth,10)&&Range(p.MaximumGrowth,10)&&p.MaximumGrowth>=p.MinimumGrowth&&
                Formula(p.Health)&&Formula(p.Attack)&&Formula(p.Armor)&&Formula(p.Energy)&&p.Species.Count>0&&p.Species.Count<=1024&&
                p.Species.All(s=>s!=null&&Named(s.Id)&&Named(s.Definition)&&Named(s.Variant)&&Origins(s.Basis)&&Origins(s.Gain)&&
                    new[]{s.HealthScale,s.AttackScale,s.ArmorScale,s.EnergyScale}.All(x=>x>=0.25&&x<=2.5))&&
                p.Species.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()==p.Species.Count&&
                p.Species.Select(x=>(x.Definition,x.Variant)).Distinct().Count()==p.Species.Count&&
                p.VictoryExperienceByRarity.Count>0&&p.VictoryExperienceByRarity.Count<=32&&p.VictoryExperienceByRarity.All(n=>n>=0&&n<=100000)&&p.ReserveDivisor>=1&&p.ReserveDivisor<=1000&&
                p.CapturedBudgets.Count<=32&&p.CapturedBudgets.All(b=>b!=null&&b.Basis>=4&&b.Basis<=1000&&b.Gain>=4&&b.Gain<=1000);
        }

        private static uint GrowthSeed(string text)
        {
            unchecked {uint n=2166136261;foreach(char c in text){n^=c;n*=16777619;}return n;}
        }
        private static int RollAptitude(CompanionGrowthPlan plan,string seed)
        {
            for(int i=0;i<64;i++)
            {
                string key=seed+":aptitude:"+Invariant(i);
                double U(string side)=>(GrowthSeed(key+side)+1d)/(uint.MaxValue+2d);
                double normal=Math.Sqrt(-2*Math.Log(Math.Max(0.0000001,U(":a"))))*Math.Cos(2*Math.PI*U(":b"));
                int n=(int)Math.Round(plan.AptitudeMean+plan.AptitudeDeviation*normal,MidpointRounding.AwayFromZero);
                if(n>=0&&n<=100)return n;
            }
            return plan.DefaultAptitude;
        }
        private static int Need(CompanionGrowthPlan p,int level)
        {int n=level-1;return level>=p.MaximumLevel?0:checked(p.BaseExperience+p.LinearExperience*n+n*n/p.QuadraticDivisor);}
        private static CompanionGrowthSnapshot Evaluate(CompanionGrowthPlan p,CompanionSpeciesGrowth species,string individual,int level,int xp,int aptitude,int at,CompanionOrigins? extra=null,int rankValue=0,CompanionOrigins? rankAllocation=null)
        {
            var policy=p.Ascension;
            int rank=policy==null?0:RankOf(policy,rankValue);
            if(rankAllocation!=null)extra=AddOrigins(extra,rankAllocation);
            double q=aptitude/100d;
            double multiplier=p.MinimumGrowth+(p.MaximumGrowth-p.MinimumGrowth)*(3*q*q-2*q*q*q);
            double scale=(at-1d)/(p.MaximumLevel-1d)*multiplier;
            static int Round(double n)=>checked((int)Math.Round(n,MidpointRounding.AwayFromZero));
            int Grow(int start,int increment)=>checked(start+Round(increment*scale));
            var a=species.Basis;var b=species.Gain;
            var o=new CompanionOrigins(checked(Grow(a.Magic,b.Magic)+(extra?.Magic??0)),checked(Grow(a.Spirit,b.Spirit)+(extra?.Spirit??0)),
                checked(Grow(a.Luck,b.Luck)+(extra?.Luck??0)),checked(Grow(a.Perception,b.Perception)+(extra?.Perception??0)));
            int Stat(OriginConversion s,double factor)=>Math.Max(1,Round(Math.Max(1,Round(s.Basis+s.Magic*o.Magic+s.Spirit*o.Spirit+s.Luck*o.Luck+s.Perception*o.Perception))*factor));
            int Star(int n)=>rank==0?n:checked((int)Math.Round((decimal)n*(100+rank*policy!.StatPercentPerRank)/100,MidpointRounding.AwayFromZero));
            return new CompanionGrowthSnapshot(individual,species.Id,level,xp,Need(p,level),aptitude,at,o,
                new CompanionAttributes(Star(Stat(p.Health,species.HealthScale)),Star(Stat(p.Attack,species.AttackScale)),Star(Stat(p.Armor,species.ArmorScale))),Stat(p.Energy,species.EnergyScale))
                {RankValue=rankValue,RankAllocation=rankAllocation};
        }
        private static Result<CompanionGrowthSnapshot> ReadGrowth(JObject row,string individual,CompanionRuleRegistration declared,int? preview=null,CompanionOrigins? extra=null)
        {
            var plan=declared.Rule.Growth;
            if(plan==null)return Fail<CompanionGrowthSnapshot>(CoreErrorCode.SourceUnavailable,"该出战规则未登记个体成长。");
            var native=(string)row["species"]!;var form=row["originalForm"] as JObject;string variant=(string?)form?["variant"]??native;
            CapturedForm? original=form==null?null:CompanionCollectionFile.PublicForm(form);
            var species=FindSpecies(plan,native,variant)??(original==null?null:FromCapture(plan,native,variant,original.Source,original.Rarity,original.BaseHp,original.BaseAttack,original.BaseDefense));
            if(species==null)return Fail<CompanionGrowthSnapshot>(CoreErrorCode.SourceUnavailable,"缺少此原敌和具体形态的成长档案 "+native+"/"+variant);
            if(preview.HasValue&&(preview.Value<1||preview.Value>plan.MaximumLevel))return Fail<CompanionGrowthSnapshot>(CoreErrorCode.InvalidInput,"预览等级超出本曲线。");
            if(row["growth"]!=null&&row["growth"] is not JObject)return Fail<CompanionGrowthSnapshot>(CoreErrorCode.NeedsReconciliation,"个体成长档案结构损坏。");
            var stored=(row["growth"] as JObject)?[declared.Id];
            int level=1,xp=0,aptitude=form==null?plan.DefaultAptitude:RollAptitude(plan,(string)row["capture"]!+":"+individual);
            if(stored!=null)
            {
                if(stored is not JObject value||value["level"]?.Type!=JTokenType.Integer||value["experience"]?.Type!=JTokenType.Integer||
                    value["aptitude"]?.Type!=JTokenType.Integer||(string?)value["profile"]!=species.Id)
                    return Fail<CompanionGrowthSnapshot>(CoreErrorCode.NeedsReconciliation,"该个体的原成长档案或原形态不一致。");
                level=(int)value["level"]!;xp=(int)value["experience"]!;aptitude=(int)value["aptitude"]!;
                if(level<1||level>plan.MaximumLevel||aptitude<0||aptitude>100||xp<0||(level==plan.MaximumLevel?xp!=0:xp>=Need(plan,level)))
                    return Fail<CompanionGrowthSnapshot>(CoreErrorCode.NeedsReconciliation,"个体的等级、经验或资质超出原合法范围。");
            }
            var rank=plan.Ascension==null?null:OriginalAscension(row,plan.Ascension);
            var result=Evaluate(plan,species,individual,level,xp,aptitude,preview??level,extra,rank?.Value??0,rank?.Allocation);result.OriginalForm=original;
            return Result<CompanionGrowthSnapshot>.Success(result);
        }
        private static CompanionSpeciesGrowth? FindSpecies(CompanionGrowthPlan p,string definition,string variant)=>
            p.Species.FirstOrDefault(s=>s.Definition==definition&&s.Variant==variant)??p.Species.FirstOrDefault(s=>s.Definition==definition&&s.Variant=="*");
        private static string GrowthTerm(CompanionGrowthSnapshot x)
        {
            string original=Hash("growth",x.Profile,Invariant(x.Level),Invariant(x.Aptitude),Invariant(x.Origins.Magic),
                Invariant(x.Origins.Spirit),Invariant(x.Origins.Luck),Invariant(x.Origins.Perception),Invariant(x.IntentEnergy));
            return x.RankValue==0?original:Hash(original,Invariant(x.RankValue),Invariant(x.Attributes.Health),Invariant(x.Attributes.Attack),Invariant(x.Attributes.Defense));
        }
        private static CompanionSpeciesGrowth? FromCapture(CompanionGrowthPlan p,string definition,string variant,string source,int rarity,int health,int attack,int armor)
        {
            if(p.CapturedBudgets.Count==0||!Named(definition)||!Named(variant)||!Named(source))return null;
            var budget=p.CapturedBudgets[Math.Clamp(rarity,1,p.CapturedBudgets.Count)-1];
            string normalizedSource=source=="BaseGame"?"base-game":source.ToLowerInvariant();
            string Normalize(string id)=>id.StartsWith("enemy_",StringComparison.OrdinalIgnoreCase)?id.Substring(6).ToLowerInvariant():id.ToLowerInvariant();
            string enemy=Normalize(definition),form=Normalize(variant);
            string key=normalizedSource+":spirit:"+enemy+"#"+form;
            double[] weights={1d+Math.Max(0,attack),1d+Math.Max(0,health)/4d,1d+GrowthSeed(key+":luck")%1000/160d,1d+Math.Max(0,armor)*1.5d};
            CompanionOrigins Allocate(int total,string salt)
            {
                int low=Math.Max(1,(int)Math.Ceiling(total*.10d)),high=Math.Max(low,(int)Math.Floor(total*.45d));
                double sum=weights.Sum();var desired=weights.Select(w=>w/sum*total).ToArray();
                int[] parts=Enumerable.Repeat(low,4).ToArray();
                for(int i=parts.Sum();i<total;i++)
                {
                    int index=Enumerable.Range(0,4).Where(n=>parts[n]<high).OrderByDescending(n=>desired[n]-parts[n])
                        .ThenBy(n=>GrowthSeed(key+salt+":"+Invariant(n))).First();parts[index]++;
                }
                return new CompanionOrigins(parts[0],parts[1],parts[2],parts[3]);
            }
            return new CompanionSpeciesGrowth(normalizedSource+"."+enemy+(form==enemy?"":"."+form),definition,variant,Allocate(budget.Basis,":base"),Allocate(budget.Gain,":growth"));
        }
        private static void SaveExperience(JObject row,string rule,CompanionGrowthSnapshot current,CompanionGrowthPlan p,int gain)
        {
            int level=current.Level,xp=current.Experience;
            while(gain>0&&level<p.MaximumLevel)
            {
                int need=Need(p,level),used=Math.Min(gain,need-xp);gain-=used;xp+=used;
                if(xp==need){xp=0;level++;}
            }
            var archive=row["growth"] as JObject;
            if(archive==null)row["growth"]=archive=new JObject();
            archive[rule]=new JObject{["profile"]=current.Profile,["aptitude"]=current.Aptitude,["level"]=level,["experience"]=xp};
            if(level!=current.Level||xp!=current.Experience)row["revision"]=checked((long)row["revision"]!+1);
        }
    }
}
