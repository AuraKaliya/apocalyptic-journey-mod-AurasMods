using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class TrainingState
    {
        internal TrainingTable Table=null!;
        internal TrainingRow Row=null!;
        internal CompanionIntentProfile Intent=null!;
        internal string Individual="",Uid="",Element="",ElementAssignment="",Passive="",IntentSource="",TrainingSource="",ElementSource="";
        internal long Revision;internal int Level,Speed;
        internal string Capture="";
        internal int ImportedSpeed;
        internal string[] ImportedIntents=Array.Empty<string>(),ImportedPassives=Array.Empty<string>();
        internal readonly List<string> Learned=new(),Passives=new(),Equipped=new(),New=new();
        internal readonly List<AbilityNode> Plan=new();
    }
    private sealed class AbilityNode {internal int Stage,Level;internal string Id="";internal bool Passive;}
    private sealed partial class DevelopmentApi
    {
        public Result<CompanionTrainingView> GetTraining(string collection,string individual)=>Read(collection,doc=>
        {
            var row=doc.Settled(individual);if(!row.IsSuccess)return Result<CompanionTrainingView>.Failure(row.Error);
            try{return Result<CompanionTrainingView>.Success(world.ViewTraining(world.IndividualTraining(collection,row.Value,individual)));}
            catch(Exception e){return Fail<CompanionTrainingView>(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
        });
        public Result<CompanionDevelopmentReceipt> EquipIntent(string collection,string individual,Revision expected,int slot,string ability,string intent)=>
            ChooseTraining(collection,individual,expected,slot,ability,intent,false);
        public Result<CompanionDevelopmentReceipt> EquipPassive(string collection,string individual,Revision expected,string ability,string intent)=>
            ChooseTraining(collection,individual,expected,-1,ability,intent,true);
        public Result<CompanionDevelopmentReceipt> SetElement(string collection,string individual,Revision expected,string element,string intent)=>
            Edit(collection,intent,"set-element",new JArray(individual,expected.Value,element),doc=>
            {
                if(element==null||!ElementPrograms.Contains(element))return Fail<(string,long,long)>(CoreErrorCode.InvalidInput,"选择未登记的元素。");
                var row=doc.Settled(individual,expected);if(!row.IsSuccess)return Result<(string,long,long)>.Failure(row.Error);
                try
                {
                    var state=world.IndividualTraining(collection,row.Value,individual);
                    if(!state.Table.Elements.Contains(element))return Fail<(string,long,long)>(CoreErrorCode.SourceUnavailable,"该收藏的原表未提供此元素。");
                    if(state.Element==element)return Change(individual,expected.Value,expected.Value);
                    state.Element=element;state.ElementAssignment="explicit-override";state.Revision=checked(expected.Value+1);
                    row.Value["school"]=WriteTraining(state);row.Value["revision"]=state.Revision;return Change(individual,expected.Value,state.Revision);
                }
                catch(Exception e){return Fail<(string,long,long)>(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
            });
        private Result<CompanionDevelopmentReceipt> ChooseTraining(string collection,string individual,Revision expected,int slot,string ability,string intent,bool passive)=>
            Edit(collection,intent,passive?"equip-passive":"equip-intent",new JArray(individual,expected.Value,slot,ability),doc=>
            {
                if(!IntentName(ability)||!passive&&(slot<0||slot>=3))return Fail<(string,long,long)>(CoreErrorCode.InvalidInput,"需要已学习的能力与有效技能槽。");
                var row=doc.Settled(individual,expected);if(!row.IsSuccess)return Result<(string,long,long)>.Failure(row.Error);
                try
                {
                    var state=world.IndividualTraining(collection,row.Value,individual);
                    if(passive)
                    {
                        if(!state.Passives.Contains(ability)||!state.Table.Passives.ContainsKey(ability))return Fail<(string,long,long)>(CoreErrorCode.SourceUnavailable,"此个体未习得或暂不可用的被动。");
                        if(state.Passive==ability)return Change(individual,expected.Value,expected.Value);state.Passive=ability;
                    }
                    else
                    {
                        if(slot>state.Equipped.Count||!state.Learned.Contains(ability)||world.FindDeclaredAction(state.Intent,ability) is not {Reserved:false,Wait:false})
                            return Fail<(string,long,long)>(CoreErrorCode.SourceUnavailable,"技能、原来源或前一槽位不可用。");
                        int occupied=state.Equipped.IndexOf(ability);
                        if(slot==state.Equipped.Count){if(occupied>=0)return Fail<(string,long,long)>(CoreErrorCode.Conflict,"此技能已占用另一槽。");state.Equipped.Add(ability);}
                        else if(occupied==slot)return Change(individual,expected.Value,expected.Value);
                        else{if(occupied>=0)state.Equipped[occupied]=state.Equipped[slot];state.Equipped[slot]=ability;}
                    }
                    state.New.Remove(ability);state.Revision=checked(expected.Value+1);
                    row.Value["school"]=WriteTraining(state);row.Value["revision"]=state.Revision;
                    return Change(individual,expected.Value,state.Revision);
                }
                catch(Exception e){return Fail<(string,long,long)>(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
            });
    }
    private static int TrainingRoll(string key,int lower,int upper)
    {
        uint count=(uint)(upper-lower+1);const ulong domain=1UL<<32;ulong limit=domain-domain%count;
        for(int n=0;;n++){uint roll=GrowthSeed(key+":"+Invariant(n));if(roll<limit)return lower+(int)(roll%count);}
    }
    private static string[] StoredAbilities(JToken? node)
    {
        if(node==null)return Array.Empty<string>();
        if(node is not JArray values||values.Count>256)throw new InvalidDataException("个体的能力清单结构不受支持。");
        var ids=values.Select(v=>v.Type==JTokenType.String?(string)v!:"").ToArray();
        if(ids.Any(id=>!IntentName(id))||ids.Distinct(StringComparer.Ordinal).Count()!=ids.Length)throw new InvalidDataException("个体的能力身份无效或重复。");
        return ids;
    }
    private static void GrowAbilities(List<string> target,IEnumerable<string> input)
    {foreach(string id in input)if(!target.Contains(id))target.Add(id);}
    private TrainingState IndividualTraining(string collection,JObject data,string id)
    {
        var legacy=data["legacyInstance"] as JObject;var birth=data["birth"] as JObject;var school=data["school"] as JObject;
        if(data["birth"]!=null&&birth==null||data["school"]!=null&&school==null||data["legacyInstance"]!=null&&legacy==null)
            throw new InvalidDataException("个体的历史来源、出生单或培养记录损坏。");
        string enemy=(string?)data["species"]??"";
        string variant=(string?)birth?["variant"]??(string?)data["originalForm"]?["variant"]??enemy;
        var reference=school??birth;
        var (table,row,profile)=ResolveSchoolSources(collection,enemy,variant,(string?)reference?["intentSource"],(string?)reference?["trainingSource"],(string?)reference?["elementSource"]);
        if(profile.Id!=row.Profile||profile.EnemyId!=SpeciesKey(enemy))throw new InvalidDataException("此身体缺少原种族意图配置。");
        string intentSource=profile.Source.ToString(),trainingSource=table.Original.Definition.Training.ToString(),elementSource=table.Original.Definition.Elements.ToString();
        if(birth!=null&&((string?)birth["species"]!=row.Species||(string?)birth["definition"]!=enemy||
            (string?)birth["intentSource"]!=intentSource||(string?)birth["trainingSource"]!=trainingSource||(string?)birth["elementSource"]!=elementSource))
            throw new InvalidDataException("出生回执的原物种、意图、被动或元素发布不等于当前注册原件。");
        if(school!=null&&((int?)school["schema"]!=1||(string?)school["intentSource"]!=intentSource||
            (string?)school["trainingSource"]!=trainingSource||(string?)school["elementSource"]!=elementSource))
            throw new InvalidDataException("个体已选能力的旧版原表暂未就绪。");
        var native=legacy?["Training"] as JObject;
        if(legacy?["Training"]!=null&&native==null)throw new InvalidDataException("旧个体的 Training 原件损坏。");
        string uid=(string?)legacy?["Identity"]?["SpiritUid"]??id;
        string element=(string?)school?["element"]??(string?)legacy?["Element"]?["ElementId"]??(string?)birth?["element"]??row.Element;
        if(!ElementPrograms.Contains(element))throw new InvalidDataException("旧个体的元素身份不受支持 "+element);
        int level=(int?)legacy?["Growth"]?["Level"]??1;
        if(data["growth"] is JObject growth)foreach(var entry in growth.Properties())
            if((string?)entry.Value["profile"]==row.Profile||(string?)entry.Value["profile"]==row.Species)
                level=Math.Max(level,(int?)entry.Value["level"]??1);
        var s=new TrainingState{Individual=id,Uid=uid,Table=table,Row=row,Intent=profile,Level=level,Revision=(long)data["revision"]!,
            Element=element,ElementAssignment=(string?)school?["elementAssignment"]??(string?)legacy?["Element"]?["Source"]??(legacy==null?"capture-default":"legacy-migration"),
            IntentSource=intentSource,TrainingSource=trainingSource,ElementSource=elementSource};
        int speed=(int?)school?["speed"]??(int?)legacy?["Growth"]?["Speed"]??0;
        s.Speed=speed is >=80 and <=120?speed:TrainingRoll(uid+":"+row.Profile+":speed",80,120);
        s.Capture=(string?)data["capture"]??throw new InvalidDataException("旧个体缺原收藏回执。");
        if(legacy!=null)
        {
            if(s.Capture!="import/"+Hash(uid))throw new InvalidDataException("旧精灵与原个人收藏导入回执不符。");
            s.ImportedSpeed=(int?)legacy["Growth"]?["Speed"]??0;
            s.ImportedIntents=StoredAbilities(native?["LearnedIntentIds"]).Concat(StoredAbilities(native?["ResolvedInherentIntentIds"])).Distinct(StringComparer.Ordinal).ToArray();
            s.ImportedPassives=StoredAbilities(native?["LearnedPassiveIds"]).Concat(new[]{(string?)native?["ResolvedInherentPassiveId"]??""})
                .Where(id=>id.Length>0).Distinct(StringComparer.Ordinal).ToArray();
        }
        string[] defaults=birth==null?row.Defaults:StoredAbilities(birth["actions"]);
        string innate=(string?)native?["ResolvedInherentPassiveId"]??(string?)birth?["passive"]??row.Passive;
        if(string.IsNullOrEmpty(innate))innate=row.Passive;
        if(defaults.Length is <1 or >3||!table.Passives.ContainsKey(innate))throw new InvalidDataException("个体缺少原生初始技能或被动。");
        var inherited=StoredAbilities(native?["ResolvedInherentIntentIds"]);
        if(inherited.Length==0)inherited=profile.PveAttack.Concat(profile.PveDefense).Distinct(StringComparer.Ordinal).ToArray();
        GrowAbilities(s.Learned,StoredAbilities(school?["learned"]??native?["LearnedIntentIds"]));GrowAbilities(s.Learned,inherited);GrowAbilities(s.Learned,defaults);
        GrowAbilities(s.Passives,StoredAbilities(school?["passives"]??native?["LearnedPassiveIds"]));GrowAbilities(s.Passives,new[]{innate});
        GrowAbilities(s.Equipped,StoredAbilities(school?["equipped"]??native?["EquippedIntentIds"]));
        if(s.Equipped.Count==0)GrowAbilities(s.Equipped,defaults);
        if(s.Equipped.Count>3)throw new InvalidDataException("原装配技能超过三个槽位。");
        s.Passive=(string?)school?["passive"]??(string?)native?["EquippedPassiveId"]??innate;if(s.Passive.Length==0)s.Passive=innate;
        GrowAbilities(s.New,StoredAbilities(school?["new"]??native?["NewAbilityIds"]));
        var saved=school?["plan"]??native?["UnlockPlan"];
        bool migrate=native!=null&&school==null&&((int?)native["TrainingPlanVersion"]??0)<2;
        if(migrate&&saved is JArray retired)
        {
            var previous=new HashSet<string>(retired.Select(n=>IntentKey(n,"AbilityId")),StringComparer.Ordinal);
            s.Learned.RemoveAll(previous.Contains);s.Passives.RemoveAll(previous.Contains);s.New.RemoveAll(previous.Contains);
            GrowAbilities(s.Learned,inherited);GrowAbilities(s.Passives,new[]{innate});GenerateTrainingPlan(s);
        }
        else if(saved is JArray nodes&&nodes.Count>0)
        {
            if(nodes.Count>5)throw new InvalidDataException("培养解锁计划超过五阶。");
            foreach(var n in nodes)
            {
                bool historic=school==null;string ability=IntentKey(n,historic?"AbilityId":"id");
                string kind=(string?)n[historic?"AbilityKind":"kind"]??"";
                var item=new AbilityNode{Stage=IntentNumber(n,historic?"Stage":"stage",0,1,5),Level=IntentNumber(n,historic?"RequiredLevel":"level",0,1,10000),
                    Passive=kind=="Passive",Id=ability};
                if(kind is not ("Passive" or "Intent")||s.Plan.Any(v=>v.Stage==item.Stage||v.Id==ability))throw new InvalidDataException("原始培养计划包含无效或重复的阶段。");
                s.Plan.Add(item);
            }
        }
        else if(saved!=null&&saved is not JArray)throw new InvalidDataException("培养计划格式有误。");
        else GenerateTrainingPlan(s);
        foreach(var n in s.Plan.Where(n=>n.Level<=s.Level).OrderBy(n=>n.Stage))
        {
            var list=n.Passive?s.Passives:s.Learned;
            if(!list.Contains(n.Id)){list.Add(n.Id);GrowAbilities(s.New,new[]{n.Id});}
        }
        if(migrate){s.Equipped.RemoveAll(i=>!s.Learned.Contains(i));GrowAbilities(s.Equipped,defaults.Where(i=>s.Learned.Contains(i)&&!s.Equipped.Contains(i)).Take(3-s.Equipped.Count).ToArray());if(!s.Passives.Contains(s.Passive))s.Passive=innate;}
        if(!s.Equipped.All(s.Learned.Contains)||!s.Passives.Contains(s.Passive))throw new InvalidDataException("旧装配包含尚未学习的能力，保留原件。");
        return s;
    }
    private static JObject WriteTraining(TrainingState s)=>new(){["schema"]=1,["speed"]=s.Speed,["element"]=s.Element,["elementAssignment"]=s.ElementAssignment,["passive"]=s.Passive,
        ["equipped"]=new JArray(s.Equipped),["learned"]=new JArray(s.Learned),["passives"]=new JArray(s.Passives),["new"]=new JArray(s.New),
        ["intentSource"]=s.IntentSource,["trainingSource"]=s.TrainingSource,["elementSource"]=s.ElementSource,
        ["plan"]=new JArray(s.Plan.Select(n=>new JObject{["id"]=n.Id,["stage"]=n.Stage,["level"]=n.Level,["kind"]=n.Passive?"Passive":"Intent"}))};
    private static string Field(string id,string key,string fallback)
    {
        var cache=GameConfigManager.Instance?.DataConfigCache;
        if(cache==null||!cache.TryGetValue(id,out var row)||row==null||!row.data.ContainsKey(key))return fallback;
        string value=row.data.Localize(key);return string.IsNullOrEmpty(value)?fallback:value;
    }
    private CompanionTrainingView ViewTraining(TrainingState s)
    {
        var list=new List<CompanionAbilityDescription>();
        foreach(string id in s.Learned.Concat(s.Passives).Concat(s.Plan.Select(a=>a.Id)).Distinct(StringComparer.Ordinal))
        {
            if(s.Table.Passives.TryGetValue(id,out var passive))
                list.Add(new CompanionAbilityDescription(id,passive.Name.Length>0?passive.Name:"被动能力",passive.Description,0,0,true));
            else if(FindDeclaredAction(s.Intent,id) is {Reserved:false,Wait:false} ability)
            {
                // A companion's adaptation can have different targets and
                // coefficients from the original enemy card. Its declared
                // text describes that program, without native format tokens.
                string name=string.IsNullOrWhiteSpace(ability.DisplayName)?Field(ability.Card,"Name","意图"):ability.DisplayName;
                string description=string.IsNullOrWhiteSpace(ability.Description)?Field(ability.Card,"Description",""):ability.Description;
                if(description.IndexOf('{')>=0)description="暂时无法预览该意图的效果。";
                list.Add(new CompanionAbilityDescription(id,name,description,ability.Cost,ability.Cooldown,true));
            }
            else list.Add(new CompanionAbilityDescription(id,"未知能力","该能力暂时不可用。",0,0,false));
        }
        return new CompanionTrainingView(s.Individual,s.Revision,s.Row.Species,s.Row.Profile,Field(s.Row.Enemy,"Name",s.Row.Species),s.Level,
            s.Element,s.ElementAssignment,s.Passive,s.Speed,list,s.Table.Elements,s.Equipped,s.Learned,s.Passives,s.Plan.Select(n=>new CompanionAbilityNode(n.Stage,n.Level,n.Passive,n.Id,n.Level<=s.Level)),s.New);
    }
    private void GenerateTrainingPlan(TrainingState s)
    {
        string seed=s.Uid+":"+s.Row.Profile+":training-v2";
        var known=new HashSet<string>(s.Learned.Concat(s.Passives),StringComparer.Ordinal);
        var own=OriginalIntentTable(s.Table.Original.Definition.Collection,s.Intent.Source.ToString()).Actions;
        string Pick(string salt,IEnumerable<string> ids)=>ids.Where(id=>!known.Contains(id)).OrderBy(id=>GrowthSeed(seed+":"+salt+":"+id)).ThenBy(id=>id,StringComparer.Ordinal).FirstOrDefault()??"";
        string[] Pool(string pool)=>own.Values.Where(r=>r.Pool==pool&&!r.Reserved&&!r.Wait).Select(r=>r.Id).ToArray();
        string Passive(string salt,string pool)
        {
            var terms=known.Where(own.ContainsKey).Select(id=>own[id]).ToArray();
            bool Eligible(PassiveRule r)=>r.Handler switch{
                "swift-calculation"=>terms.Any(i=>i.Effects.Any(e=>e.Speed>0)),"guardian-contract"=>terms.Any(i=>i.Type is "Defense" or "Recovery"),
                "combo-resonance"=>terms.Any(i=>i.Type is "Support" or "Recovery")&&terms.Any(i=>i.Type is "Attack" or "Defense"),
                "exploit-opening"=>terms.Any(i=>i.Type=="Attack"),"alternating-tactics"=>terms.Select(i=>i.Type).Distinct().Count()>1,
                "efficient-casting"=>terms.Any(i=>i.Cost>=2),_=>true};
            var candidates=s.Table.Passives.Values.Where(r=>r.Pool==pool).ToArray();var selected=candidates.Where(Eligible).ToArray();
            return Pick(salt,(selected.Length==0?candidates:selected).Select(r=>r.Id));
        }
        void Add(int stage,int lower,int upper,bool passive,string id)
        {
            if(id.Length==0||!known.Add(id))return;
            s.Plan.Add(new AbilityNode{Stage=stage,Level=TrainingRoll(seed+":level:"+Invariant(stage),lower,upper),Id=id,Passive=passive});
        }
        Add(1,6,10,false,Pick("ability:1",Pool("Common.Basic")));Add(2,14,18,false,Pick("ability:2",Pool("Common.Tactical")));
        Add(3,23,28,true,Passive("ability:3","Common.Core"));
        var types=s.Plan.Where(n=>!n.Passive).Select(n=>own[n.Id].Type).Distinct(StringComparer.Ordinal).ToList();
        var advanced=Pool("Common.Advanced");string diversity=types.Count==1?Pick("ability:4:diverse",advanced.Where(id=>own[id].Type!=types[0])):"";
        Add(4,32,38,false,diversity.Length>0?diversity:Pick("ability:4",advanced));
        bool passive=TrainingRoll(seed+":kind:5",0,1)==1;
        string last=passive?Passive("ability:5","Common.Advanced"):Pick("ability:5",advanced.Concat(Pool("Common.Tactical")).Concat(Pool("Common.Basic")));
        if(last.Length==0){passive=!passive;last=passive?Passive("ability:5:fallback","Common.Advanced"):Pick("ability:5:fallback",advanced);}
        Add(5,42,47,passive,last);
    }
}
