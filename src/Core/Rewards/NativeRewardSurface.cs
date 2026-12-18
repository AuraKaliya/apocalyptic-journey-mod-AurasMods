#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Rewards;
using Data.Save;
using Loxodon.Framework.Obfuscation;
using Michsky.MUIP;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using Witch;
using Witch.UI;
using Witch.UI.Window;
using UIManager = Witch.UI.UIManager;
using Object = UnityEngine.Object;

namespace Aura.Core.Rewards
{
    internal sealed partial class NativeRewardSurface : IRewardSurface
    {
        private sealed class NativeRow
        {
            internal readonly RewardRow Row;
            internal readonly GameObject View;
            internal readonly ButtonManager Button;
            internal readonly DataConfig? Relic;
            internal readonly UnityEvent Original;
            internal readonly bool Generated;
            internal NativeRow(RewardRow row,GameObject view,DataConfig? relic,bool generated)
            {
                Row = row; View = view; Button = view.GetComponent<ButtonManager>();
                if (Button == null) throw new InvalidOperationException("Reward button component is missing.");
                Original = Button.onClick; Relic = relic; Generated = generated;
                row.NativeInstanceId=relic?.InstanceID;
                if (row.Item.Kind==RewardEntryKind.Money &&
                    int.TryParse(view.transform.Find("Normal/texts/description")?.GetComponent<TMP_Text>()?.text,out int display)) row.DisplayedMoney=display;
            }
        }
        private static readonly FieldInfo MoneyField = typeof(BattleRewardsUI).GetField("Money",BindingFlags.Instance | BindingFlags.NonPublic)!;
        private readonly RewardService world;
        private readonly NativeRewardHooks hooks;
        private readonly BattleRewardsUI window;
        private readonly RoleTable receiver;
        private readonly Dictionary<RewardRow,NativeRow> rows = new Dictionary<RewardRow,NativeRow>();
        private readonly Dictionary<RewardEntryKind,Stack<HashSet<int>>> wasPresent = new Dictionary<RewardEntryKind,Stack<HashSet<int>>>();
        private int sequence, walletAtExit;
        internal RewardLedger Ledger = null!;
        internal NativeRewardSurface(RewardService world,NativeRewardHooks hooks,BattleRewardsUI window,RoleTable receiver)
        { this.world = world; this.hooks = hooks; this.window = window; this.receiver = receiver; }
        private int Money { get => (int)MoneyField.GetValue(window); set => MoneyField.SetValue(window,value); }
        private IEnumerable<GameObject> DirectChildren()
        {
            for (int index=0; index<window.itemList.childCount; index++) yield return window.itemList.GetChild(index).gameObject;
        }
        internal void BeforeGenerate(RewardEntryKind kind,object? source=null)
        {
            if (!wasPresent.TryGetValue(kind,out var pending)) wasPresent[kind] = pending = new Stack<HashSet<int>>();
            var original=new HashSet<int>(DirectChildren().Select(c => c.GetInstanceID()));pending.Push(original);MarkModeDraw(kind,source,original);
            CaptureRequestedChoice(kind,original);
        }
        internal void MeasureCoverage()
        {
            var tracked = new HashSet<int>(rows.Values.Where(r => r.View != null).Select(r => r.View.GetInstanceID()));
            Ledger.UntrackedButtons = DirectChildren().Count(c => c != window.item1 && c.activeSelf && c.GetComponent<ButtonManager>() != null && !tracked.Contains(c.GetInstanceID()));
            wasPresent.Clear();
        }
        internal void Generated(RewardEntryKind kind,int amount)
        {
            if (Ledger.Closing || !wasPresent.TryGetValue(kind,out var captures) || captures.Count == 0) return;
            if(kind==RewardEntryKind.CardChoice&&activeNativeCall!=null&&ReferenceEquals(activeNativeCall,requestedChoice)&&activeNativeCall.Before!=null)
            {
                var source=activeNativeCall.Before;ForgetChoiceSnapshot(source);
                if(activeNativeCall.Installed&&!activeNativeCall.Cancelled)BindGenerated(kind,amount,source,false);
                return;
            }
            BindGenerated(kind,amount,captures.Pop(),false);
        }
        private static readonly MethodInfo? LiveCalls=typeof(UnityEventBase).GetMethod("PrepareInvoke",BindingFlags.Instance|BindingFlags.NonPublic);
        private void BindGenerated(RewardEntryKind kind,int amount,HashSet<int> before,bool recovering)
        {
            if(Ledger.Closing)return;
            string expected = kind == RewardEntryKind.Money ? "Money" : kind == RewardEntryKind.Relic ? "Relic" : "Bless";
            var own=kind==RewardEntryKind.CardChoice&&requestedChoice!=null&&ReferenceEquals(before,requestedChoice.Before)?requestedChoice:null;
            if(own!=null&&(!own.Installed||own.Cancelled))return;
            var candidates = DirectChildren().Where(c => c != window.item1 && c.activeSelf && !before.Contains(c.GetInstanceID()) &&
                (own==null||ReferenceEquals(c,own.View))&&
                !rows.Values.Any(r => ReferenceEquals(r.View,c)) && c.GetComponent<PointUse>()?.RewardType == expected).ToArray();
            if (candidates.Length != 1) return;
            var view = candidates[0]; var point = view.GetComponent<PointUse>();
            if(recovering&&(view.GetComponent<ButtonManager>()?.onClick is not UnityEvent nativeClick||
                LiveCalls?.Invoke(nativeClick,null) is not System.Collections.ICollection calls||calls.Count==0))return;
            DataConfig? relic = kind == RewardEntryKind.Relic ? point.dataConfig : null;
            if (kind == RewardEntryKind.Relic && (relic == null || !window.RelicRewardList.Any(r => ReferenceEquals(r,relic)))) return;
            var row=SourceRow(kind,amount,relic,before);
            var binding = new NativeRow(row,view,relic,true);
            if (Ledger.Origin != RewardOrigin.Unattributed) BindRow(binding);
            rows.Add(row,binding); world.NativeRow(Ledger,row);
            Diag.For(world.Log, "reward.row")?.Write(
                ("scope", Ledger.Scope.InstanceId), ("entry", row.Id), ("kind", kind),
                ("amount", amount), ("native", row.Item.NativeId), ("instance", relic?.InstanceID),
                ("view", view.GetInstanceID()));
        }
        private void BindRow(NativeRow row)
        {
            var bindingVersion = new Revision(row.Row.Version);
            var click = new UnityEvent();
            click.AddListener(() =>
            {
                if (!Ledger.Closing && rows.ContainsKey(row.Row) && row.Row.State == RewardEntryState.Pending)
                    world.NativeClick(Ledger,new RewardClaim(row.Row.Id,bindingVersion));
            });
            row.Button.onClick = click;
        }
        public Result<Unit> Verify(RewardEntrySpec item)
        {
            if (window == null || !ReferenceEquals(receiver,RoleTable.Instance) || window.item1 == null || window.itemList == null)
                return RewardRules.Reject(CoreErrorCode.ScopeClosed,"The native reward window or receiver has closed.");
            if (item.Kind == RewardEntryKind.Relic && (Singleton<GameConfigManager>.Instance.AllowedRow(DataType.Relic,item.NativeId!)==null ||
                !Singleton<GameConfigManager>.Instance.DataConfigCache.TryGetValue(item.NativeId!,out var cache) ||
                cache.Type != DataType.Relic || !cache.data.TryGetValue("Rarity",out string rarity) || !int.TryParse(rarity,out int number) || number < 0 || number > int.MaxValue/70))
                return RewardRules.Reject(CoreErrorCode.SourceUnavailable,"The native relic/settlement rarity is unavailable: " + item.NativeId);
            return RewardRules.Ok();
        }
        private NativeRow Prepare(RewardRow row)
        {
            var view = Object.Instantiate(window.item1,window.itemList);
            try
            {
                view.SetActive(false);
                var point = view.GetComponent<PointUse>();
                if (point == null) throw new InvalidOperationException("Reward template lacks PointUse.");
                var item = row.Item;
                DataConfig? relic = null;
                switch (item.Kind)
                {
                    case RewardEntryKind.Money:
                        point.RewardType = "Money";
                        point.Init(item.Label ?? "Money".Localize("TopBarUI"),receiver.ReturnMoneyCal(item.Amount).ToString(),window.moneyIcon);
                        break;
                    case RewardEntryKind.Relic:
                        relic = new DataConfig(item.NativeId!,DataType.Relic);
                        point.RewardType = "Relic"; point.Init(relic); break;
                    case RewardEntryKind.CardChoice:
                        if(row.Pool?.Cards.Count>0)
                            row.FrozenPoolCards=Eligible(row).Select(card=>card["Id"]).ToArray();
                        point.RewardType = "Bless";
                        point.Init(item.Label ?? "Card".Localize("BattleRewardUI"),"Select a card".Localize("BattleRewardUI"),window.cardIcon);
                        break;
                    case RewardEntryKind.Blessing:
                        point.RewardType = "Bless";
                        point.Init(item.Label ?? "Bless".Localize("BattleRewardUI"),"Choose way".Localize("BattleRewardUI"),window.blessIcon);
                        break;
                }
                var binding = new NativeRow(row,view,relic,false);
                BindRow(binding); return binding;
            }
            catch { Object.Destroy(view); throw; }
        }
        public Result<Unit> Replace(IReadOnlyList<RowMutation> changes)
        {
            int oldMoney = Money, oldCards = window.CardCount;
            var oldRelics = window.RelicRewardList.ToArray();
            int money = oldMoney, cards = oldCards;
            var relics = oldRelics.ToList();
            var prepared = new List<NativeRow>();
            var removed = new List<(NativeRow Binding,int Position)>();
            try
            {
                foreach (var change in changes)
                {
                    if (change.Before != null)
                    {
                        if (!rows.TryGetValue(change.Before,out var old) || old.View == null || !old.View.activeSelf)
                            throw new InvalidOperationException("The native pending button changed: " + change.Before.Id);
                        removed.Add((old,old.View.transform.GetSiblingIndex()));
                        if (old.Row.Item.Kind == RewardEntryKind.Money) money = checked(money-old.Row.Item.Amount);
                        if (old.Row.Item.Kind == RewardEntryKind.CardChoice) cards = checked(cards-1);
                        if (old.Relic != null)
                        {
                            int index = relics.FindIndex(r => ReferenceEquals(r,old.Relic));
                            if (index < 0) throw new InvalidOperationException("Pending native relic instance changed.");
                            relics.RemoveAt(index);
                        }
                    }
                    if (change.After == null) continue;
                    var next = Prepare(change.After); prepared.Add(next);
                    if (next.Row.Item.Kind == RewardEntryKind.Money) money = checked(money+next.Row.Item.Amount);
                    if (next.Row.Item.Kind == RewardEntryKind.CardChoice) cards = checked(cards+1);
                    if (next.Relic != null) relics.Add(next.Relic);
                }
                if (money < 0 || cards < 0) throw new InvalidOperationException("Native unsettled reward balance changed.");
                Money = money; window.CardCount = cards;
                window.RelicRewardList.Clear(); window.RelicRewardList.AddRange(relics);
                foreach (var change in changes)
                {
                    var next = prepared.FirstOrDefault(x => ReferenceEquals(x.Row,change.After));
                    if (next == null) continue;
                    if (change.Before != null) next.View.transform.SetSiblingIndex(rows[change.Before].View.transform.GetSiblingIndex());
                    rows.Add(next.Row,next); next.View.SetActive(true);
                }
                foreach (var old in removed) { old.Binding.View.SetActive(false); rows.Remove(old.Binding.Row); }
            }
            catch (Exception ex)
            {
                Money = oldMoney; window.CardCount = oldCards;
                window.RelicRewardList.Clear(); window.RelicRewardList.AddRange(oldRelics);
                foreach (var fresh in prepared) { rows.Remove(fresh.Row); fresh.View.SetActive(false); Object.Destroy(fresh.View); }
                foreach (var old in removed.OrderBy(x => x.Position))
                { rows[old.Binding.Row] = old.Binding; old.Binding.View.transform.SetSiblingIndex(old.Position); old.Binding.View.SetActive(true); }
                return RewardRules.Reject(CoreErrorCode.Conflict,"Original pending rewards restored: " + ex.GetBaseException().Message);
            }
            foreach (var old in removed)
            {
                old.Binding.Original.RemoveAllListeners(); old.Binding.Button.onClick.RemoveAllListeners();
                Object.Destroy(old.Binding.View);
            }
            foreach (var next in prepared.Where(x => x.Relic != null))
            {
                try { GameSaveAnalyser.Instance.TryPushNative(next.Relic!,OperObj.Relics,OperType.RewardShow); }
                catch (Exception ex) { Diag.For(world.Log, "reward.display-report-failed")?.Write(("entry", next.Row.Id), ("reason", ex.GetBaseException())); }
            }
            Diag.For(world.Log, "reward.entries-edited")?.Write(
                ("scope", Ledger.Scope.InstanceId), ("removed", string.Join(",",removed.Select(x => x.Binding.Row.Id))), ("added", string.Join(",",prepared.Select(x => x.Row.Id))),
                ("money", oldMoney + "->" + money), ("cards", oldCards + "->" + cards), ("relics", oldRelics.Length + "->" + relics.Count),
                ("wallet", (int)receiver.Money));
            return RewardRules.Ok();
        }
        public Result<Unit> CheckClaim(RewardRow row,RewardClaim claim)
        {
            if (window == null || !ReferenceEquals(RoleTable.Instance,receiver))
                return RewardRules.Reject(CoreErrorCode.ScopeClosed,"The original receiver or window has closed.");
            if (row.State == RewardEntryState.Choosing) return CheckCandidate(row,claim);
            if (row.Item.Kind == RewardEntryKind.CardChoice && active != null)
                return RewardRules.Reject(CoreErrorCode.Conflict,"A card choice is already open for this reward.");
            if (!rows.TryGetValue(row,out var entry) || entry.View == null || !entry.View.activeSelf ||
                entry.Relic != null && !window.RelicRewardList.Any(r => ReferenceEquals(r,entry.Relic)))
                return RewardRules.Reject(CoreErrorCode.Conflict,"Native reward is no longer pending.");
            return RewardRules.Ok();
        }
        public void Claim(RewardRow row,RewardClaim claim)
        {
            if (claim.Slot >= 0) { SelectCard(row,claim); return; }
            var binding = rows[row];
            int wallet = receiver.Money, money = Money, cards = window.CardCount;
            if (row.Item.Kind == RewardEntryKind.CardChoice)
            {
                if (Eligible(row).Count == 0)
                {
                    row.LastDrawFailure = "No eligible and instantiable cards.";
                    window.CardCount--; binding.View.SetActive(false); Object.Destroy(binding.View);
                    world.ChoiceClosed(Ledger,row);
                    Notice("没有可抽取的卡牌，本次选牌机会已消耗。");
                    Diag.For(world.Log, "reward.draw-failed")?.Write(
                        ("scope", Ledger.Scope.InstanceId), ("entry", row.Id), ("consumed", "1"),
                        ("reason", "no-eligible-cards"));
                    return;
                }
                active = row;
            }
            if (binding.Generated) binding.Original.Invoke();
            else RedeemCreated(binding);
            if (row.Item.Kind == RewardEntryKind.CardChoice)
            {
                choice = UIManager.Instance.GetUI<CardChoiceUI>("CardChoiceUI");
                if (choice == null || window.CardCount != cards-1) throw new InvalidOperationException("Native card opportunity did not open exactly once.");
                hooks.BindChoice(choice,this);
            }
            else if (row.Item.Kind == RewardEntryKind.Money && Money != money-row.Item.Amount)
                throw new InvalidOperationException("Native pending money was not consumed exactly once.");
            else if (binding.Relic != null && (window.RelicRewardList.Any(x => ReferenceEquals(x,binding.Relic)) ||
                receiver.relicList.Concat(receiver.WithoutArmedRelicList).Count(x => ReferenceEquals(x,binding.Relic)) != 1))
                throw new InvalidOperationException("Native relic transfer needs reconciliation.");
            Diag.For(world.Log, "reward.native-claim")?.Write(
                ("scope", Ledger.Scope.InstanceId), ("entry", row.Id), ("wallet", wallet + "->" + (int)receiver.Money),
                ("pending", money + "->" + Money), ("cards", cards + "->" + window.CardCount), ("relic", binding.Relic?.InstanceID));
        }
        private void RedeemCreated(NativeRow binding)
        {
            var item = binding.Row.Item;
            switch (item.Kind)
            {
                case RewardEntryKind.Money:
                    receiver.Money += (ObfuscatedInt)item.Amount; Money -= item.Amount; break;
                case RewardEntryKind.Relic:
                    var relic = binding.Relic!;
                    GameSaveAnalyser.Instance.TryPushNative(relic,OperObj.Relics,OperType.Select);
                    window.RelicRewardList.RemoveAt(window.RelicRewardList.FindIndex(r => ReferenceEquals(r,relic)));
                    if (receiver.relicList.Count > 6) receiver.WithoutArmedRelicList.Add(relic); else receiver.relicList.Add(relic);
                    break;
                case RewardEntryKind.CardChoice:
                    window.CardCount--; binding.Button.Interactable(false); Object.Destroy(binding.View);
                    AudioManager.Instance.PlayEffect("Sounds/NewSounds/7月/宝箱获得卡牌");
                    window.Hide(); UIManager.Instance.ShowUI<CardChoiceUI>("CardChoiceUI"); return;
                case RewardEntryKind.Blessing:
                    binding.Button.Interactable(false); Object.Destroy(binding.View);
                    AudioManager.Instance.PlayEffect("Sounds/NewSounds/7月/宝箱获得卡牌"); window.GenerBlessing(); return;
            }
            AudioManager.Instance.PlayEffect("Sounds/NewSounds/7月/宝箱获得卡牌"); window.AnimationPlay(binding.View);
        }
        private static void Notice(string message) => UIManager.Instance.ShowNotification("卡牌奖励",message);
        internal void Settlement(bool completed)
        {
            if (!completed) { Ledger.Closing = true; walletAtExit = receiver.Money; }
            RecordSettlement(completed);
            Diag.For(world.Log, completed ? "reward.settlement-completed" : "reward.settlement-begin")?.Write(
                ("scope", Ledger.Scope.InstanceId), ("receiver", Ledger.Scope.Owner.Id), ("walletBefore", walletAtExit),
                ("walletNow", (int)receiver.Money), ("pending", Money), ("unopened", window.CardCount),
                ("relics", string.Join(",",window.RelicRewardList.Select(r => r.InstanceID))));
        }
        internal void Detach()
        {
            if (Ledger.Origin == RewardOrigin.Unattributed) return;
            bool transferring = !Ledger.Closing && window != null && ReferenceEquals(RoleTable.Instance,receiver);
            foreach (var row in rows.Values.Where(r => r.View != null))
            {
                row.Button.onClick.RemoveAllListeners();
                if (!transferring || row.Row.State != RewardEntryState.Pending)
                { row.Original.RemoveAllListeners(); continue; }
                if (row.Row.Pool != null)
                {
                    // The host still owns the unopened opportunity and will convert it exactly once on exit.
                    row.View.GetComponent<PointUse>().Init(row.Row.Item.Label ?? "Card".Localize("BattleRewardUI"),
                        "奖励来源已关闭，此次未开启的选牌机会将在离场时折算。",window!.cardIcon);
                    row.Button.Interactable(false);
                    Diag.For(world.Log, "reward.choice-cancelled")?.Write(("scope", Ledger.Scope.InstanceId), ("entry", row.Row.Id), ("settlement", "native-unopened"));
                    continue;
                }
                var fallback = new UnityEvent(); bool used = false;
                fallback.AddListener(() =>
                {
                    if (used || window == null || !ReferenceEquals(RoleTable.Instance,receiver)) return;
                    used = true;
                    if (row.Generated) row.Original.Invoke(); else RedeemCreated(row);
                });
                row.Button.onClick = fallback;
            }
            ReleaseChoice(transferring);
        }
    }
}
