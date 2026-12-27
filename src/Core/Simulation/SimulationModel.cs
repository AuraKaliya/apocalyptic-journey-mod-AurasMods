using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;

namespace Aura.Core.Simulation
{
    internal enum SimEffectKind { Damage, Shield, Heal, TrueDamage, Dot, Power, SetPower, Stack, Clear }
    internal enum SimGroup { One, Enemies, Allies, All, OtherAllies, Others }
    internal enum SimScale { Flat, MaxHealth, MissingHealth, Stacks }
    internal readonly struct SimEffect
    {
        internal readonly SimEffectKind Kind;
        internal readonly int Amount, Selection, Divisor, Limit;
        internal readonly SimulationTarget Target;
        internal readonly SimGroup Group;
        internal readonly SimScale Scale;
        internal readonly string Status, SourceStatus, SecondStatus;
        internal readonly bool FromTarget;
        internal SimEffect(SimEffectKind kind,int amount,SimulationTarget target,int selection=0,SimGroup group=SimGroup.One,
            string status="",SimScale scale=SimScale.Flat,int divisor=1,string sourceStatus="",string secondStatus="",bool fromTarget=false,int limit=0)
        {
            Kind=kind;Amount=amount;Target=target;Selection=selection;Group=group;Status=status;
            Scale=scale;Divisor=divisor;SourceStatus=sourceStatus;SecondStatus=secondStatus;FromTarget=fromTarget;Limit=limit;
        }
    }
    internal sealed partial class CardRule
    {
        internal readonly SimEffect[] Effects;
        internal readonly string? Gap;
        internal readonly bool Retain,RemovedOnUse;
        internal readonly string Script;
        internal readonly Combat.ExtraTargets Affected;
        internal readonly int Repeats,LaterRepeats;
        internal readonly ForecastProgram? Forecast;
        internal CardRule WithForecast(ForecastProgram program)=>new(Script,Retain,Repeats,Effects,Gap,RemovedOnUse,Affected,program,LaterRepeats);
        internal CardRule Subsequent(long count)=>count==Repeats?this:
            new(Script,Retain,Repeats,Effects,Gap,RemovedOnUse,Affected,Forecast,count is >=0 and <=64?(int)count:-1);
        internal CardRule AfterPlay()=>LaterRepeats==Repeats?this:new(Script,Retain,LaterRepeats,Effects,
            LaterRepeats<0?"后续使用次数超出试算范围。":Gap,RemovedOnUse,Affected,Forecast);
        internal CardRule(string script, bool retain, int repeats, IEnumerable<SimEffect> effects, string? gap,bool removedOnUse=false,
            Combat.ExtraTargets affected=Combat.ExtraTargets.None,ForecastProgram? forecast=null,int? laterRepeats=null)
        { Script = script; Retain = retain; Repeats = repeats; LaterRepeats=laterRepeats??repeats; Effects = effects.ToArray(); Gap = gap; RemovedOnUse=removedOnUse; Affected=affected;Forecast=forecast; }

    }
    internal sealed class AttackCompletion
    {
        internal readonly string Source;
        internal readonly int Amount;
        internal readonly bool IgnoreShield;
        internal AttackCompletion(string source, int amount, bool ignoreShield)
        { Source = source; Amount = amount; IgnoreShield = ignoreShield; }
    }
    internal sealed class UnitRule
    {
        internal readonly Dictionary<string, float> Values, Filters;
        internal readonly bool Player,ShieldKnown;
        internal readonly string? Gap;
        internal readonly AttackCompletion[] AfterAttack;
        internal UnitRule(bool player, IEnumerable<KeyValuePair<string,float>> values, IEnumerable<KeyValuePair<string,float>> filters,
            string? gap, IEnumerable<AttackCompletion>? afterAttack = null,bool shieldKnown=true)
        { Player = player; ShieldKnown=shieldKnown; Values = values.ToDictionary(v=>v.Key,v=>v.Value,StringComparer.Ordinal); Filters = filters.ToDictionary(v=>v.Key,v=>v.Value,StringComparer.Ordinal); Gap = gap;
          AfterAttack = afterAttack?.ToArray() ?? Array.Empty<AttackCompletion>(); }
        internal float Get(string key, float fallback) => Values.TryGetValue(key, out var value) ? value : fallback;
        internal UnitRule WithValue(string attribute,float total)
        {
            var values = new Dictionary<string,float>(Values,StringComparer.Ordinal) { [attribute] = total };
            return new UnitRule(Player,values,Filters,Gap,AfterAttack,ShieldKnown);
        }
    }
    internal sealed class BlueprintBattleFacts
    {
        internal static (int Threshold,int Debit) BasePrice(int cost,UnitRule actor)
        {
            int threshold=Math.Max(0,checked((int)(cost*actor.Get("CardCost",1))));
            return (threshold,Math.Min(threshold,4));
        }
        internal readonly int MaxEnergy;
        internal readonly bool BaseWorkPrices, LateThrow, HasTransforms;
        internal readonly bool? TrueIgnoresShield,DotIgnoresShield;
        internal readonly float PlayerHealthGain, PlayerHeal;
        internal readonly string[] Enemies, Friends;
        internal BlueprintBattleFacts(int maxEnergy, bool? trueIgnoresShield, float playerHealthGain, float playerHeal,
            IEnumerable<string> enemies, IEnumerable<string> friends,bool baseWorkPrices=false, bool lateThrow=true,bool hasTransforms=false,bool? dotIgnoresShield=null)
        {
            MaxEnergy=maxEnergy; TrueIgnoresShield=trueIgnoresShield; DotIgnoresShield=dotIgnoresShield; PlayerHealthGain=playerHealthGain; PlayerHeal=playerHeal;
            Enemies=enemies.ToArray(); Friends=friends.ToArray();BaseWorkPrices=baseWorkPrices;LateThrow=lateThrow;HasTransforms=hasTransforms;
        }
    }
    internal sealed class BattleRules
    {
        internal readonly object Issuer;
        internal readonly int Strength, Perceive;
        internal readonly float FriendlyShieldFactor;
        internal readonly int? WorkUseCount,SeatPowerCap;
        internal readonly BlueprintBattleFacts? Work;
        internal readonly IReadOnlyDictionary<string, CardRule> Cards;
        internal readonly IReadOnlyDictionary<string, UnitRule> Units;
        internal BattleRules(object issuer, int strength, int perceive, float friendlyShieldFactor, IReadOnlyDictionary<string,CardRule> cards,
            IReadOnlyDictionary<string,UnitRule> units, int? workUseCount = null, BlueprintBattleFacts? work = null,int? seatPowerCap=null)
        { Issuer = issuer; Strength = strength; Perceive = perceive; FriendlyShieldFactor = friendlyShieldFactor; Cards = cards; Units = units;
          WorkUseCount = workUseCount; Work=work; SeatPowerCap=seatPowerCap; }
        internal BattleRules Advance(Dictionary<string,UnitRule> units,string? playedBy)
        {
            var next=Cards;
            if(playedBy!=null)
            {
                if(units[playedBy].Get("UseCount",1)!=1)units[playedBy]=units[playedBy].WithValue("UseCount",1);
                if(Cards.Values.Any(rule=>rule.Repeats!=rule.LaterRepeats))
                    next=Cards.ToDictionary(p=>p.Key,p=>p.Value.AfterPlay(),StringComparer.Ordinal);
            }
            return new BattleRules(Issuer,Strength,Perceive,FriendlyShieldFactor,next,units,
                playedBy!=null&&WorkUseCount.HasValue?1:WorkUseCount,Work,SeatPowerCap);
        }
    }

