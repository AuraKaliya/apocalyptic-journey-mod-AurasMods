using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using Terrias.Dll.Infrastructure;
using Witch.UI;
using Witch.UI.Window;

namespace Terrias.Dll.GameApi;

/// <summary>Replaces combat instances, never the native adventure card objects.</summary>
public static class MasqueradeBattleDeckApi
{
    private static readonly Dictionary<string, DataConfig> replacements = new(StringComparer.Ordinal);
    private static ObservableCollection<DataConfig>? draw;
    private static ObservableCollection<DataConfig>? discard;
    private static IStatusManager? owner;
    private static bool rewriting;
    private static int generation;
    public static Action<CardItem>? CardTransformed { private get; set; }

    public static int AvailableSlots()
    {
        var ui = UIManager.Instance?.GetUI<FightUI>("FightUI");
        if (ui == null) return 0;
        return Math.Max(0, ui.CardTopCount - (FightUI.cardItemList?.Count ?? 0) - (ui.createCardQueue?.Count ?? 0));
    }

    public static bool GrantStaff(ScriptExecutor self) => AvailableSlots() > 0
        ? CardApi.AddCardToHand(self, MasqueradeIds.Staff)
        : CardApi.AddCardToDiscardPile(self, MasqueradeIds.Staff);

    public static bool ReplaceBattleCards(ScriptExecutor self)
    {
        if (!MasqueradeStatusApi.CanAct(self.Self)) return false;
        var manager = FightCardManager.Instance;
        var ui = UIManager.Instance?.GetUI<FightUI>("FightUI");
        if (manager == null || ui == null) return false;
        var sources = manager.cardList.Concat(manager.usedCardList).Concat(manager.FightcardList)
            .Concat(manager.tempList).Concat(manager.nascentList)
            .Concat(FightUI.cardItemList.Concat(FightUI.WaitCard).Where(card => card != null).Select(card => card.dataConfig))
            .Concat(ui.createCardQueue).Where(config => config != null)
            .GroupBy(config => config.InstanceID, StringComparer.Ordinal).Select(group => group.First()).ToArray();
        var prepared = new Dictionary<string, DataConfig>(StringComparer.Ordinal);
        foreach (var original in sources)
        {
            if (DictionaryUtil.Get(original.data, "Id") == MasqueradeIds.Staff) continue;
            var replacement = new DataConfig(MasqueradeIds.Staff, DataType.Card);
            replacement.scriptExecutor.Self = self.Self;
            replacement.scriptExecutor.RunScript("InitScript");
            if (DictionaryUtil.Get(replacement.Vars, "BaseScript") != "AttackCardItem")
                throw new InvalidOperationException("Staff card did not initialize as an attack.");
            prepared.Add(original.InstanceID, replacement);
        }
        var lists = new IList<DataConfig>[] { manager.cardList, manager.usedCardList, manager.FightcardList, manager.tempList, manager.nascentList };
        var backups = lists.Select(list => list.ToArray()).ToArray();
        var queueBefore = ui.createCardQueue.ToArray();
        var handBefore = FightUI.cardItemList.Where(card => card != null).Select(card => new HandBackup(card)).ToArray();
        Reset();
        owner = self.Self;
        foreach (var pair in prepared) replacements.Add(pair.Key, pair.Value);
        try { Normalize(); return true; }
        catch
        {
            Reset();
            foreach (var replacement in prepared.Values) manager.CardTags.Remove(replacement);
            for (var i = 0; i < lists.Length; i++)
            {
                lists[i].Clear();
                foreach (var original in backups[i]) lists[i].Add(original);
            }
            ui.createCardQueue.Clear();
            foreach (var original in queueBefore) ui.createCardQueue.Enqueue(original);
            foreach (var entry in handBefore)
            {
                var current = FightUI.cardItemList.FirstOrDefault(card => card != null && card.gameObject == entry.Root);
                if (current != null && !ReferenceEquals(current.dataConfig, entry.Config))
                    current.TransformToConfiguredType(entry.Config);
            }
            throw;
        }
    }

    public static void FillHand(ScriptExecutor self)
    {
        Normalize();
        var available = AvailableSlots();
        if (available > 0 && MasqueradeStatusApi.CanAct(self.Self))
            CombatCardApi.TryDrawPlayerCards(self, available, "Masquerade.Unity");
    }

    public static void Normalize()
    {
        if (rewriting || replacements.Count == 0 || !MasqueradeStatusApi.CanAct(owner)) return;
        var manager = FightCardManager.Instance;
        var ui = UIManager.Instance?.GetUI<FightUI>("FightUI");
        if (manager == null || ui == null) return;
        rewriting = true;
        try
        {
            Observe(manager.cardList, ref draw);
            Observe(manager.usedCardList, ref discard);
            Rewrite(manager.cardList); Rewrite(manager.usedCardList); Rewrite(manager.FightcardList);
            Rewrite(manager.tempList); Rewrite(manager.nascentList);
            var queue = ui.createCardQueue.Select(Replace).ToArray();
            ui.createCardQueue.Clear();
            foreach (var config in queue) ui.createCardQueue.Enqueue(config);
            foreach (var card in FightUI.cardItemList.ToArray())
            {
                if (card == null || card.hasUse) continue;
                var next = Replace(card.dataConfig);
                if (!ReferenceEquals(next, card.dataConfig))
                {
                    // Native Init does not clear an old enchantment on same-type transforms.
                    card.enchScriptExecutor = null;
                    var transformed = card.TransformToConfiguredType(next);
                    CardTransformed?.Invoke(transformed);
                }
            }
            foreach (var next in replacements.Values) manager.CardTagCheck(next);
            ui.NeedUpdateCardMsg = true;
        }
        finally { rewriting = false; }
    }

    public static void Reset()
    {
        if (draw != null) draw.CollectionChanged -= OnCollectionChanged;
        if (discard != null) discard.CollectionChanged -= OnCollectionChanged;
        draw = null; discard = null; owner = null; replacements.Clear(); generation++;
    }

    private static void Observe(ObservableCollection<DataConfig> current, ref ObservableCollection<DataConfig>? previous)
    {
        if (ReferenceEquals(current, previous)) return;
        if (previous != null) previous.CollectionChanged -= OnCollectionChanged;
        previous = current;
        current.CollectionChanged += OnCollectionChanged;
    }
    private static void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (rewriting) return;
        var token = generation;
        // ObservableCollection must not be rewritten inside its change notification.
        TerriasFrameDispatcher.RunOnceNextFrame("Masquerade.Deck." + token, () => { if (token == generation) Normalize(); });
    }
    private static DataConfig Replace(DataConfig value) => replacements.TryGetValue(value.InstanceID, out var replacement) ? replacement : value;
    private static void Rewrite(IList<DataConfig> cards)
    {
        for (var i = 0; i < cards.Count; i++)
        {
            var next = Replace(cards[i]);
            if (!ReferenceEquals(next, cards[i])) cards[i] = next;
        }
    }

    private sealed class HandBackup
    {
        public HandBackup(CardItem card) { Root = card.gameObject; Config = card.dataConfig; }
        public UnityEngine.GameObject Root { get; }
        public DataConfig Config { get; }
    }
}
