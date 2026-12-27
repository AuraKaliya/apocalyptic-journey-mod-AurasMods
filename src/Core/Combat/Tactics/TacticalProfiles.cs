using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Foundation.Storage;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Combat.Tactics;

internal static class TacticalProfiles
{
    private static readonly JsonSerializerSettings format=new()
    {
        MaxDepth=32,DateParseHandling=DateParseHandling.None,MissingMemberHandling=MissingMemberHandling.Error,TypeNameHandling=TypeNameHandling.None,
        ObjectCreationHandling=ObjectCreationHandling.Replace,CheckAdditionalContent=true
    };
    internal static T Parse<T>(string content) where T:class=>
        JsonConvert.DeserializeObject<T>(content,format)??throw new InvalidDataException();
    internal static T Copy<T>(T draft) where T:class=>Parse<T>(JsonConvert.SerializeObject(draft,format));
    internal static T Load<T>(string file) where T:class
    {
        if(new FileInfo(file).Length>(typeof(T)==typeof(JObject)?1024:512)*1024)throw new InvalidDataException();
        return Parse<T>(File.ReadAllText(file));
    }
    internal static void Write(string file,object value)
    {
        byte[] bytes=AtomicFileStore.Utf8(JsonConvert.SerializeObject(value,format));
        if(bytes.Length>(value is Document?1024:512)*1024)throw new InvalidDataException();
        AtomicFileStore.Write(file,bytes);
    }

