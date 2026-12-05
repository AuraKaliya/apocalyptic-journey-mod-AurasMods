using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Cards;
using Witch.UI;
using Witch.UI.Window;
namespace Aura.Core.Combat.Careers;

internal sealed class CareerPileReplacement
{
    private sealed class Entry
    {
        internal string Physical="";internal DataConfig Original=null!,Replacement=null!;
    }
    private readonly Dictionary<string,Entry> replacements=new(StringComparer.Ordinal);
    private NativeCombatCards? physical;
    private ObservableCollection<DataConfig>? draw,discard;
    private IStatusManager? owner;
    private bool rewriting,dirty;
    private static string Value(IDictionary<string,string> d,string key)=>d.TryGetValue(key,out var value)?value:"";
    internal bool ReplaceBattleCards(NativeCombatCards native,OwnerRef player,ScriptExecutor self,string definition)
    {
        if (!NativeCareerStatusImage.CanAct(self.Self)) return false;
        var manager = FightCardManager.Instance;
        var ui = UIManager.Instance?.GetUI<FightUI>("FightUI");
        if (manager == null || ui == null) return false;
        var sources=native.OriginalBattleCards(player);
        var prepared = new Dictionary<string,Entry>(StringComparer.Ordinal);
        foreach (var slot in sources)
        {
            var original=slot.Value;
            if (Value(original.data, "Id") == definition) continue;
            var replacement = new DataConfig(definition, DataType.Card);
            replacement.scriptExecutor.Self = self.Self;
            replacement.scriptExecutor.RunScript("InitScript");
            if (string.IsNullOrWhiteSpace(Value(replacement.Vars,"BaseScript")))
                throw new InvalidOperationException("The replacement card failed its native initialization.");
            prepared.Add(slot.Key,new Entry{Physical=slot.Key,Original=original,Replacement=replacement});
        }
        var lists = new IList<DataConfig>[] { manager.cardList, manager.usedCardList, manager.FightcardList, manager.tempList, manager.nascentList };
        var backups = lists.Select(list => list.ToArray()).ToArray();
        var queueBefore = ui.createCardQueue.ToArray();
        var handBefore = FightUI.cardItemList.Where(card => card != null).Select(card => new HandBackup(card)).ToArray();
        Reset();
        owner = self.Self;physical=native;dirty=true;
        foreach (var pair in prepared) replacements.Add(pair.Key, pair.Value);
        try { Normalize(); return true; }
        catch
        {
            Reset();
            foreach (var replacement in prepared.Values) manager.CardTags.Remove(replacement.Replacement);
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

    internal void Invalidate(){if(!rewriting)dirty=true;}
    internal void Tick() { if(dirty)Normalize(); }
    internal void Normalize()
    {
        if (rewriting || replacements.Count == 0 || physical==null || !NativeCareerStatusImage.CanAct(owner)) return;
        var manager = FightCardManager.Instance;
        var ui = UIManager.Instance?.GetUI<FightUI>("FightUI");
        if (manager == null || ui == null) return;
        rewriting = true; dirty=false;
        try
        {
            Observe(manager.cardList, ref draw);
            Observe(manager.usedCardList, ref discard);
            Rewrite(manager.cardList,0); Rewrite(manager.usedCardList,1); Rewrite(manager.FightcardList,2);
            Rewrite(manager.tempList,3); Rewrite(manager.nascentList,4);
            var queue=ui.createCardQueue.Select(data=>{
                string id=physical.QueuedRecordId(data);var next=Find(data,id);
                if(next==null)return data;
                physical.RememberRecordQueue(id,next.Replacement);return next.Replacement;
            }).ToArray();
            ui.createCardQueue.Clear();
            foreach (var config in queue) ui.createCardQueue.Enqueue(config);
            foreach (var card in FightUI.cardItemList.ToArray())
            {
                if (card == null || card.hasUse) continue;
                var next=Find(card.dataConfig,physical.KnownControl(card));
                if (next!=null)
                {
                    // Native Init does not clear an old enchantment on same-type transforms.
                    card.enchScriptExecutor = null;
                    physical.ReplaceRecordControl(card,next.Physical,next.Replacement);
                }
            }
            foreach (var next in replacements.Values) manager.CardTagCheck(next.Replacement);
            ui.NeedUpdateCardMsg = true;
        }
        finally { rewriting = false; }
    }

    internal void Reset()
    {
        if (draw != null) draw.CollectionChanged -= OnCollectionChanged;
        if (discard != null) discard.CollectionChanged -= OnCollectionChanged;
        draw = null; discard = null; owner = null;physical=null; replacements.Clear(); dirty=false;
    }

    private void Observe(ObservableCollection<DataConfig> current, ref ObservableCollection<DataConfig>? previous)
    {
        if (ReferenceEquals(current, previous)) return;
        if (previous != null) previous.CollectionChanged -= OnCollectionChanged;
        previous = current;
        current.CollectionChanged += OnCollectionChanged;
    }
    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (rewriting) return;
        dirty = true;
    }
    private Entry? Find(DataConfig data,string? id)=>id!=null&&replacements.TryGetValue(id,out var slot)&&ReferenceEquals(slot.Original,data)?slot:null;
    private void Rewrite(IList<DataConfig> cards,int pile)
    {
        var consumed=new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < cards.Count; i++)
        {
            var data=cards[i];string? id=physical!.RecordPileId(pile,i);
            var next=Find(data,id);
            // These two auxiliary native arrays expose only occurrence order. Keep separate replacement objects for repeated references.
            if(pile>=3)next=replacements.Values.FirstOrDefault(x=>ReferenceEquals(x.Original,data)&&!consumed.Contains(x.Physical));
            if(next==null)continue;
            consumed.Add(next.Physical);
            physical.ReplaceRecordSlot(cards,pile,i,next.Physical,next.Replacement);
        }
    }

    private sealed class HandBackup
    {
        public HandBackup(CardItem card) { Root = card.gameObject; Config = card.dataConfig; }
        public UnityEngine.GameObject Root { get; }
        public DataConfig Config { get; }
    }
}
