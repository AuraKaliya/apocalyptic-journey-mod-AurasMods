using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Simulation;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Records
{
    /// <summary>Only the local visible simulation crosses this disk boundary. Issuer and Unity objects are never serialized.</summary>
    internal static class RecordedSimulation
    {
        internal static JObject Save(BattleSnapshot snapshot)
        {
            if(!(snapshot.Boundary is BattleRules rules))throw new InvalidDataException("Unsupported simulation rule boundary.");
            return JObject.FromObject(new {
                format=1,scope=snapshot.Battle.InstanceId,generation=snapshot.Battle.Generation,player=snapshot.Player.Id,
                revision=snapshot.Revision.Value,actor=snapshot.ActorUnitId,playable=snapshot.CanPlay,power=snapshot.Power,
                draw=snapshot.DrawCount,discard=snapshot.DiscardCount,hand=snapshot.Hand,units=snapshot.Units,
                strength=rules.Strength,perceive=rules.Perceive,shield=rules.FriendlyShieldFactor,workUseCount=rules.WorkUseCount,
                work=rules.Work is BlueprintBattleFacts w ? new {w.MaxEnergy,w.TrueIgnoresShield,w.PlayerHealthGain,w.PlayerHeal,w.Enemies,w.Friends,w.BaseWorkPrices,w.LateThrow,w.HasTransforms} : null,
                cards=rules.Cards.ToDictionary(p=>p.Key,p=>new {script=p.Value.Script,retain=p.Value.Retain,repeats=p.Value.Repeats,gap=p.Value.Gap,
                    effects=p.Value.Effects.Select(e=>new {kind=(int)e.Kind,target=(int)e.Target,amount=e.Amount,selection=e.Selection})}),
                unitRules=rules.Units.ToDictionary(p=>p.Key,p=>new {player=p.Value.Player,values=p.Value.Values,filters=p.Value.Filters,gap=p.Value.Gap,
                    after=p.Value.AfterAttack.Select(a=>new {source=a.Source,amount=a.Amount,ignore=a.IgnoreShield})}) });
        }
        private static JToken Field(JToken source,string name)=>source[name]??throw new InvalidDataException("Missing archived simulation field "+name);
        private static string S(JToken source,string key)=>(string?)Field(source,key)??throw new InvalidDataException("Missing archived string "+key);
        internal static BattleSnapshot Restore(JObject data,string owner,object issuer)
        {
            if((int?)data["format"]!=1||S(data,"player")!=owner)throw new InvalidDataException("Unsupported archived simulation or incorrect owner.");
            var cards=new Dictionary<string,CardRule>(StringComparer.Ordinal);
            foreach(var p in ((JObject)Field(data,"cards")).Properties())
            {
                var c=p.Value;
                var effects=Field(c,"effects").Select(e=>new SimEffect((SimEffectKind)(int)Field(e,"kind"),(int)Field(e,"amount"),
                    (SimulationTarget)(int)Field(e,"target"),(int)Field(e,"selection")));
                cards.Add(p.Name,new CardRule(S(c,"script"),(bool)Field(c,"retain"),(int)Field(c,"repeats"),effects,(string?)c["gap"]));
            }
            var unitRules=new Dictionary<string,UnitRule>(StringComparer.Ordinal);
            foreach(var p in ((JObject)Field(data,"unitRules")).Properties())
            {
                var u=p.Value;var after=Field(u,"after").Select(a=>new AttackCompletion(S(a,"source"),(int)Field(a,"amount"),(bool)Field(a,"ignore")));
                unitRules.Add(p.Name,new UnitRule((bool)Field(u,"player"),Field(u,"values").ToObject<Dictionary<string,float>>()!,
                    Field(u,"filters").ToObject<Dictionary<string,float>>()!,(string?)u["gap"],after));
            }
            var hand=Field(data,"hand").Select(c=>new VisibleHandCard(S(c,"InstanceId"),S(c,"DefinitionId"),S(c,"Name"),(int)Field(c,"RequiredPower"),
                (int)Field(c,"ChargedPower"),(bool)Field(c,"Usable"),(SimulationTarget)(int)Field(c,"Target"),(string?)c["UnavailableReason"],c["LegalTargets"]?.ToObject<string[]>()));
            var units=Field(data,"units").Select(u=>new VisibleUnit(S(u,"InstanceId"),S(u,"Name"),(VisibleSide)(int)Field(u,"Side"),
                (int)Field(u,"Health"),(int)Field(u,"MaxHealth"),(int)Field(u,"Shield"),(bool)Field(u,"Active"),
                Field(u,"Buffs").Select(b=>new VisibleBuff(S(b,"Id"),(int)Field(b,"Stacks"))),(bool?)u["SelectableByCard"]));
            var scope=new ScopeRef(ScopeKind.Battle,S(data,"scope"),(int)Field(data,"generation"),OwnerRef.System);
            BlueprintBattleFacts? work=null;
            if(data["work"] is JObject w)
                work=new BlueprintBattleFacts((int)Field(w,"MaxEnergy"),(bool?)w["TrueIgnoresShield"],(float)Field(w,"PlayerHealthGain"),
                    (float)Field(w,"PlayerHeal"),Field(w,"Enemies").ToObject<string[]>()!,Field(w,"Friends").ToObject<string[]>()!,(bool?)w["BaseWorkPrices"]==true,(bool?)w["LateThrow"]??true,(bool?)w["HasTransforms"]==true);
            int? workUseCount=(int?)data["workUseCount"];
            if(workUseCount is <0 or >64)throw new InvalidDataException("Invalid archived workshop play count.");
            var rules=new BattleRules(issuer,(int)Field(data,"strength"),(int)Field(data,"perceive"),(float)Field(data,"shield"),cards,unitRules,workUseCount,work);
            return new BattleSnapshot(scope,new OwnerRef(OwnerKind.Player,owner),new Revision((long)Field(data,"revision")),S(data,"actor"),
                (bool)Field(data,"playable"),(int)Field(data,"power"),(int)Field(data,"draw"),(int)Field(data,"discard"),hand,units,rules);
        }
    }
}