    internal sealed class Document
    {
        [JsonProperty(Required=Required.Always)] public int Version=2;
        [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public JToken Advisor=JValue.CreateNull();
        [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public JToken Projection=JValue.CreateNull();
    }
    internal static Document Read(string file)
    {
        if(!File.Exists(file))return new Document{Advisor=JToken.FromObject(Default()),Projection=JToken.FromObject(new ProjectionOptions{Plans=Default().Plans})};
        var data=Load<JObject>(file);
        if(data["Version"]?.Type!=JTokenType.Integer)throw new InvalidDataException();
        if(data["Version"]!.ToString()=="2")return Parse<Document>(data.ToString(Formatting.None));
        if(data["Version"]!.ToString()!="1")throw new InvalidDataException();
        // Split the former shared library only in memory. The next explicit save atomically writes both copies.
        data.Remove("Version");
        // Earlier versions allowed names distinguished only by surrounding spaces.
        void TrimNames(string field,int limit)
        {
            if(data[field] is not JArray rows)return;
            var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var item in rows.OfType<JObject>())
            {
                if(item["Name"]?.Type!=JTokenType.String)continue;
                string name=item["Name"]!.ToString().Trim();
                if(name.Length==0||name.Length>limit)continue;
                int suffix=1;string label=name;
                while(!used.Add(label))label=name.Substring(0,Math.Min(limit-4,name.Length))+" "+suffix++;
                item["Name"]=label;
            }
        }
        TrimNames("Plans",42);TrimNames("Models",40);
        var seat=new JObject();
        foreach(string key in new[]{"Revision","Notes","Plans","Models"})
            if(data[key] is {} shared)seat[key]=shared.DeepClone();
        foreach(string key in new[]{"Projection","AutoPlan","AutoModel","Mode","AutoSeconds","AutomaticLimit","RoundLimit"})
        {
            if(data[key] is {} item)seat[key]=item.DeepClone();
            data.Remove(key);
        }
        // A human does not have a previous automated move. Preserve those rules in the automation copy.
        if(Section<TacticalOptions>(data,legacy:true) is {} settings)
        {
            foreach(var plan in settings.Plans)plan.Rules.RemoveAll(r=>r.When.RequiresHistory());
            data=JObject.FromObject(settings);
        }
        return new Document{Advisor=data,Projection=seat};
    }
    internal static T? Section<T>(JToken value,bool legacy=false) where T:TacticalSetup
    {
        try
        {
            var data=value.DeepClone();
            if(data is not JObject root)return null;
            if(typeof(T)==typeof(TacticalOptions))
            {
                // Retired advisor selection can occur in both the shared v1 and split v2 settings.
                root.Remove("Guide");
                if(root["Chatter"]?.ToString()=="2")root["Chatter"]=1;
            }
            if(root["Models"] is JArray profiles)
                foreach(var item in profiles.OfType<JObject>())
                {
                    if(item["Credential"] is {} oldKey)
                    {
                        if(item["KeyVariable"]!=null||oldKey.Type!=JTokenType.String)return null;
                        item["KeyVariable"]=oldKey.ToString().Length==0?"":"AURA_TACTICS_"+oldKey;
                        item.Remove("Credential");
                    }
                    if(item["InputTokens"]==null&&item["Context"] is {} limit)item["InputTokens"]=limit.DeepClone();
                }
            var section=Parse<T>(root.ToString(Formatting.None));
            // Only the old two product-specific bits need conversion. Explicit library choices win.
            if(section is TacticalOptions advice&&root["SourceVersion"]==null&&advice.Libraries!=null)
            {
                bool named=(advice.Sources&TacticalSources.Declared)!=0;
                bool others=(advice.Sources&TacticalSources.Other)!=0;
                string key=ProviderRoles.FormerRulesLibrary;
                if(named!=others&&!advice.Libraries.Any(c=>c?.Key==key))
                    advice.Libraries.Add(new LibraryChoice{Key=key,Enabled=named,Title="战斗规则"});
                advice.Sources=others?advice.Sources|TacticalSources.Declared:advice.Sources&~TacticalSources.Declared;
            }
            return Valid(section)&&(legacy||section is not TacticalOptions||!section.Plans.Any(p=>p.Rules.Any(r=>r.When.RequiresHistory())))?section:null;
        }
        catch(Exception e) when(e is JsonException or InvalidDataException or OverflowException){return null;}
    }
    internal static bool Valid(TacticalSetup o)
    {
        if(o.Plans is not {Count:>0 and <=32}||o.Models is not {Count:<=12}||o.Notes is not {Length:<=8192}||
            !o.Plans.All(Valid)||!o.Models.All(Valid)||
            o.Models.Select(m=>m.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=o.Models.Count||
            o.Plans.Select(p=>p.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=o.Plans.Count)return false;
        bool Binding(int i)=>i>=-1&&i<o.Models.Count;
        return o switch
        {
            TacticalOptions a=>a.SourceVersion==2&&a.Libraries is {Count:<=256}&&a.Libraries.All(c=>c!=null&&c.Key is {Length:>0 and <=164}&&
                c.Title is {Length:>0 and <=80}&&c.Edition is {Length:<=80})&&a.Libraries.Select(c=>c.Key).Distinct().Count()==a.Libraries.Count&&
                (a.Sources&~TacticalSources.All)==0&&a.Preference is {Length:<=400}&&
                Enum.IsDefined(typeof(DecisionTrace),a.Trace)&&Enum.IsDefined(typeof(AdvisorMode),a.Guidance)&&Enum.IsDefined(typeof(GuidanceDisplay),a.Highlights)&&
                a.BattleLimit is >=0 and <=200&&a.TurnLimit is >=1 and <=8&&
                Enum.IsDefined(typeof(TacticalChatter),a.Chatter)&&a.PromptLimit is >=0 and <=8&&
                a.AdvicePlan>=0&&a.AdvicePlan<a.Plans.Count&&Binding(a.DeepModel)&&Binding(a.AdviceModel)&&a.ManualLimit is >=0 and <=200,
            ProjectionOptions p=>p.AutoPlan>=0&&p.AutoPlan<p.Plans.Count&&Enum.IsDefined(typeof(TacticalMode),p.Mode)&&
                Binding(p.AutoModel)&&p.AutomaticLimit is >=0 and <=200&&p.RoundLimit is >=0 and <=32&&p.AutoSeconds is >=1 and <=30,
            _=>false
        };
    }
    private static bool Named(string text,int max)=>!string.IsNullOrWhiteSpace(text)&&text.Length<=max&&!text.Any(char.IsControl);
    private static bool Valid(TacticalModel p)=>p!=null&&p.ValidationError().Length==0;

    internal static bool Valid(TacticalPlan p)=>p!=null&&Named(p.Name,42)&&p.Rules is {Count:<=64}&&p.Rules.All(Valid);
    internal static bool Valid(TacticalRule r)=>r!=null&&Named(r.Name,48)&&r.Definition is {Length:<=128}&&r.Career is {Length:<=128}&&
        Enum.IsDefined(typeof(TacticalSubject),r.Subject)&&Enum.IsDefined(typeof(TacticalWeight),r.Weight)&&Tree(r.When,0);
    private static bool Tree(TacticalCondition c,int depth)
    {
        if(c==null||depth>5||c.Children==null||c.Key==null||c.Key.Length>128||
           !Enum.IsDefined(typeof(TacticalFact),c.Fact)||!Enum.IsDefined(typeof(TacticalCompare),c.Compare))return false;
        if(c.Fact is TacticalFact.All or TacticalFact.Any or TacticalFact.Not)
            return c.Children.Count is >=1 and <=8&&(c.Fact!=TacticalFact.Not||c.Children.Count==1)&&c.Children.All(x=>Tree(x,depth+1));
        if(c.Fact is TacticalFact.Buff or TacticalFact.TargetBuff or TacticalFact.Career or TacticalFact.HandContains or
            TacticalFact.SkillCooldown or TacticalFact.Tag or TacticalFact.Previous)
            if(!Named(c.Key,128))return false;
        return c.Children.Count==0&&c.Fact!=TacticalFact.Threat;
    }
    internal static TacticalOptions Default()=>new()
    {
        Plans=new()
        {
            new TacticalPlan{Name="稳健推进",Rules=new()
            {
                new TacticalRule{Name="保护低生命队友",Subject=TacticalSubject.IgniteAllies,Weight=TacticalWeight.Forbid,
                    When=new TacticalCondition{Fact=TacticalFact.LowestAllyPercent,Compare=TacticalCompare.AtMost,Value=30}},
                new TacticalRule{Name="低生命时优先治疗",Subject=TacticalSubject.Heal,Weight=TacticalWeight.PreferStrongly,
                    When=new TacticalCondition{Fact=TacticalFact.HealthPercent,Compare=TacticalCompare.Less,Value=40}},
                new TacticalRule{Name="优先击败残血敌人",Subject=TacticalSubject.Attack,Weight=TacticalWeight.Prefer,
                    When=new TacticalCondition{Fact=TacticalFact.TargetHealth,Compare=TacticalCompare.AtMost,Value=5}}
            }},
            new TacticalPlan{Name="速战速决",Rules=new(){new TacticalRule{Name="优先攻击",Subject=TacticalSubject.Attack,Weight=TacticalWeight.Prefer}}},
            new TacticalPlan{Name="团队支援",Rules=new(){new TacticalRule{Name="优先治疗",Subject=TacticalSubject.Heal,Weight=TacticalWeight.Prefer},
                new TacticalRule{Name="禁止引燃队友",Subject=TacticalSubject.IgniteAllies,Weight=TacticalWeight.Forbid,
                    When=new TacticalCondition{Fact=TacticalFact.Allies,Compare=TacticalCompare.Greater}}}}
        }
    };
}
