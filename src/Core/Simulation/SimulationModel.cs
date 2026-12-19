using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;

namespace Aura.Core.Simulation
{
    internal enum SimEffectKind { Damage, Shield, Heal, TrueDamage }
    internal readonly struct SimEffect
    {
        internal readonly SimEffectKind Kind;
        internal readonly int Amount;
        internal readonly SimulationTarget Target;
        internal readonly int Selection;
        internal SimEffect(SimEffectKind kind, int amount, SimulationTarget target, int selection = 0)
        { Kind = kind; Amount = amount; Target = target; Selection = selection; }
    }
    internal sealed class CardRule
    {
        // Recognize complete, literal native calls. An unsupported statement ends the preview before any payment.
        private static readonly Regex Call = new Regex(@"^(?:self[:.])?(?<method>[A-Za-z]+)\s*\(\s*[""'](?<arg>[a-zA-Z0-9]+)[""']\s*\)$",
            RegexOptions.CultureInvariant);
        internal readonly SimEffect[] Effects;
        internal readonly string? Gap;
        internal readonly bool Retain,RemovedOnUse;
        internal readonly string Script;
        internal readonly int Repeats;
        internal CardRule(string script, bool retain, int repeats, IEnumerable<SimEffect> effects, string? gap,bool removedOnUse=false)
        { Script = script; Retain = retain; Repeats = repeats; Effects = effects.ToArray(); Gap = gap; RemovedOnUse=removedOnUse; }

        internal static CardRule Read(string script, SimulationTarget defaultTarget, bool retain, int repeats, string? boundary)
        {
            var effects = new List<SimEffect>();
            var target = defaultTarget;
            int selection = 0;
            foreach (string raw in script.Split(';'))
            {
                string text = raw.Trim();
                if (text.Length == 0) continue;
                var match = Call.Match(text);
                if (!match.Success) return Finish("Unsupported native rule: " + text);
                string method = match.Groups["method"].Value, argument = match.Groups["arg"].Value;
                if (method == "SetStatus")
                {
                    selection++;
                    switch (argument)
                    {
                        case "Self": target = SimulationTarget.Self; break;
                        case "Target": target = SimulationTarget.Selected; break;
                        case "AllRandomTarget1": case "AllRandomTarget": target = SimulationTarget.RandomEnemy; break;
                        default: return Finish("Unsupported target selector: " + argument);
                    }
                    continue;
                }
                if (!int.TryParse(argument, NumberStyles.None, CultureInfo.InvariantCulture, out int amount))
                    return Finish("Expected a literal effect amount at " + method);
                switch (method)
                {
                    case "Damage": effects.Add(new SimEffect(SimEffectKind.Damage, amount, target, selection)); break;
                    case "ChangeDefence": effects.Add(new SimEffect(SimEffectKind.Shield, amount, target, selection)); break;
                    case "Heal": case "ChangeHp": effects.Add(new SimEffect(SimEffectKind.Heal, amount, target, selection)); break;
                    default: return Finish("Unsupported native effect: " + method);
                }
            }
            return Finish(boundary);
            CardRule Finish(string? gap) => new CardRule(script, retain, repeats, effects, gap);
        }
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
        internal readonly bool Player;
        internal readonly string? Gap;
        internal readonly AttackCompletion[] AfterAttack;
        internal UnitRule(bool player, IEnumerable<KeyValuePair<string,float>> values, IEnumerable<KeyValuePair<string,float>> filters,
            string? gap, IEnumerable<AttackCompletion>? afterAttack = null)
        { Player = player; Values = values.ToDictionary(v=>v.Key,v=>v.Value,StringComparer.Ordinal); Filters = filters.ToDictionary(v=>v.Key,v=>v.Value,StringComparer.Ordinal); Gap = gap;
          AfterAttack = afterAttack?.ToArray() ?? Array.Empty<AttackCompletion>(); }
        internal float Get(string key, float fallback) => Values.TryGetValue(key, out var value) ? value : fallback;
        internal UnitRule WithDamage(float total)
        {
            var values = new Dictionary<string,float>(Values,StringComparer.Ordinal) { ["thisHP"] = total };
            return new UnitRule(Player,values,Filters,Gap,AfterAttack);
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
        internal readonly bool? TrueIgnoresShield;
        internal readonly float PlayerHealthGain, PlayerHeal;
        internal readonly string[] Enemies, Friends;
        internal BlueprintBattleFacts(int maxEnergy, bool? trueIgnoresShield, float playerHealthGain, float playerHeal,
            IEnumerable<string> enemies, IEnumerable<string> friends,bool baseWorkPrices=false, bool lateThrow=true,bool hasTransforms=false)
        {
            MaxEnergy=maxEnergy; TrueIgnoresShield=trueIgnoresShield; PlayerHealthGain=playerHealthGain; PlayerHeal=playerHeal;
            Enemies=enemies.ToArray(); Friends=friends.ToArray();BaseWorkPrices=baseWorkPrices;LateThrow=lateThrow;HasTransforms=hasTransforms;
        }
    }
    internal sealed class BattleRules
    {
        internal readonly object Issuer;
        internal readonly int Strength, Perceive;
        internal readonly float FriendlyShieldFactor;
        internal readonly int? WorkUseCount;
        internal readonly BlueprintBattleFacts? Work;
        internal readonly IReadOnlyDictionary<string, CardRule> Cards;
        internal readonly IReadOnlyDictionary<string, UnitRule> Units;
        internal BattleRules(object issuer, int strength, int perceive, float friendlyShieldFactor, IReadOnlyDictionary<string,CardRule> cards,
            IReadOnlyDictionary<string,UnitRule> units, int? workUseCount = null, BlueprintBattleFacts? work = null)
        { Issuer = issuer; Strength = strength; Perceive = perceive; FriendlyShieldFactor = friendlyShieldFactor; Cards = cards; Units = units;
          WorkUseCount = workUseCount; Work=work; }
        internal BattleRules WithUnits(Dictionary<string,UnitRule> units) => new BattleRules(Issuer, Strength, Perceive, FriendlyShieldFactor,
            Cards, units, WorkUseCount, Work);
    }