    internal sealed partial class IsolatedBattle
    {
        internal BattleSnapshot State { get; private set; }
        private int index;
        internal IsolatedBattle(BattleSnapshot snapshot) => State = snapshot;
        internal Result<SimulationStep> NumericGap(string reason) => Result<SimulationStep>.Success(
            new SimulationStep(index,State,Array.Empty<SimulationDelta>(),Array.Empty<string>(),new SimulationGap("Number",reason)));
        internal IReadOnlyList<SimulationAction> Candidates()
        {
            var actions = new List<SimulationAction>();
            if (!State.CanPlay || !State.Units.Any(u=>u.InstanceId==State.ActorUnitId && u.Active)) return actions.AsReadOnly();
            foreach (var card in State.Hand.Where(c=>c.Usable && c.RequiredPower<=State.Power && c.ChargedPower<=State.Power))
            {
                if (card.Target == SimulationTarget.Selected)
                    actions.AddRange(State.Units.Where(u => card.LegalTargets == null ?
                        u.Active && u.Side == VisibleSide.Enemy : u.Active && card.LegalTargets.Contains(u.InstanceId, StringComparer.Ordinal))
                        .Select(u=>new SimulationAction(card.InstanceId,u.InstanceId,index,this)));
                else if (card.Target != SimulationTarget.RandomEnemy || State.Units.Any(u=>u.Active && u.Side==VisibleSide.Enemy))
                    actions.Add(new SimulationAction(card.InstanceId,card.Target==SimulationTarget.Self?State.ActorUnitId:null,index,this));
            }
            return actions.AsReadOnly();
        }

