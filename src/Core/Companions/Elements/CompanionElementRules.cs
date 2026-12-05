using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class Attachment
    {
        internal string Id="",Buff="";
        internal int Maximum;
        internal bool Incoming;
    }
    private sealed class Reaction
    {
        internal string Id="",Status="",FieldEffect="";
        internal int HitMultiplier,Stacks,MagicDenominator,ClaimSeconds,ClaimPercent,ClaimLimit;
        internal bool HitSide,GeneratedSide,StatusSide,Spread;
    }
    private sealed class ElementRules
    {
        internal string Source="",Field="",ClaimChannel="";
        internal string[] Elements=Array.Empty<string>();
        internal Attachment[] Attachments=Array.Empty<Attachment>();
        internal readonly Dictionary<(string Existing,string Incoming),Reaction> Pairs=new();
        internal IEnumerable<string> Buffs=>Attachments.Select(a=>a.Buff).Concat(Pairs.Values.Select(r=>r.Status).Where(s=>s.Length>0)).Distinct(StringComparer.Ordinal);
    }
    private static ElementRules ReadElementRules(PublishedResourceRef origin,JObject data)
    {
        var rules=new ElementRules{Source=origin.ToString(),Field=(string?)data["field"]??"",ClaimChannel=(string?)data["claimChannel"]??origin.Id.ToString(),Elements=IntentIds(data,"elements").ToArray()};
        if(!Named(rules.ClaimChannel)||rules.Field.Length>0&&!Named(rules.Field))throw new InvalidDataException("原场地或结晶渠道缺少有效身份。");
        string owner=origin.Id.Provider.Value;
        if(!rules.ClaimChannel.StartsWith(owner+"/",StringComparison.Ordinal)&&!rules.ClaimChannel.StartsWith(owner+"_",StringComparison.Ordinal))
            throw new InvalidDataException("结晶渠道须属于当前发布者。");
        if(rules.Elements.Length is <1 or >32||rules.Elements.Any(v=>!ElementPrograms.Contains(v)))throw new InvalidDataException("反应原表包含不支持的元素。");
        rules.Attachments=IntentArray(data,"attachments",64).Select(a=>new Attachment{Id=IntentKey(a,"id"),Buff=IntentKey(a,"buff"),
            Maximum=IntentNumber(a,"maximum",1,1,1000),Incoming=(bool?)a["attachIncoming"]??false}).ToArray();
        if(rules.Attachments.Length==0||rules.Attachments.Select(a=>a.Id).Distinct().Count()!=rules.Attachments.Length||
            rules.Attachments.Select(a=>a.Buff).Distinct().Count()!=rules.Attachments.Length||
            rules.Attachments.Any(a=>a.Incoming&&!rules.Elements.Contains(a.Id)))throw new InvalidDataException("原附着顺序、受益状态或元素身份无效。");
        var names=new HashSet<string>(StringComparer.Ordinal);
        foreach(var node in IntentArray(data,"reactions",256))
        {
            var r=new Reaction{Id=IntentKey(node,"id"),Status=(string?)node["status"]??"",FieldEffect=(string?)node["fieldEffect"]??"",
                HitMultiplier=IntentNumber(node,"hitMultiplier",1,1,100),Stacks=IntentNumber(node,"stacks",0,0,10000),
                MagicDenominator=IntentNumber(node,"magicDenominator",0,0,1000),ClaimSeconds=IntentNumber(node,"claimSeconds",0,0,60),
                ClaimPercent=IntentNumber(node,"claimPercent",0,0,100),ClaimLimit=IntentNumber(node,"claimLimit",0,0,256),HitSide=(bool?)node["hitSide"]??false,
                GeneratedSide=(bool?)node["generatedSide"]??false,StatusSide=(bool?)node["statusSide"]??false,Spread=(bool?)node["spread"]??false};
            if(!names.Add(r.Id)||r.Status.Length!=0&&!IntentName(r.Status)||(r.Stacks>0)!=(r.Status.Length>0)||
                (r.ClaimSeconds>0)!=(r.ClaimPercent>0)||r.ClaimLimit>0&&r.ClaimSeconds==0||r.FieldEffect is not ("" or "charged" or "bloom" or "crystal"))
                throw new InvalidDataException("原反应的具名处理步骤不受支持 "+r.Id);
            var pairs=IntentIds(node,"pairs");
            if(pairs.Length==0)throw new InvalidDataException("原反应没有对应的有向配方 "+r.Id);
            foreach(string pair in pairs)
            {
                var parts=pair.Split('/');
                if(parts.Length!=2||!rules.Attachments.Any(a=>a.Id==parts[0])||!rules.Elements.Contains(parts[1])||
                    !rules.Pairs.TryAdd((parts[0],parts[1]),r))throw new InvalidDataException("元素反应的有向配方重复或缺少原件 "+pair);
            }
        }
        var propagated=rules.Pairs.Where(p=>p.Value.Spread).Select(p=>p.Key.Existing).ToHashSet(StringComparer.Ordinal);
        if(rules.Pairs.Any(p=>p.Value.Spread&&propagated.Contains(p.Key.Incoming)))
            throw new InvalidDataException("同一次扩散的次级附着不能再触发扩散。");
        return rules;
    }
    private readonly Dictionary<string,ElementRules> retainedElements=new(StringComparer.Ordinal);
    internal Aura.Core.Combat.Careers.CareerRuleService? CompoundElementBridge;
    partial void VerifyBirthElement(TrainingTable table,TrainingRow row,ref bool ready)
    {
        var rules=table.Reactions;
        if(rules==null||!rules.Elements.Contains(row.Element)||!rules.Pairs.Keys.Any(p=>p.Incoming==row.Element))return;
        foreach(string buff in rules.Buffs)CarrySource(DataType.Buff,buff);
        ready=CompoundElementBridge!=null;
    }
    private sealed class ElementPlan
    {
        public string Element="",Program="",Field="";
        public Dictionary<string,string> Sources=new(StringComparer.Ordinal);
        public ElementBody[] Bodies=Array.Empty<ElementBody>();
        public int[] CrystalPercents=Array.Empty<int>();
    }
    private sealed class ElementBody
    {
        public string Id="",Stamp="",Writer="",Side="";
    }
    private ElementPlan? FreezeElementPlan(Actor actor)
    {
        var school=actor.Data.School;
        if(school==null)return null;
        var table=OriginalSchoolTable(actor.Data.Collection,school.TrainingSource,school.ElementSource);
        var rules=table.Reactions;if(rules==null)return null;
        if(!rules.Elements.Contains(school.Element))throw new InvalidDataException("这个体的原出战元素不在反应原表。");
        var result=new ElementPlan{Element=school.Element,Program=rules.Source,Field=rules.Field,
            CrystalPercents=rules.Pairs.Values.Where(r=>r.ClaimSeconds>0).Select(r=>r.ClaimPercent).Distinct().OrderBy(n=>n).ToArray()};
        foreach(var status in rules.Buffs)result.Sources.Add(status,CarrySource(DataType.Buff,status));
        result.Bodies=FightManager.Instance.statuses.Values.Where(Alive).Distinct().OrderBy(u=>u.InstanceId,StringComparer.Ordinal)
            .Select(u=>new ElementBody{Id=u.InstanceId,Stamp=OriginalTargetStamp(actor,u),Writer=NativeIntentOwner(u),Side=EffectiveSide(u).ToString()}).ToArray();
        if(result.Bodies.Length==0||result.Bodies.Length>128||result.Bodies.Any(b=>string.IsNullOrEmpty(b.Stamp)||string.IsNullOrEmpty(b.Writer))||
            result.Bodies.Select(b=>b.Id).Distinct(StringComparer.Ordinal).Count()!=result.Bodies.Length)throw new InvalidDataException("原场上的施法者和受益身体尚未全部登记。");
        retainedElements.TryAdd(rules.Source,rules);
        return result;
    }
    private ElementRules OriginalElements(Actor actor,ElementPlan p)
    {
        if(retainedElements.TryGetValue(p.Program,out var rules))return rules;
        var school=actor.Data.School??throw new InvalidDataException("原精灵的培养声明不存在。");
        rules=OriginalSchoolTable(actor.Data.Collection,school.TrainingSource,school.ElementSource).Reactions;
        if(rules==null||rules.Source!=p.Program||!rules.Elements.Contains(p.Element)||p.Element!=school.Element)throw new InvalidDataException("原出手的元素脚本来源已改变。");
        retainedElements.Add(rules.Source,rules);return rules;
    }
}
