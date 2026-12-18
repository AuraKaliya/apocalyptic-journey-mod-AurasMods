#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Rewards;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI;
using Witch.UI.Window;
using Object = UnityEngine.Object;

namespace Aura.Core.Rewards
{
    internal sealed partial class NativeRewardSurface
    {
        private static readonly FieldInfo CardData = Field(typeof(CardChoiceItem),"dataConfig");
        private static readonly FieldInfo CanClick = Field(typeof(CardChoiceItem),"canClick");
        private static readonly FieldInfo Selected = Field(typeof(CardChoiceUI),"isSelected");
        private static readonly FieldInfo[] NativeSlots = Enumerable.Range(1,3).Select(n => Field(typeof(CardChoiceUI),"Item" + n)).ToArray();
        private static FieldInfo Field(Type type,string name) => type.GetField(name,BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingFieldException(type.FullName,name);
        private sealed class Candidate
        {
            internal readonly GameObject View;
            internal readonly CardChoiceItem Item;
            internal readonly Button Button;
            internal readonly DataConfig Data;
            internal readonly Button.ButtonClickedEvent NativeClick;
            internal string Id => Data.data["Id"];
            internal Candidate(GameObject view)
            {
                View = view; Item = view.GetComponent<CardChoiceItem>(); Button = view.GetComponent<Button>();
                Data = (DataConfig)CardData.GetValue(Item); NativeClick = Button.onClick;
                if (Data == null || !Data.data.ContainsKey("Id")) throw new InvalidOperationException("CardChoiceItem lacks its bound card instance.");
            }
        }
        private CardChoiceUI? choice;
        private RewardRow? active;
        private Candidate[] visible = Array.Empty<Candidate>();
        private RandomPool? refreshPool;
        private bool firstDrawSeen;
        private bool frozenDrawUnavailable;
        private DataConfig? observed;
        private GameObject? observedView;
        private int beforeCount;
        private RewardGrantRecord? observedGrant;
        private Button? refreshButton;
        private TMP_Text? refreshText;

        private static List<Dictionary<string,string>> Eligible(RewardRow row)
        {
            var game = Singleton<GameConfigManager>.Instance;
            // A provider's explicit offer keeps the player's pack admission at publication.
            // Instantiation and the definition's current validity are still checked at use.
            List<Dictionary<string,string>> Rows(IEnumerable<string> ids)=>
                ids.Select(id=>game.AllowedRow(DataType.Card,id)).OfType<Dictionary<string,string>>().ToList();
            var candidates=row.FrozenPoolCards!=null ? Rows(row.FrozenPoolCards) :
                game.CardPackCheck(row.Pool?.Cards.Count>0 ? Rows(row.Pool.Cards.Select(c=>c.NativeId)) : game.AllowedRows(DataType.Card));
            return candidates.Where(card =>
                card.TryGetValue("Id",out string id) &&
                card.TryGetValue("Type",out string type) && type != "诅咒" && card.TryGetValue("Rarity",out string rarity) &&
                (rarity == "1" || rarity == "2" || rarity == "3" || rarity == "4") &&
                !Singleton<GameRuntimeData>.Instance.IsLocked(id) && game.DataConfigCache.TryGetValue(id,out var prototype) &&
                prototype.Type == DataType.Card).ToList();
        }
        public IReadOnlyList<WeightedRewardCard> ReadEligible(RewardRow row) => Eligible(row).Select(card =>
            new WeightedRewardCard(card["Id"],card["Rarity"] == "1" ? 8 : card["Rarity"] == "2" ? 5 : card["Rarity"] == "3" ? 2 : 1)).ToArray();
        internal bool IsOwnDraw(RandomPool pool)
        {
            if (choice == null || active == null || Ledger.Closing || active.State != RewardEntryState.Choosing) return false;
            if (refreshPool != null) return ReferenceEquals(pool,refreshPool);
            if (firstDrawSeen || !ReferenceEquals(UIManager.Instance.GetUI<CardChoiceUI>("CardChoiceUI"),choice)) return false;
            bool rarity = false;
            foreach (var f in new StackTrace().GetFrames() ?? Array.Empty<StackFrame>())
            {
                var method = f.GetMethod();
                if (method == null) continue;
                if (method.DeclaringType == typeof(RandomPool))
                { if (method.Name.Contains("DrawByRarity")) rarity = true; continue; }
                if (rarity) return method.DeclaringType == typeof(CardChoiceUI) && method.Name.EndsWith("Start",StringComparison.Ordinal);
            }
            return false;
        }
        internal void Weights(List<(Dictionary<string,string> data,float weight)> native)
        {
            if (active == null) return;
            if (refreshPool == null) firstDrawSeen = true;
            var game=Singleton<GameConfigManager>.Instance;
            var cache = game.DataConfigCache;
            var dlc=game.Dlc;
            var valid = active.FrozenPoolCards!=null ? Eligible(active).Select(card=>(data:card,weight:1f)).ToArray() :
                native.Where(x => x.data.TryGetValue("Id",out string id) && HostContentAccess.Allows(dlc,id,x.data) && cache.TryGetValue(id,out var value) && value.Type == DataType.Card)
                    .GroupBy(x => x.data["Id"],StringComparer.Ordinal).Select(g => g.First()).ToArray();
            var rowsById = valid.ToDictionary(x => x.data["Id"],x => x.data,StringComparer.Ordinal);
            var weights = world.DrawWeights(Ledger,active,valid.Select(x => new WeightedRewardCard(x.data["Id"],x.weight)).ToArray(),refreshPool != null);
            frozenDrawUnavailable = active.FrozenPoolCards != null && weights.Count == 0;
            if (weights.Count == 0) return; // A native animation may still build placeholders. Displayed rejects them before input.
            var approved = weights.Select(x => (rowsById[x.NativeId],x.Weight)).ToArray();
            native.Clear(); native.AddRange(approved);
            Diag.For(world.Log, "reward.weights")?.Write(
                ("scope", Ledger.Scope.InstanceId), ("entry", active.Id), ("native", valid.Length),
                ("effective", approved.Length), ("refresh", refreshPool != null));
        }
        internal void Displayed(CardChoiceUI source)
        {
            if (choice == null || !ReferenceEquals(choice,source) || active == null || visible.Length != 0) return;
            var slots = NativeSlots.Select(field => new Candidate((GameObject)field.GetValue(source))).ToArray();
            visible = slots;
            if(active.FrozenPoolCards!=null && (frozenDrawUnavailable || !FrozenSlotsAvailable(active,slots)))
            {
                active.LastDrawFailure="原奖励候选已失效。";
                foreach(var slot in slots)slot.Button.interactable=false;
                Notice("原奖励候选已失效，本次选牌机会已消耗。");
                Abandon(active);
                return;
            }
            AttachCandidateClicks(active,slots);
            if(VictoryMode==null)world.OfferReroll(Ledger,active);
            world.ChoiceBound(Ledger,active,slots.Select(c => c.Id).ToArray());
            if (!active.ToolOffer && active.Refreshes > 0) ShowRefresh(source,active);
        }
        private static bool FrozenSlotsAvailable(RewardRow row,IEnumerable<Candidate> slots)
        {
            var live=Eligible(row).Select(card=>card["Id"]).ToHashSet(StringComparer.Ordinal);
            return slots.All(slot=>live.Contains(slot.Id));
        }
        private void ShowRefresh(CardChoiceUI source,RewardRow row)
        {
            var view = new GameObject("Aura.Reward.Refresh",typeof(RectTransform),typeof(Image),typeof(Button));
            var rect = (RectTransform)view.transform;
            rect.SetParent(source.transform,false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1,1);
            rect.sizeDelta = new Vector2(182,46); rect.anchoredPosition = new Vector2(-32,-30);
            var image = view.GetComponent<Image>(); image.color = new Color(.13f,.12f,.18f,.96f);
            refreshButton = view.GetComponent<Button>(); refreshButton.targetGraphic = image;
            var label = new GameObject("Text",typeof(RectTransform),typeof(TextMeshProUGUI));
            var fill = (RectTransform)label.transform; fill.SetParent(rect,false);
            fill.anchorMin = Vector2.zero; fill.anchorMax = Vector2.one; fill.offsetMin = fill.offsetMax = Vector2.zero;
            refreshText = label.GetComponent<TextMeshProUGUI>(); refreshText.raycastTarget = false;
            var existing = source.transform.Find("Content/Item1")?.GetComponentInChildren<TMP_Text>(true);
            if (existing != null) refreshText.font = existing.font;
            refreshText.fontSize = 22; refreshText.alignment = TextAlignmentOptions.Center;
            RefreshLabel(row);
            refreshButton.onClick.AddListener(() => { if (!Ledger.Closing && ReferenceEquals(active,row)) world.NativeRefresh(Ledger,row); });
        }
        private void RefreshLabel(RewardRow row)
        {
            if (refreshButton != null) refreshButton.interactable = row.Refreshes > 0;
            if (refreshText != null) refreshText.text = "刷新 / Refresh  " + row.Refreshes;
        }
        private void AttachCandidateClicks(RewardRow row,Candidate[] slots)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                int slot = i;
                var binding = slots[i];
                var guarded = new Button.ButtonClickedEvent();
                guarded.AddListener(() =>
                {
                    if (Ledger.Closing || !ReferenceEquals(active,row) || row.State != RewardEntryState.Choosing ||
                        visible.Length <= slot || !ReferenceEquals(visible[slot],binding) || !(bool)CanClick.GetValue(binding.Item)) return;
                    if (receiver.UnCardList.Count >= receiver.MaxAlCardCount)
                    {
                        binding.NativeClick.Invoke(); // opens the original inventory-management modal
                        Diag.For(world.Log, "reward.capacity")?.Write(
                            ("scope", Ledger.Scope.InstanceId), ("entry", row.Id), ("count", receiver.UnCardList.Count),
                            ("max", receiver.MaxAlCardCount));
                        return;
                    }
                    world.NativeClick(Ledger,new RewardClaim(row.Id,new Revision(row.Version),slot,binding.Id));
                });
                binding.Button.onClick = guarded;
            }
        }
        private Result<Unit> CheckCandidate(RewardRow row,RewardClaim claim)
        {
            if (choice == null || !ReferenceEquals(active,row) || visible.Length <= claim.Slot || claim.Slot < 0 ||
                visible[claim.Slot].Id != claim.NativeId || !ReferenceEquals(CardData.GetValue(visible[claim.Slot].Item),visible[claim.Slot].Data) ||
                !(bool)CanClick.GetValue(visible[claim.Slot].Item) || (bool)Selected.GetValue(choice))
                return RewardRules.Reject(CoreErrorCode.StaleRevision,"The concrete card slot is no longer selectable.");
            if (receiver.UnCardList.Count >= receiver.MaxAlCardCount)
                return RewardRules.Reject(CoreErrorCode.Conflict,"未装备卡已满，请先整理卡牌。");
            if(row.FrozenPoolCards!=null&&!FrozenSlotsAvailable(row,new[]{visible[claim.Slot]}))
                return RewardRules.Reject(CoreErrorCode.SourceUnavailable,"原奖励候选已失效。");
            return RewardRules.Ok();
        }
        private void SelectCard(RewardRow row,RewardClaim claim)
        {
            var binding = visible[claim.Slot];
            int before = receiver.UnCardList.Count(x => ReferenceEquals(x,binding.Data));
            binding.NativeClick.Invoke();
            if (receiver.UnCardList.Count(x => ReferenceEquals(x,binding.Data)) != before+1)
                throw new InvalidOperationException("The native selection did not add the exact chosen card.");
            Diag.For(world.Log, "reward.card-written")?.Write(
                ("scope", Ledger.Scope.InstanceId), ("entry", row.Id), ("native", binding.Id),
                ("instance", binding.Data.InstanceID), ("count", receiver.UnCardList.Count));
        }
        internal void BeforeSelect(GameObject? view,DataConfig data)
        {
            observed = null; observedView = null; observedGrant = null;
            if (choice == null || active == null || active.State != RewardEntryState.Choosing || (bool)Selected.GetValue(choice) ||
                !visible.Any(s => ReferenceEquals(s.View,view) && ReferenceEquals(s.Data,data))) return;
            observed = data; observedView = view; beforeCount = receiver.UnCardList.Count(x => ReferenceEquals(x,data));
            if (Ledger.InFlight == null)
            {
                int slot=Array.FindIndex(visible,c=>ReferenceEquals(c.View,view)&&ReferenceEquals(c.Data,data));
                var op=new OperationId(RewardGrantJournal.Key("native-selection",Ledger.Scope.InstanceId,active.Id,active.Version.ToString(),data.InstanceID));
                active.GrantOperation=op;
                observedGrant=world.BeginGrant(Ledger,active.Id,"Game","CardChoiceUI",op,
                    Describe(active,new RewardClaim(active.Id,new Revision(active.Version),slot,data.data["Id"])));
            }
        }
        internal void AfterSelect(GameObject? view,DataConfig data)
        {
            if (active != null && ReferenceEquals(observed,data) && ReferenceEquals(observedView,view) &&
                receiver.UnCardList.Count(x => ReferenceEquals(x,data)) == beforeCount + 1)
            {
                try { world.CompleteGrant(Ledger,observedGrant); }
                finally { world.ObserveNativeSelect(Ledger,active,data.data["Id"]); }
            }
            observed = null; observedView = null; observedGrant=null;
        }
        public Result<string[]> Refresh(RewardRow row)
        {
            if (choice == null || !ReferenceEquals(active,row) || visible.Length != 3)
                return Result<string[]>.Failure(CoreErrorCode.ScopeClosed,"Card selection has closed.");
            var prepared = new List<Candidate>();
            var staged = new List<GameObject>();
            try
            {
                var available = Eligible(row);
                if (available.Count == 0) throw new InvalidOperationException("The refreshed pool has no eligible cards.");
                refreshPool = new RandomPool(available,MapManager.Instance.NowDice);
                var selected = refreshPool.DrawByRarity(3);
                if (selected.Count != 3) throw new InvalidOperationException("Native draw did not fill all three slots.");
                for (int i = 0; i < selected.Count; i++)
                {
                    var fresh = Object.Instantiate(visible[i].View,visible[i].View.transform.parent);
                    staged.Add(fresh); fresh.SetActive(false);
                    fresh.GetComponent<Button>().onClick = new Button.ButtonClickedEvent();
                    fresh.GetComponent<CardChoiceItem>().Initialize(choice,selected[i]["Id"]);
                    prepared.Add(new Candidate(fresh));
                }
                var next = prepared.ToArray();
                if(row.FrozenPoolCards!=null&&(frozenDrawUnavailable||!FrozenSlotsAvailable(row,next)))
                    throw new InvalidOperationException("原奖励候选已失效。");
                AttachCandidateClicks(row,next);
                for (int i = 0; i < next.Length; i++)
                {
                    var fresh = next[i];
                    fresh.View.transform.SetSiblingIndex(visible[i].View.transform.GetSiblingIndex());
                    fresh.View.name = "Item" + (i+1);
                    fresh.View.SetActive(true); fresh.Item.FadeIn(0);
                }
                for (int i = 0; i < next.Length; i++) NativeSlots[i].SetValue(choice,next[i].View);
                var old = visible; visible = next;
                foreach (var previous in old)
                {
                    previous.Button.onClick.RemoveAllListeners(); previous.NativeClick.RemoveAllListeners();
                    previous.View.name = "RetiredRewardCard"; previous.View.SetActive(false); Object.Destroy(previous.View);
                }
                return Result<string[]>.Success(next.Select(c => c.Id).ToArray());
            }
            catch (Exception e)
            {
                foreach (var view in staged) if (view != null) { view.SetActive(false); Object.Destroy(view); }
                Notice(row.ToolOffer?"刷新失败，已保留原候选和刷新次数。":"刷新失败，本次次数已消耗。");
                return Result<string[]>.Failure(CoreErrorCode.InvalidInput,e.GetBaseException().Message);
            }
            finally { refreshPool = null; RefreshLabel(row); }
        }
        public void Abandon(RewardRow row)
        {
            if (choice == null || !ReferenceEquals(active,row)) throw new InvalidOperationException("Card selection has closed.");
            choice.Close(); // host returns to the existing reward window and does not restore the spent opportunity
        }
        internal void ChoiceClosed()
        {
            if (active != null) world.ChoiceClosed(Ledger,active);
            ReleaseChoice();
        }
        private void ReleaseChoice(bool transferToNative = false)
        {
            frozenDrawUnavailable=false;
            foreach (var c in visible.Where(s => s.View != null))
            {
                c.Button.onClick.RemoveAllListeners();
                if (transferToNative) c.Button.onClick = c.NativeClick; else c.NativeClick.RemoveAllListeners();
            }
            if (refreshButton != null) { refreshButton.onClick.RemoveAllListeners(); Object.Destroy(refreshButton.gameObject); }
            refreshButton = null; refreshText = null;
            visible = Array.Empty<Candidate>(); active = null; choice = null; firstDrawSeen = false; refreshPool = null;
        }
    }
}