        internal Result<SimulationStep> Step(SimulationAction action, IReadOnlyList<string> random)
        {
            if (action == null || !ReferenceEquals(action.Session,this) || action.Step!=index)
                return Result<SimulationStep>.Failure(CoreErrorCode.StaleRevision,"This action belongs to another simulation step.");
            var card=State.Hand.Single(c=>c.InstanceId==action.CardInstance);
            var rules=(BattleRules)State.Boundary;
            return Resolve(rules.Cards[card.InstanceId], card.DefinitionId, action.TargetInstance, random, card);
        }

        internal Result<SimulationStep> Trigger(string definition, CardRule rule, IReadOnlyList<string> random, string? target = null,bool describe=true) =>
            Resolve(rule, definition, target, random, null,describe);

        private Result<SimulationStep> Resolve(CardRule rule, string definition, string? targetInstance, IReadOnlyList<string> random, VisibleHandCard? played,bool describe=true)
        {
            if (random==null || random.Any(string.IsNullOrEmpty))
                return Result<SimulationStep>.Failure(CoreErrorCode.InvalidInput,"Known random results must identify actual targets.");
            var used=new List<string>();
            Result<SimulationStep> Gap(string kind,string reason) => Result<SimulationStep>.Success(
                new SimulationStep(index,State,Array.Empty<SimulationDelta>(),Array.Empty<string>(),new SimulationGap(kind,reason),
                    played==null?null:Estimate(rule,played,targetInstance)));
            if(rule.Gap!=null)return Gap(definition,rule.Gap);
            var turn=new ActionEffects(State,definition,played?.ChargedPower??0);
            var issue=turn.Run(rule,targetInstance,random,used);
            if(issue!=null)return Gap(issue.Operation,issue.Reason);
            if(played!=null)turn.AfterPlay();
            var next=turn.Result(rule,played);
            var changes=describe?Compare(State,next):Array.Empty<SimulationDelta>();
            State=next;index++;
            return Result<SimulationStep>.Success(new SimulationStep(index,next,changes,used,null));
        }

        private static SimulationGap? ApplyHit(string id, string source, string type, int input, bool ignoreShield,
            Dictionary<string, VisibleUnit> units, Dictionary<string, UnitRule> factors)
        {
            var target = units[id]; var defence = factors[id];
            if (defence.Gap != null) return new SimulationGap(id, defence.Gap);
            int filtered = input;
            if (defence.Filters.TryGetValue(source, out float cardFilter)) filtered = (int)(filtered * (100f - cardFilter) / 100f);
            if (defence.Filters.TryGetValue(type, out float typeFilter)) filtered = (int)(filtered * (100f - typeFilter) / 100f);
            if (filtered <= 0) return null;
            // Build 27595138 uses the filtered value for immunity, then applies the original input.
            int amount = ignoreShield ? input : Math.Max(0, checked((int)((input + defence.Get("AttackedDefaultDamage", 0)) * defence.Get("AttackedPercentDamage", 1))));
            int absorbed = ignoreShield ? 0 : Math.Min(target.Shield, amount);
            int loss = amount - absorbed;
            float cap = defence.Get("MaxChangeHp", 1);
            if (cap < 1 && loss > 0)
            {
                float previous = defence.Get("thisHP", 0);
                loss = Math.Max(0, Math.Min(loss, checked((int)(target.MaxHealth * cap - previous))));
                factors[id] = defence.WithValue("thisHP",previous + loss);
            }
            if (loss >= target.Health) return new SimulationGap("Death", "The native death or resurrection continuation is required.");
            units[id] = target.With(target.Health - loss, target.Shield - absorbed);
            return null;
        }

