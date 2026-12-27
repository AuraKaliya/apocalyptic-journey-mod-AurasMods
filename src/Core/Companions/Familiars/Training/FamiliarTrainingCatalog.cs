using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed class TrainingCatalog
{
    internal sealed class Species
    {
        public string FullSpeciesId="",SpeciesId="",DisplayName="";
        public string[] Tags=Array.Empty<string>(),FinalBlessingIds=Array.Empty<string>();
        // Partner.csv uses a leading star for the unlock flag. GameConfigData prefixes the row id.
        internal bool NativeRow=>NumericId(SpeciesId)&&
            (FullSpeciesId==SpeciesId||FullSpeciesId=="*"+SpeciesId||FullSpeciesId=="Partner_"+SpeciesId);
        internal string PartnerId=>NativeRow?"Partner_"+SpeciesId:FullSpeciesId;
    }
    internal sealed class Trait
    {
        public string Id="",Name="",Description="",IconPath="",Category="",Pool="",ExclusiveGroup="";
        public int Tier,Weight=100,RequiredLevel=1,MaxRank=1;
        public string[] AllowedSpecies=Array.Empty<string>(),RequiredTags=Array.Empty<string>(),Tags=Array.Empty<string>();
        public JArray Effects=new();
        internal FamiliarBlessingOption Option()=>new(Id,Name,Description,IconPath);
    }
    internal readonly FamiliarTrainingPlan Plan;
    internal readonly Dictionary<string,Species> SpeciesById=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> nativeRows=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,Trait> Traits=new(StringComparer.Ordinal);
    internal readonly string Signature;
    internal static bool Name(string? s)=>!string.IsNullOrWhiteSpace(s)&&s!.Length<=180&&!s.Any(char.IsControl);
    internal TrainingCatalog(string provider,FamiliarTrainingPlan plan)
    {
        Plan=plan;
        if(plan==null||!Name(plan.Id)||plan.Id.Contains("/")||!Name(plan.Version)||plan.RegistryJson==null||plan.RegistryJson.Length>2000000||plan.VictoryExperience<0||
            plan.VictoryExperience>1000000||plan.FirstLevelExperience<1||plan.FirstLevelExperience>1000000||plan.ExperienceIncrease<0||plan.ExperienceIncrease>1000000)
            throw new InvalidDataException("使魔养成参数不完整。");
        var json=JObject.Parse(plan.RegistryJson,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
        if((int?)json["schemaVersion"]!=3||(string?)json["ownerModId"]!=provider||json["speciesProfiles"] is not JArray species||json["blessings"] is not JArray traits||
            species.Count>512||traits.Count>4096)throw new InvalidDataException("使魔养成表版本、数量或所有者不符。");
        foreach(var row in species)
        {
            var v=row.ToObject<Species>()??throw new InvalidDataException("种族描述缺失。");if(!Name(v.FullSpeciesId)||!Name(v.SpeciesId)||!Name(v.DisplayName)||
                v.Tags==null||v.FinalBlessingIds==null||!SpeciesById.TryAdd(v.PartnerId,v))throw new InvalidDataException("种族原件重复或无效。");
            if(v.NativeRow)
            {
                nativeRows.Add(v.SpeciesId,v.PartnerId);
                nativeRows.Add("*"+v.SpeciesId,v.PartnerId);
            }
        }
        foreach(var row in traits)
        {
            var v=row.ToObject<Trait>()??throw new InvalidDataException("祝福行缺失。");if(!Name(v.Id)||!Name(v.Name)||v.Weight<1||v.Weight>100000||v.Tier<1||v.Tier>5||v.RequiredLevel<1||v.RequiredLevel>10||
                v.Effects==null||v.AllowedSpecies==null||v.RequiredTags==null||v.Tags==null||v.Effects.OfType<JObject>().Count()!=v.Effects.Count||
                v.Effects.Any(e=>!Name((string?)e["kind"]))||!new[]{"growth","final-generic","final-tag","final-species"}.Contains(v.Category)||!Traits.TryAdd(v.Id,v))
                throw new InvalidDataException("祝福的身份、类别、权重或效果无效。");
        }
        if(SpeciesById.Values.SelectMany(x=>x.FinalBlessingIds).Any(id=>!Traits.TryGetValue(id,out var r)||r.Category!="final-species"))
            throw new InvalidDataException("种族最终祝福与原声明不符。");
        Signature=AtomicFileStore.Key(JsonConvert.SerializeObject(new object[]{provider,plan.Id,plan.Version,plan.VictoryExperience,plan.FirstLevelExperience,plan.ExperienceIncrease,json}));
    }
    internal string PartnerKey(string partner)=>nativeRows.TryGetValue(partner,out var key)?key:partner;
    private static bool NumericId(string value)=>value.Length>0&&value.All(c=>c>='0'&&c<='9');
    internal Species? Definition(string partner)
    {
        if(SpeciesById.TryGetValue(PartnerKey(partner),out var exact))return exact;
        // A withdrawn native row must not bind to a provider that happens to use the same number.
        if(NumericId(partner.TrimStart('*')))return null;
        var originals=SpeciesById.Values.Where(x=>x.SpeciesId==partner||x.FullSpeciesId.TrimStart('*')==partner).Take(2).ToArray();
        return originals.Length==1?originals[0]:null;
    }
    internal FamiliarBlessingOption Option(string id)=>Traits.TryGetValue(id,out var t)?t.Option():new FamiliarBlessingOption(id,id,"来源不可用","");
    internal int Needed(int level)=>level>=10?0:checked(Plan.FirstLevelExperience+(Math.Max(1,level)-1)*Plan.ExperienceIncrease);
    internal static int Stable(string value)
    {unchecked{uint result=2166136261;foreach(char c in value){result^=c;result*=16777619;}return (int)(result&0x7fffffff);}}
    internal static int Aptitude(string partner,int rebirth)
    {int floor=(int)Math.Min(70,30L+5L*Math.Max(0,rebirth));return floor+Stable(partner+"|rebirth|"+rebirth)%(101-floor);}
    internal bool Allows(Trait b,string partner)
    {
        var s=Definition(partner);
        return (b.AllowedSpecies.Length==0||b.AllowedSpecies.Any(k=>k==partner||s!=null&&Definition(k)==s))&&
            (b.RequiredTags.Length==0||s!=null&&b.RequiredTags.Any(t=>s.Tags.Contains(t,StringComparer.OrdinalIgnoreCase)));
    }
    internal FamiliarGrowthChoice? Offer(FamiliarBody b)
    {
        if(b.PendingId!="")return new FamiliarGrowthChoice(b.PendingId,b.At,b.At==8,b.Options.Select(Option));
        int stage=new[]{2,4,6,8}.FirstOrDefault(x=>x<=b.Level&&(x==8?b.Final.Length==0:b.Growth.Count< x/2));
        if(stage==0)return null;
        var owned=b.Growth.Concat(new[]{b.Final}).ToArray();var groups=owned.Where(Traits.ContainsKey).Select(x=>Traits[x].ExclusiveGroup).Where(x=>x!="").ToArray();
        var pool=Traits.Values.Where(x=>x.RequiredLevel<=stage&&!owned.Contains(x.Id)&&Allows(x,b.Partner)&&!groups.Contains(x.ExclusiveGroup)).ToArray();
        int top=b.Aptitude>=70?4:b.Aptitude>=50?3:b.Aptitude>=30?2:1;
        var random=new Random(Stable(b.Partner+"|"+b.Rebirth+"|"+stage+"|"+b.Roll));var selected=new List<Trait>();
        void Pick(IEnumerable<Trait> candidates)
        {
            var items=candidates.Where(x=>!selected.Contains(x)).ToArray();if(items.Length==0)return;
            int Weight(Trait t)=>checked(t.Weight*(t.Tier>=top?5:t.Tier==top-1?3:1));
            long total=items.Sum(x=>(long)Weight(x));long chance=total<=int.MaxValue?random.Next((int)total):(long)(random.NextDouble()*total);
            foreach(var t in items){chance-=Weight(t);if(chance<0){selected.Add(t);break;}}
        }
        int count=b.Aptitude>=70?3:2;Trait[] all;
        if(stage<8)
        {
            int highest=Math.Min(top,stage==2?2:stage==4?3:4);
            all=pool.Where(t=>t.Category=="growth"&&t.Tier<=highest).ToArray();
            if(all.Length!=0)Pick(all.Where(t=>t.Tier==all.Max(v=>v.Tier)));
        }
        else
        {
            var spec=Definition(b.Partner);var explicitTraits=spec?.FinalBlessingIds.Where(Traits.ContainsKey).Select(k=>Traits[k]).Where(pool.Contains).ToArray()??Array.Empty<Trait>();
            var special=explicitTraits.Length>0?explicitTraits:pool.Where(t=>t.Category=="final-tag"&&t.RequiredTags.Length>0).ToArray();
            if(special.Length==0)special=pool.Where(t=>t.Category=="final-species"&&t.AllowedSpecies.Length>0).ToArray();
            var generic=pool.Where(t=>t.Category=="final-generic").ToArray();Pick(special);Pick(generic);all=special.Concat(generic).Distinct().ToArray();
        }
        while(selected.Count<Math.Min(count,all.Length))Pick(all);
        if(selected.Count==0)return null;
        b.PendingId="choice-r"+b.Rebirth.ToString("000")+"-m"+stage.ToString("00")+"-"+b.Roll.ToString("000");b.OfferSource=Signature;b.At=stage;b.Options=selected.Select(t=>t.Id).ToList();b.Roll++;
        return new FamiliarGrowthChoice(b.PendingId,stage,stage==8,selected.Select(t=>t.Option()));
    }
}
internal sealed class FamiliarBody
{
    public string Partner="",Name="",Final="",PendingId="",OfferSource="";
    public int Level=1,Experience,Aptitude,Rebirth,Roll,At;
    public List<string> Growth=new(),Options=new();
    internal static FamiliarBody Fresh(string partner,TrainingCatalog c)=>new(){Partner=partner,Name=c.Definition(partner)?.DisplayName??partner,Aptitude=TrainingCatalog.Aptitude(partner,0)};
    internal TrainedFamiliar View(TrainingCatalog c,TrainingCatalog? offer=null)=>new(c.PartnerKey(Partner),
        Name==Partner?c.Definition(Partner)?.DisplayName??Name:Name,Level,Experience,c.Needed(Level),Aptitude,Rebirth,
        Growth.Concat(Final==""?Array.Empty<string>():new[]{Final}).Select(c.Option),PendingId==""?null:new FamiliarGrowthChoice(PendingId,At,At==8,Options.Select((offer??c).Option)));
    internal void Validate(TrainingCatalog c)
    {if(!TrainingCatalog.Name(Partner)||!TrainingCatalog.Name(Name)||Level<1||Level>10||Experience<0||(Level<10?Experience>=c.Needed(Level):Experience!=0)||
        Aptitude<0||Aptitude>100||Rebirth<0||Roll<0||Growth==null||Growth.Count>3||Growth.Distinct().Count()!=Growth.Count||
        Options==null||PendingId!=""&&(Options.Count<1||Options.Count>3||!new[]{2,4,6,8}.Contains(At)||At>Level))
        throw new InvalidDataException("该玩家的使魔培养字段损坏。");}
    internal void Earn(int amount,TrainingCatalog c)
    {
        long value=(long)Experience+amount;
        while(Level<10&&value>=c.Needed(Level)){value-=c.Needed(Level);Level++;}
        Experience=Level==10?0:checked((int)value);c.Offer(this);
    }
}
