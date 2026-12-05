using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Adventure.Modes
{
    public sealed class RouteDialogue
    {
        public string First {get;} public string Last {get;}
        public RouteDialogue(string first,string last){First=first;Last=last;}
    }
    public sealed class ModeFinale
    {
        public string MainLevel {get;} public string HiddenLevel {get;} public string RequiredCard {get;} public string? LegacyCard {get;}
        public RouteDialogue StandardEnding {get;} public RouteDialogue HiddenPrelude {get;} public RouteDialogue HiddenEnding {get;}
        public IReadOnlyDictionary<string,int> Counters {get;}
        public IReadOnlyDictionary<string,string> LegacyCounters {get;}
        public ModeFinale(string mainLevel,string hiddenLevel,string requiredCard,string? legacyCard,RouteDialogue standardEnding,
            RouteDialogue hiddenPrelude,RouteDialogue hiddenEnding,IDictionary<string,int> counters,IDictionary<string,string>? legacyCounters=null)
        {MainLevel=mainLevel;HiddenLevel=hiddenLevel;RequiredCard=requiredCard;LegacyCard=legacyCard;StandardEnding=standardEnding;
         HiddenPrelude=hiddenPrelude;HiddenEnding=hiddenEnding;Counters=new ReadOnlyDictionary<string,int>(new SortedDictionary<string,int>(counters,StringComparer.Ordinal));
         LegacyCounters=new ReadOnlyDictionary<string,string>(new SortedDictionary<string,string>(legacyCounters??new Dictionary<string,string>(),StringComparer.Ordinal));}
    }
    public enum EncounterMoment { RoundStart, BeforeAction, AfterAction }
    public enum EncounterWrite { AddBuff, RemoveBuff, Damage, TrueDamage, Shield, TriggerBuff, MoveCounter, QueueAction, BurnOwnerCards }
    public sealed class EncounterUnit
    {
        public string Id{get;} public int MaximumHealth{get;}
        public IReadOnlyDictionary<string,int> Buffs{get;} public IReadOnlyList<string> Positive{get;}public IReadOnlyList<string> Negative{get;}
        internal EncounterUnit(string id,int max,Dictionary<string,int> buffs,IEnumerable<string> positive,IEnumerable<string> negative)
        {Id=id;MaximumHealth=max;Buffs=new ReadOnlyDictionary<string,int>(buffs);Positive=Array.AsReadOnly(positive.ToArray());Negative=Array.AsReadOnly(negative.ToArray());}
        public int Stacks(string id)=>Buffs.TryGetValue(id,out int value)?value:0;
    }
    public sealed class EncounterObservation
    {
        public string Mode{get;}public string Enemy{get;}public string Action{get;}public EncounterMoment Moment{get;}
        public EncounterUnit Actor{get;}public EncounterUnit? Selected{get;}public IReadOnlyList<EncounterUnit> Opponents{get;}
        public IReadOnlyDictionary<string,int> Counters{get;}
        internal EncounterObservation(string mode,string enemy,string action,EncounterMoment moment,EncounterUnit actor,EncounterUnit? selected,
            IEnumerable<EncounterUnit> opponents,Dictionary<string,int> counters)
        {Mode=mode;Enemy=enemy;Action=action;Moment=moment;Actor=actor;Selected=selected;Opponents=Array.AsReadOnly(opponents.ToArray());
         Counters=new ReadOnlyDictionary<string,int>(counters);}
    }
    public sealed class EncounterInstruction
    {
        public EncounterWrite Kind{get;}public string Target{get;}public string Key{get;}public int Amount{get;}
        public EncounterInstruction(EncounterWrite kind,string target,string key="",int amount=0){Kind=kind;Target=target;Key=key;Amount=amount;}
    }
    public sealed class EncounterChanges
    {
        public IReadOnlyList<EncounterInstruction> Steps{get;}
        public EncounterChanges(IEnumerable<EncounterInstruction> steps){Steps=Array.AsReadOnly(steps.ToArray());}
    }
    public static class ModeEncounterPoints
    {
        public static readonly TransformPoint<EncounterObservation,EncounterChanges> Act=new TransformPoint<EncounterObservation,EncounterChanges>("Adventure.EncounterAction");
    }
    public sealed class ModeSettlementReceipt
    {
        public string Operation{get;} public string Run{get;}public string Player{get;}public string Ending{get;}public string Status{get;}public string Reason{get;}
        public int NativeScore{get;}public int PlannedMoney{get;}public int MoneyBefore{get;}public int ExpectedMoney{get;}
        public int TruthBefore{get;}public int ExpectedTruth{get;}public int PlayCountBefore{get;}public int ExpectedPlayCount{get;}
        public int? ObservedMoney{get;}public int? ObservedTruth{get;}public int? ObservedPlayCount{get;}
        internal ModeSettlementReceipt(string operation,string run,string player,string ending,string status,string reason,int score,int coins,
            int moneyBefore,int moneyAfter,int truthBefore,int truthAfter,int runsBefore,int runsAfter,int? seenMoney,int? seenTruth,int? seenRuns)
        {Operation=operation;Run=run;Player=player;Ending=ending;Status=status;Reason=reason;NativeScore=score;PlannedMoney=coins;
         MoneyBefore=moneyBefore;ExpectedMoney=moneyAfter;TruthBefore=truthBefore;ExpectedTruth=truthAfter;PlayCountBefore=runsBefore;ExpectedPlayCount=runsAfter;
         ObservedMoney=seenMoney;ObservedTruth=seenTruth;ObservedPlayCount=seenRuns;}
    }
    public interface IModeSettlementApi
    {
        Result<ModeSettlementReceipt> GetSettlement(string operation);
    }
}
