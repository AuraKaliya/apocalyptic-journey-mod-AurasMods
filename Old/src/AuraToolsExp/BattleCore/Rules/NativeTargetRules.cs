using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>DiceWrapper.Roll and WithRange(...).Roll have different callback semantics.</summary>
public interface INativeTargetDice
{
    int WrappedDefault();
    int DirectRange(int minimum, int maximum);
}

public static class NativeTargetRules
{
    public static bool NeedsDiceBinding(string filter)
    {
        var normalized = filter.Replace("ExSelf", "");
        if (normalized.StartsWith("AllRandom", StringComparison.Ordinal)) return true;
        var digits = new string(normalized.Where(char.IsDigit).ToArray());
        if (digits.Length > 0) normalized = normalized.Replace(digits, "");
        return normalized == "Target";
    }
    public static IReadOnlyList<long> Select(SnapshotBuilder state, long configId, string filter, INativeTargetDice? dice = null, Action<IReadOnlyList<long>,int>? captureRandom = null)
    {
        var config = state.Entities[configId];
        var executorId = config.Fields["executor"].AsReference();
        var executor = state.Entities[executorId];
        var self = executor.Fields["Self"].AsReference();
        var target = executor.Fields["Target"].AsReference();
        var battle = state.Entities.Values.Single(x => x.Kind == EntityKind.Battle);
        var culture = CultureInfo.GetCultureInfo(state.Entities.Values.Single(x => x.Kind == EntityKind.Adventure).Fields[NativeDifficultyPrograms.CultureField].AsText());
        var allFriend = config.Fields.TryGetValue("vars/IsAllFriend", out var flag) && flag.AsText() == "True";
        var objectList = NativeStatusLists.ObjectList(state, executorId);
        void Targets(IEnumerable<long> values) => NativeStatusLists.ReplaceContents(state, NativeStatusLists.ObjectList(state,executorId), values);
        // Native clears the shared list before selecting or invoking any dice callback.
        NativeStatusLists.Clear(state, objectList);
        void Target(long value) { target = value; state.Entities[executorId] = state.Entities[executorId].WithField("Target", StateValue.Reference(value)); }
        IReadOnlyList<long> Finish(IEnumerable<long> values) { var result = values.ToArray(); Targets(result); return Array.AsReadOnly(result); }
        bool Is(long unit, string kind) => unit != 0 && state.Entities[unit].Fields["unit/is" + kind].AsBoolean();
        bool Dead(long unit) => state.Entities[unit].Fields["status/_state"].AsInt64() == 2;
        var enemies = battle.Fields["roster/enemies"].AsReferences();
        IEnumerable<long> ActiveEnemies() => enemies.Where(id => id != 0 && state.Entities[id].Fields["unit/enabled"].AsBoolean() && !Dead(id));
        List<long> Friends()
        {
            var result = new List<long>(); var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in battle.Fields["roster/players"].AsReferences())
                if (id != 0) { result.Add(id); seen.Add(state.Entities[id].Fields["unit/InstanceId"].AsText()); }
            foreach (var id in battle.Fields["roster/partners"].AsReferences())
                if (id != 0 && !Dead(id) && seen.Add(state.Entities[id].Fields["unit/InstanceId"].AsText())) result.Add(id);
            return result;
        }
        var excludeSelf = filter.Contains("ExSelf"); filter = filter.Replace("ExSelf", "");
        var random = filter.StartsWith("AllRandom", StringComparison.Ordinal);
        if (random) filter = filter.Replace("AllRandom", "");
        var digits = new string(filter.Where(char.IsDigit).ToArray()); var take = 1;
        if (digits.Length != 0) { take = NativeCombatNumbers.TextToInt(digits, culture); filter = filter.Replace(digits, ""); }
        var all = filter.StartsWith("All", StringComparison.Ordinal); var outer = all ? "All" : filter; var inner = all ? filter.Substring(3) : filter;
        if (!random)
        {
            // Early native returns deliberately precede ExSelf filtering.
            if (outer == "Self") return Finish(new[] { self });
            if (outer == "Target")
            {
                if (self == 0) throw new NativeRuleFaultException("Native Target selection requires Self.");
                if (Is(self, "Enemy")) { Target(battle.Fields["localPlayer"].AsReference()); return Finish(Friends()); }
                if (enemies.Count == 0) return NativeStatusLists.Read(state,NativeStatusLists.ObjectList(state,executorId));
                if ((Is(self, "FightPlayer") || Is(self, "Partner")) && target == 0)
                {
                    if (enemies[0] == 0) throw new NativeRuleFaultException("Native first enemy is null.");
                    Target(enemies[0]);
                    if (allFriend)
                    {
                        var friends = Friends(); var maximum = friends.Count - 1;
                        Target(maximum <= 0 ? 0 : friends[(dice ?? throw new NotSupportedException("Target selection needs the direct native dice path.")).DirectRange(0, maximum)]);
                    }
                }
                return target == 0 ? NativeStatusLists.Read(state,NativeStatusLists.ObjectList(state,executorId)) : Finish(new[] { target });
            }
        }
        var selectFriends = inner.Contains("Friends"); var selectTargets = inner.Contains("Target");
        if (allFriend) { selectFriends = true; selectTargets = false; }
        if ((selectFriends || selectTargets) && self == 0) throw new NativeRuleFaultException("Native side selection requires Self.");
        var candidates = new List<long>();
        if (selectTargets) candidates.AddRange(Is(self, "Enemy") ? Friends() : ActiveEnemies());
        else if (selectFriends) candidates.AddRange(Is(self, "Enemy") ? ActiveEnemies() : Friends());
        else if (outer == "All") { candidates.AddRange(ActiveEnemies()); candidates.AddRange(Friends()); }
        if (excludeSelf) candidates.RemoveAll(id => id == self);
        if (!random) return Finish(candidates);
        if(captureRandom!=null){captureRandom(candidates,Math.Min(take,candidates.Count));return NativeStatusLists.Read(state,NativeStatusLists.ObjectList(state,executorId));}
        if (candidates.Count == 0) return Finish(Array.Empty<long>());
        if (dice == null) throw new NotSupportedException("Random target selection needs the native wrapper callback path.");
        // Native ZLinq materializes one key per candidate even when Take(0)
        // ultimately returns nothing; callback and RNG effects still occur.
        var keyed = candidates.Select((id, index) => new { Id = id, Index = index, Key = dice.WrappedDefault() }).ToArray();
        return Finish(keyed.OrderBy(x => x.Key).ThenBy(x => x.Index).Take(Math.Min(take, candidates.Count)).Select(x => x.Id));
    }

    public static void SelectById(SnapshotBuilder state, long configId, string nativeId)
    {
        var battle = state.Entities.Values.Single(x => x.Kind == EntityKind.Battle);
        if (!battle.Fields.TryGetValue("status/" + nativeId, out var unit)) return;
        var executor = state.Entities[state.Entities[configId].Fields["executor"].AsReference()];
        NativeStatusLists.ReplaceContents(state, NativeStatusLists.ObjectList(state, executor.Id), new[] { unit.AsReference() });
    }
}
