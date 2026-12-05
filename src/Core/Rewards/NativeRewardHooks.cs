#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Rewards;
using Aura.Core.Hosting.Modules;
using UnityEngine;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Rewards
{
    internal sealed class NativeRewardHooks
    {
        private static NativeRewardHooks? current;
        private readonly RewardService world;
        private readonly ScopeCatalog scopes;
        private readonly Dictionary<BattleRewardsUI,NativeRewardSurface> windows = new Dictionary<BattleRewardsUI,NativeRewardSurface>();
        private readonly Dictionary<BattleRewardsUI,RewardOrigin> origins = new Dictionary<BattleRewardsUI,RewardOrigin>();
        private readonly Dictionary<CardChoiceUI,NativeRewardSurface> choices = new Dictionary<CardChoiceUI,NativeRewardSurface>();
        private ScopeRef? winner, eventAdventure;
        private FightManager? winningFight;
        private float eventRequestedAt;
        private static readonly FieldInfo ShowReward = typeof(FightUI).GetField("ShowReward",BindingFlags.NonPublic | BindingFlags.Instance)!;

        internal NativeRewardHooks(RewardService world,ScopeCatalog scopes) { this.world = world; this.scopes = scopes; }
        internal void Attach()
        {
            current = this;
            ModHookRegistry.AddBefore("Fight_Win.Init",Win);
            ModHookRegistry.AddBefore("FightUI.ShowBattleReward",BeforeChest);
            ModHookRegistry.AddAfter("FightUI.ShowBattleReward",AfterChest);
            ModHookRegistry.AddBefore("Commands.ShowReward",EventRequested);
            ModHookRegistry.AddAfter("BattleRewardsUI.Awake",Awake);
            ModHookRegistry.AddBefore("BattleRewardsUI.ModeSetReward",Generating);
            ModHookRegistry.AddAfter("MapManager.SetReward",Ready);
            ModHookRegistry.AddBefore("BattleRewardsUI.SetMoney",BeforeMoney);
            ModHookRegistry.AddBefore("BattleRewardsUI.RandomSetCard",BeforeCard);
            ModHookRegistry.AddBefore("BattleRewardsUI.RandomSetRelic",BeforeRelic);
            ModHookRegistry.AddBefore("BattleRewardsUI.RandomAddBless",BeforeBlessing);
            ModHookRegistry.AddAfter("BattleRewardsUI.SetMoney",Money);
            ModHookRegistry.AddAfter("BattleRewardsUI.RandomSetCard",Card);
            ModHookRegistry.AddAfter("BattleRewardsUI.RandomSetRelic",Relic);
            ModHookRegistry.AddAfter("BattleRewardsUI.RandomAddBless",Blessing);
            ModHookRegistry.AddBefore("UIBase.Close",Closing);
            ModHookRegistry.AddBefore("UIBase.CloseWithCallback",Closing);
            ModHookRegistry.AddBefore("BattleRewardsUI.OnDestroy",Leaving);
            ModHookRegistry.AddAfter("BattleRewardsUI.OnDestroy",Left);
            ModHookRegistry.AddBefore("RandomPool.DrawByWeight",Weights);
            ModHookRegistry.AddAfter("CardChoiceUI.Start",Displayed);
            ModHookRegistry.AddBefore("CardChoiceUI.Select",BeforeSelect);
            ModHookRegistry.AddAfter("CardChoiceUI.Select",AfterSelect);
            ModHookRegistry.AddAfter("CardChoiceUI.Close",ChoiceClosed);
        }
        internal void Detach()
        {
            if (ReferenceEquals(current,this)) current = null;
            foreach (var surface in windows.Values) surface.Detach();
            windows.Clear(); origins.Clear(); choices.Clear();
        }
        internal void Forget(ScopeRef scope)
        {
            foreach (var item in windows.Where(x => x.Value.Ledger.Scope.Equals(scope)).ToArray())
            {
                item.Value.Detach(); windows.Remove(item.Key); origins.Remove(item.Key);
                foreach (var choice in choices.Where(x => ReferenceEquals(x.Value,item.Value)).ToArray()) choices.Remove(choice.Key);
            }
        }
        private static void Run(Action<NativeRewardHooks> call)
        {
            var hooks = current;
            if (hooks == null) return;
            try { call(hooks); } catch (Exception e) { hooks.world.Log("event=reward.host-failed reason=" + e.GetBaseException().Message); }
        }
        private static void Win(ModHookContext c) => Run(h =>
        {
            if (!(c.Target is Fight_Win) || FightManager.Instance == null || FightManager.Instance.fightType != FightType.Win) return;
            var currentBattle = h.scopes.OfKind(ScopeKind.Battle);
            h.winner = currentBattle.Count == 1 ? currentBattle[0] : (ScopeRef?)null;
            h.winningFight = FightManager.Instance;
        });
        private FightUI? chest;
        private BattleRewardsUI? beforeChest;
        private static void BeforeChest(ModHookContext c) => Run(h =>
        {
            h.chest = null; h.beforeChest = null;
            if (!(c.Target is FightUI fight) || !(bool)ShowReward.GetValue(fight) || FightManager.Instance == null ||
                !ReferenceEquals(h.winningFight,FightManager.Instance) || fight.chest == null || !fight.chest.activeSelf ||
                FightManager.Instance.fightType == FightType.Loss) return;
            h.chest = fight; h.beforeChest = UIManager.Instance.GetUI<BattleRewardsUI>("BattleRewardsUI");
            var active = h.scopes.OfKind(ScopeKind.Battle);
            if (active.Count == 1) { h.winner = active[0]; h.winningFight = FightManager.Instance; }
        });
        private static void AfterChest(ModHookContext c) => Run(h =>
        {
            if (!ReferenceEquals(h.chest,c.Target) || c.Target == null) return;
            h.chest = null;
            var actual = UIManager.Instance.GetUI<BattleRewardsUI>("BattleRewardsUI");
            if (actual != null && !ReferenceEquals(h.beforeChest,actual) && !(bool)ShowReward.GetValue(c.Target))
                h.origins[actual] = RewardOrigin.Victory;
        });
        private static void EventRequested(ModHookContext c) => Run(h =>
        {
            var adventure = h.scopes.OfKind(ScopeKind.Adventure);
            if (adventure.Count != 1 || UIManager.Instance.GetUI<BattleRewardsUI>("BattleRewardsUI") != null) return;
            h.eventAdventure = adventure[0]; h.eventRequestedAt = Time.realtimeSinceStartup;
        });
        private static void Awake(ModHookContext c) => Run(h =>
        {
            if (!(c.Target is BattleRewardsUI w)) return;
            // The command opens asynchronously. At actual instantiation require the command or the game's
            // asynchronous ShowUI continuation, as well as the same adventure, and never reclassify a live view.
            if (h.eventAdventure.HasValue && h.scopes.IsLive(h.eventAdventure.Value) && Time.realtimeSinceStartup - h.eventRequestedAt < 30 &&
                StackContains(m => m.DeclaringType == typeof(Commands) && m.Name.Contains("ShowReward") ||
                    m.DeclaringType?.DeclaringType == typeof(UIManager) && m.DeclaringType.Name.Contains("ShowUIAsync")))
            { h.origins[w] = RewardOrigin.Event; h.eventAdventure = null; }
        });
        internal static bool StackContains(Func<MethodBase,bool> predicate) =>
            (new StackTrace().GetFrames() ?? Array.Empty<StackFrame>()).Any(f => f.GetMethod() != null && predicate(f.GetMethod()));
        private static void Generating(ModHookContext c) => Run(h =>
        {
            if (!(c.Target is BattleRewardsUI w) || h.windows.ContainsKey(w) || w.itemList == null || w.item1 == null ||
                MapManager.Instance?.ModeMapManager == null || RoleTable.Instance == null) return;
            var adventure = h.scopes.OfKind(ScopeKind.Adventure);
            if (adventure.Count != 1) return;
            var origin = h.origins.TryGetValue(w,out var found) ? found : RewardOrigin.Unattributed;
            var battle = origin == RewardOrigin.Victory && ReferenceEquals(h.winningFight,FightManager.Instance) ? h.winner : null;
            string note = EnemyManager.levelData != null && EnemyManager.levelData.TryGetValue("Note",out string value) ? value : "";
            var surface = new NativeRewardSurface(h.world,h,w,RoleTable.Instance);
            surface.Ledger = h.world.Open(surface,adventure[0],battle,Guid.NewGuid().ToString("N"),origin,MapManager.Instance.CurrentMode,note);
            h.windows.Add(w,surface);
            if (origin == RewardOrigin.Victory) { h.winner = null; h.winningFight = null; }
        });
        private static void Ready(ModHookContext c) => Run(h =>
        {
            if (c.Target is MapManager map && ReferenceEquals(map,MapManager.Instance) && map.ModeMapManager != null &&
                c.Arguments.Length == 1 && c.Arguments[0] is BattleRewardsUI w && h.windows.TryGetValue(w,out var surface))
            {
                surface.MeasureCoverage(); h.world.EntriesReady(surface.Ledger);
            }
        });
        private static void BeforeRow(ModHookContext c,RewardEntryKind kind) => Run(h =>
        {
            if (c.Target is BattleRewardsUI w && h.windows.TryGetValue(w,out var surface)) surface.BeforeGenerate(kind);
        });
        private static void BeforeMoney(ModHookContext c) => BeforeRow(c,RewardEntryKind.Money);
        private static void BeforeCard(ModHookContext c) => BeforeRow(c,RewardEntryKind.CardChoice);
        private static void BeforeRelic(ModHookContext c) => BeforeRow(c,RewardEntryKind.Relic);
        private static void BeforeBlessing(ModHookContext c) => BeforeRow(c,RewardEntryKind.Blessing);
        private static void Generated(ModHookContext c,RewardEntryKind kind) => Run(h =>
        {
            if (c.Target is BattleRewardsUI w && h.windows.TryGetValue(w,out var surface))
                surface.Generated(kind,kind == RewardEntryKind.Money && c.Arguments.Length == 1 ? (int)c.Arguments[0] : 0);
        });
        private static void Money(ModHookContext c) => Generated(c,RewardEntryKind.Money);
        private static void Card(ModHookContext c) => Generated(c,RewardEntryKind.CardChoice);
        private static void Relic(ModHookContext c) => Generated(c,RewardEntryKind.Relic);
        private static void Blessing(ModHookContext c) => Generated(c,RewardEntryKind.Blessing);
        private static void Leaving(ModHookContext c) => Run(h =>
        {
            if (c.Target is BattleRewardsUI w && h.windows.TryGetValue(w,out var surface)) surface.Settlement(false);
        });
        private static void Closing(ModHookContext c) => Run(h =>
        {
            if (c.Target is BattleRewardsUI w && h.windows.TryGetValue(w,out var surface)) surface.Ledger.Closing = true;
        });
        private static void Left(ModHookContext c) => Run(h =>
        {
            if (c.Target is BattleRewardsUI w && h.windows.TryGetValue(w,out var surface))
            { surface.Settlement(true); h.world.End(surface.Ledger); }
            if (c.Target is BattleRewardsUI destroyed) h.origins.Remove(destroyed);
        });
        internal void BindChoice(CardChoiceUI choice,NativeRewardSurface surface) { choices[choice] = surface; }
        private static void Weights(ModHookContext c) => Run(h =>
        {
            if (!(c.Target is RandomPool pool) || c.Arguments.Length != 2 || !(c.Arguments[0] is int n) || n != 3 ||
                !(c.Arguments[1] is List<(Dictionary<string,string> data,float weight)> table)) return;
            // Matching the exact immediate business caller excludes the shop, relic pools and reentrant third-party draws.
            var surface = h.choices.Values.FirstOrDefault(s => s.IsOwnDraw(pool));
            if (surface != null) surface.Weights(table);
        });
        private static void Displayed(ModHookContext c) => Run(h =>
        {
            if (c.Target is CardChoiceUI w && h.choices.TryGetValue(w,out var surface)) surface.Displayed(w);
        });
        private static void BeforeSelect(ModHookContext c) => Run(h =>
        {
            if (c.Target is CardChoiceUI w && h.choices.TryGetValue(w,out var s) && c.Arguments.Length == 2 && c.Arguments[1] is DataConfig card)
                s.BeforeSelect(c.Arguments[0] as GameObject,card);
        });
        private static void AfterSelect(ModHookContext c) => Run(h =>
        {
            if (c.Target is CardChoiceUI w && h.choices.TryGetValue(w,out var s) && c.Arguments.Length == 2 && c.Arguments[1] is DataConfig card)
                s.AfterSelect(c.Arguments[0] as GameObject,card);
        });
        private static void ChoiceClosed(ModHookContext c) => Run(h =>
        {
            if (c.Target is CardChoiceUI w && h.choices.TryGetValue(w,out var s))
            { h.choices.Remove(w); s.ChoiceClosed(); }
        });
    }
}