    internal sealed class IsolatedBattle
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
                        u.Active && u.Side == VisibleSide.Enemy : card.LegalTargets.Contains(u.InstanceId, StringComparer.Ordinal))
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
            var rules=(BattleRules)State.Boundary;
            var used=new List<string>();
            Result<SimulationStep> Gap(string kind,string reason) => Result<SimulationStep>.Success(
                new SimulationStep(index,State,Array.Empty<SimulationDelta>(),Array.Empty<string>(),new SimulationGap(kind,reason)));
            if(rule.Gap!=null)return Gap(definition,rule.Gap);
            var units=State.Units.ToDictionary(u=>u.InstanceId,StringComparer.Ordinal);
            var factors=rules.Units.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
            var actor=factors[State.ActorUnitId];
            if(actor.Gap!=null)return Gap(State.ActorUnitId,actor.Gap);
            for(int repeat=0; repeat<rule.Repeats; repeat++)
            {
                var selections = new Dictionary<int,string>();
                foreach(var effect in rule.Effects)
                {
                    string? id = effect.Target==SimulationTarget.Self?State.ActorUnitId:targetInstance;
                    if(effect.Target==SimulationTarget.RandomEnemy && !selections.TryGetValue(effect.Selection,out id))
                    {
                        if(used.Count>=random.Count)return Gap("RandomTarget","The next observed random target is required.");
                        id=random[used.Count];
                        if(!units.TryGetValue(id,out var candidate) || candidate.Side!=VisibleSide.Enemy || !candidate.Active)
                            return Gap("RandomTarget","The supplied target is outside the visible eligible group.");
                        used.Add(id);
                        selections.Add(effect.Selection,id);
                    }
                    if(id==null || !units.TryGetValue(id,out var target) || !target.Active)
                        return Gap("Target","The rule requires a visible active target.");
                    var defence=factors[id];
                    if(defence.Gap!=null)return Gap(id,defence.Gap);
                    int hp=target.Health, shield=target.Shield;
                    switch(effect.Kind)
                    {
                        case SimEffectKind.TrueDamage:
                            if (rules.Work?.TrueIgnoresShield is not bool bypass) return Gap("TrueDamage", "快照缺少真实伤害类型的破盾规则。");
                            int originalTrue = RoundNative(effect.Amount * actor.Get("TruePercentDamage", 1));
                            var trueGap = ApplyHit(id, definition, "True", originalTrue, bypass, units, factors);
                            if (trueGap != null) return Gap(trueGap.Operation, trueGap.Reason);
                            continue;
                        case SimEffectKind.Damage:
                            int hit=RoundNative((effect.Amount*actor.Get("PercentDamage",1)+actor.Get("DefaultDamage",0))*
                                (actor.Player?1f+rules.Strength*.03f:1f));
                            var problem = ApplyHit(id, definition, "Normal", hit, false, units, factors);
                            if (problem != null) return Gap(problem.Operation, problem.Reason);
                            foreach (var reaction in actor.AfterAttack)
                            {
                                int bonus = RoundNative(reaction.Amount * actor.Get("TruePercentDamage", 1));
                                foreach (var visible in State.Units.Where(u => u.Side == VisibleSide.Enemy && u.Active))
                                {
                                    var after = ApplyHit(visible.InstanceId, reaction.Source, "True", bonus, reaction.IgnoreShield, units, factors);
                                    if (after != null) return Gap(after.Operation, after.Reason);
                                }
                            }
                            continue;
                        case SimEffectKind.Shield:
                            shield=checked(shield+RoundNative(effect.Amount*defence.Get("DefendPercent",1)*
                                (1f+rules.Perceive*.04f)*(defence.Player?rules.FriendlyShieldFactor:1f)));
                            break;
                        case SimEffectKind.Heal:
                            if(defence.Player && rules.Work==null || defence.Get("ConversionRate",0)!=0)
                                return Gap("Heal","Player healing modifiers or overheal conversion require their native rule.");
                            int baseHeal=checked((int)(effect.Amount*defence.Get("HealMultiplier",1)));
                            int healed=defence.Player?checked((int)Math.Round(baseHeal*rules.Work!.PlayerHeal,MidpointRounding.ToEven)):baseHeal;
                            hp=(int)Math.Min(target.MaxHealth,(long)hp+healed);
                            break;
                    }
                    units[id]=target.With(hp,shield);
                }
            }
            var next=new BattleSnapshot(State.Battle,State.Player,State.Revision,State.ActorUnitId,State.CanPlay,State.Power-(played?.ChargedPower??0),
                State.DrawCount,State.DiscardCount+(played!=null&&!rule.Retain&&!rule.RemovedOnUse?1:0),State.Hand.Where(h=>played==null||rule.Retain||h.InstanceId!=played.InstanceId),
                State.Units.Select(u=>units[u.InstanceId]),rules.WithUnits(factors));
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
            // Hit uses the filtered value for immunity, then the original input for application in build 25641160.
            int amount = ignoreShield ? input : Math.Max(0, checked((int)((input + defence.Get("AttackedDefaultDamage", 0)) * defence.Get("AttackedPercentDamage", 1))));
            int absorbed = ignoreShield ? 0 : Math.Min(target.Shield, amount);
            int loss = amount - absorbed;
            float cap = defence.Get("MaxChangeHp", 1);
            if (cap < 1 && loss > 0)
            {
                float previous = defence.Get("thisHP", 0);
                loss = Math.Max(0, Math.Min(loss, checked((int)(target.MaxHealth * cap - previous))));
                factors[id] = defence.WithDamage(previous + loss);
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