        private static int RoundNative(float value)
        {
            if(float.IsNaN(value)||value<0||value>=int.MaxValue)throw new OverflowException("Simulated native value is outside the supported range.");
            double ceil=Math.Ceiling(value);
            return (int)(ceil-value<=.01?ceil:Math.Floor(value));
        }
        internal static IReadOnlyList<SimulationDelta> Compare(BattleSnapshot before,BattleSnapshot after)
        {
            var differences=new List<SimulationDelta>();
            void Add(string id,string field,int old,int next){if(old!=next)differences.Add(new SimulationDelta(id,field,old,next));}
            void Describe(string id, string field, string? old, string? next)
            { if (!string.Equals(old, next, StringComparison.Ordinal)) differences.Add(new SimulationDelta(id, field, old, next)); }
            Add(before.ActorUnitId,"Power",before.Power,after.Power);
            Add(before.ActorUnitId,"DrawCount",before.DrawCount,after.DrawCount);
            Add(before.ActorUnitId,"DiscardCount",before.DiscardCount,after.DiscardCount);
            Add(before.ActorUnitId,"CanPlay",before.CanPlay?1:0,after.CanPlay?1:0);
            var priorHand = before.Hand.Select((card, index) => (card, index)).ToDictionary(p => p.card.InstanceId, StringComparer.Ordinal);
            var nextHand = after.Hand.Select((card, index) => (card, index)).ToDictionary(p => p.card.InstanceId, StringComparer.Ordinal);
            foreach(var id in priorHand.Keys.Union(nextHand.Keys,StringComparer.Ordinal))
            {
                priorHand.TryGetValue(id, out var priorEntry); nextHand.TryGetValue(id, out var nextEntry);
                var previous = priorEntry.card; var next = nextEntry.card;
                Add(id,"Hand", previous == null ? 0 : 1, next == null ? 0 : 1);
                if (previous == null || next == null) continue;
                Add(id,"HandIndex",priorEntry.index,nextEntry.index);
                Add(id,"Usable",previous.Usable?1:0,next.Usable?1:0);
                Describe(id,"DefinitionId",previous.DefinitionId,next.DefinitionId);
                Describe(id,"Name",previous.Name,next.Name);
                Describe(id,"UnavailableReason",previous.UnavailableReason,next.UnavailableReason);
                Describe(id,"Target",previous.Target.ToString(),next.Target.ToString());
                Add(id,"RestrictsTargets",previous.LegalTargets==null?0:1,next.LegalTargets==null?0:1);
                var oldTargets = previous.LegalTargets ?? Array.Empty<string>();
                var newTargets = next.LegalTargets ?? Array.Empty<string>();
                foreach (string target in oldTargets.Union(newTargets, StringComparer.Ordinal))
                    Add(id,"LegalTarget/"+target,oldTargets.Contains(target)?1:0,newTargets.Contains(target)?1:0);
                Add(id,"RequiredPower",previous.RequiredPower,next.RequiredPower);
                Add(id,"ChargedPower",previous.ChargedPower,next.ChargedPower);
            }
            var a=before.Units.ToDictionary(u=>u.InstanceId,StringComparer.Ordinal);
            var b=after.Units.ToDictionary(u=>u.InstanceId,StringComparer.Ordinal);
            foreach(var id in a.Keys.Union(b.Keys,StringComparer.Ordinal))
            {
                a.TryGetValue(id,out var old);b.TryGetValue(id,out var next);
                if(ReferenceEquals(old,next))continue;
                Add(id,"Present",old==null?0:1,next==null?0:1);
                if(old==null||next==null)continue;
                Describe(id,"Name",old.Name,next.Name); Describe(id,"Side",old.Side.ToString(),next.Side.ToString());
                Add(id,"Health",old.Health,next.Health);Add(id,"MaxHealth",old.MaxHealth,next.MaxHealth);Add(id,"Shield",old.Shield,next.Shield);
                Add(id,"Active",old.Active?1:0,next.Active?1:0);
                if(ReferenceEquals(old.Buffs,next.Buffs)||old.Buffs.SequenceEqual(next.Buffs))continue;
                // VisibleUnit guarantees ordinal ordering. Compare the first stack per identity in a single pass.
                int i=0,j=0;
                while(i<old.Buffs.Count||j<next.Buffs.Count)
                {
                    bool left=j==next.Buffs.Count||i<old.Buffs.Count&&StringComparer.Ordinal.Compare(old.Buffs[i].Id,next.Buffs[j].Id)<=0;
                    string buff=left?old.Buffs[i].Id:next.Buffs[j].Id;
                    int x=i<old.Buffs.Count&&old.Buffs[i].Id==buff?old.Buffs[i].Stacks:0;
                    int y=j<next.Buffs.Count&&next.Buffs[j].Id==buff?next.Buffs[j].Stacks:0;
                    if(x!=y)Add(id,"Buff/"+buff,x,y);
                    while(i<old.Buffs.Count&&old.Buffs[i].Id==buff)i++;
                    while(j<next.Buffs.Count&&next.Buffs[j].Id==buff)j++;
                }
            }
            return differences.AsReadOnly();
        }
    }
}
