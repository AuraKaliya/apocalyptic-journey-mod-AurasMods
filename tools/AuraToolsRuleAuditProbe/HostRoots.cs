using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace AuraToolsRuleAuditProbe;

internal static class HostRoots
{
    // Entry-point obligations, not a claim that every row in a candidate table
    // is reachable in ordinary mode. Dynamic membership remains U in the audit.
    internal static JArray Capture(Queue<MethodBase> queue, Func<MethodBase, string> key)
    {
        var result = new JArray();
        void Add(string id, string need, string typeName, string methodName, string[] candidates)
        {
            var type = typeof(GameApp).Assembly.GetType(typeName, true)!;
            var method = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
                .Single(m => m.Name == "$Rougamo_" + methodName);
            queue.Enqueue(method);
            result.Add(new JObject { ["key"] = "root:" + id, ["need"] = need, ["method"] = key(method),
                ["candidateTables"] = new JArray(candidates), ["membershipResolved"] = false,
                ["reason"] = "ordinary-adventure required host operation; table candidates are conservative, not proven reachability" });
        }
        Add("combat/card-legality", "C", "CommonCardItem", "TryUse", new[] { "Card", "EnchTag", "Buff" });
        Add("combat/card-use", "C", "CommonCardItem", "TrueUse", new[] { "Card", "EnchTag", "Buff" });
        Add("combat/skill-legality", "C", "SkillItem", "TryUse", new[] { "Career", "Partner", "Card", "PartnerCard" });
        Add("combat/skill-use", "C", "SkillItem", "TrueUse", new[] { "Career", "Partner", "Card", "PartnerCard" });
        Add("combat/start", "C", "Fight_Start", "Init", new[] { "Enemy", "EnemyCard", "Level", "Hard", "Bless", "Relic", "Buff" });
        Add("combat/turn-end", "C", "FightManager", "TurnEnd", new[] { "Enemy", "EnemyCard", "Buff", "Relic", "Bless" });
        Add("combat/draw", "C", "FightCardManager", "DrawCard", new[] { "Card", "EnchTag", "Buff" });
        Add("combat/refill", "C", "FightCardManager", "RandomIndex", new[] { "Card", "Buff", "Relic" });
        Add("combat/settlement", "C", "Fight_Win", "WinLogic", new[] { "Card", "Relic", "Bless", "Career" });
        Add("adventure/role", "A", "Witch.NormalMapManager", "InitRoleTable", new[] { "Career", "Partner", "DesList", "Hard", "CardPack", "Card" });
        Add("adventure/map", "A", "Witch.NormalMapManager", "GeneratrMap", new[] { "Map", "Event", "Level", "Enemy", "Hard" });
        Add("adventure/next-map", "A", "Witch.NormalMapManager", "RandomGenerate", new[] { "Map", "Event", "Level", "Enemy", "Hard" });
        Add("adventure/map-entry", "A", "Witch.NormalMapManager", "MapItemInit", new[] { "Map", "Event", "Dialogue" });
        Add("adventure/reward", "A", "Witch.NormalMapManager", "SetReward", new[] { "Relic", "Card", "CardPack", "EnchTag", "Food", "Item", "Coin" });
        Add("adventure/reward-reroll", "A", "Witch.NormalMapManager", "RandomSetReward", new[] { "Relic", "Card", "CardPack" });
        Add("adventure/terminal", "A", "Witch.NormalMapManager", "WinTheGame", new[] { "Event", "Dialogue", "Achievement", "Task" });
        // All roots conservatively depend on the remaining catalogue until
        // registrations, global listeners and external-choice effects are resolved.
        result.Add(new JObject { ["key"] = "root:adventure/global-and-external-effects", ["need"] = "A",
            ["candidateTables"] = new JArray("*"), ["membershipResolved"] = false,
            ["reason"] = "global listeners, difficulty selection, shops and outside player choices require explicit discovery; no table is excluded by name" });
        return result;
    }
}
