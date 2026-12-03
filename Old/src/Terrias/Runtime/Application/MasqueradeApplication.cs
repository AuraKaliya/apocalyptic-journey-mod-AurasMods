using System;
using System.Collections.Generic;
using System.Linq;
using Terrias.Dll.Contracts;
using Terrias.Dll.GameApi;
using Terrias.Dll.Infrastructure;
using Terrias.Dll.Mechanics;

namespace Terrias.Dll.Application;

public static class MasqueradeApplication
{
    private static readonly MasqueradeBattleSession Session = new();
    public static void ResetForBattle() { Session.Clear(); MasqueradeBattleDeckApi.Reset(); MasqueradeCarrierService.EnterBattle(); }
    internal static MasqueradeState? Find(IStatusManager? owner) => MasqueradeCarrierService.Find(owner);
    public static MasqueradeSnapshot? Recorded(IStatusManager? owner) => Find(owner)?.Record;
    public static MasqueradeSnapshot? Minimum(IStatusManager? owner) => Find(owner)?.Minimum;
    public static MasqueradeSnapshot? Maximum(IStatusManager? owner) => Find(owner)?.Maximum;
    public static bool Has(ScriptExecutor self, MasqueradeFields fields) => Find(self.Self)?.Record.Has(fields) == true;
    public static bool CanPeak(ScriptExecutor self) => self.Self != null && !Session.PeakUsed(self.Self.InstanceId) && Find(self.Self) is { } state
        && state.Maximum.Has(MasqueradeFields.All);

    public static void RecordAll(ScriptExecutor self)
    {
        if (!Owner(self, out var owner, out var state)) return;
        Complete(owner, state.Capture(Capture(owner), MasqueradeFields.All));
    }

    public static void RecordChoice(ScriptExecutor self)
    {
        if (!Owner(self, out var owner, out var state)) return;
        var current = Capture(owner);
        Select(self, owner, state, new[] { MasqueradeFields.Health, MasqueradeFields.Power, MasqueradeFields.Shield, MasqueradeFields.Buffs }
            .Select(field => new Choice(field.ToString(), MasqueradePresentation.FieldName(field),
                MasqueradePresentation.Preview(current, state.Record, field), () => state.Capture(Capture(owner), field))));
    }

    public static void ExchangeChoice(ScriptExecutor self)
    {
        if (!Owner(self, out var owner, out var state)) return;
        var current = Capture(owner);
        Select(self, owner, state, new[] { MasqueradeFields.Health, MasqueradeFields.Shield }
            .Where(field => state.Record.Has(field))
            .Select(field => new Choice(field.ToString(), MasqueradePresentation.FieldName(field),
                MasqueradePresentation.Preview(current, state.Record, field), () => Exchange(owner, state, field))));
    }

    public static void ExchangePower(ScriptExecutor self) => ExchangeDirect(self, MasqueradeFields.Power);
    public static void ExchangeBuffs(ScriptExecutor self) => ExchangeDirect(self, MasqueradeFields.Buffs);
    public static void ExchangeVitals(ScriptExecutor self) => ExchangeDirect(self,
        MasqueradeFields.Health | MasqueradeFields.Shield, MasqueradeCardRules.ExchangeDraw);

    public static bool CanBorrow(ScriptExecutor self) => Has(self, MasqueradeFields.Buffs)
        && MasqueradeStatusApi.CanAct(self.Self)
        && PositiveChoices(Capture(self.Self), Find(self.Self)!.Record).Any();
    public static bool CanCleanse(ScriptExecutor self) => Find(self.Self)?.Record.NegativeCount > 0;
    public static bool CanGild(ScriptExecutor self) => Find(self.Self) is { } state
        && (state.CanEnhanceVitals(MasqueradeCardRules.GildPercent) || state.CanEnhancePositiveBuffs);

    public static void Borrow(ScriptExecutor self)
    {
        if (!Owner(self, out var owner, out var state) || !state.Record.BuffsRecorded) return;
        var current = Capture(owner);
        Select(self, owner, state, PositiveChoices(current, state.Record).Select(buff =>
            new Choice(buff.Id, buff.Name, BuffPreview(current, state.Record, buff.Id),
                () => Exchange(owner, state, MasqueradeFields.Buffs, buff.Id))),
            () => Draw(self, MasqueradeCardRules.ExchangeDraw));
    }

    public static void Cleanse(ScriptExecutor self)
    {
        if (!Owner(self, out var owner, out var state)) return;
        Select(self, owner, state, state.Record.Buffs.Values.Where(buff => !buff.Positive && buff.Level > 0)
            .Select(buff => new Choice(buff.Id, buff.Name,
                MasqueradePresentation.Text("record") + ": " + buff.Level + " → 0",
                () => state.Cleanse(buff.Id))));
    }

    public static void Gild(ScriptExecutor self)
    {
        if (!Owner(self, out var owner, out var state)) return;
        var choices = new List<Choice>();
        if (state.CanEnhanceVitals(MasqueradeCardRules.GildPercent))
            choices.Add(new Choice("Vitals", MasqueradePresentation.Text("vitality"),
                MasqueradePresentation.Text("gild_vitality"), () => state.EnhanceVitals(MasqueradeCardRules.GildPercent)));
        if (state.CanEnhancePositiveBuffs)
            choices.Add(new Choice("PositiveBuffs", MasqueradePresentation.Text("positive_buffs"),
                MasqueradePresentation.Text("gild_buffs"), () => state.EnhancePositiveBuffs(MasqueradeCardRules.BuffIncrease)));
        Select(self, owner, state, choices);
    }

    public static void Peak(ScriptExecutor self)
    {
        if (!Owner(self, out var owner, out var state)) return;
        var applied = Session.ApplyPeak(owner.InstanceId, () => state.RestorePeak(next =>
            MasqueradeStatusApi.TryApply(owner, next, MasqueradeFields.All, MasqueradeBuffCatalog.CanRecord,
                () => MasqueradeBattleDeckApi.ReplaceBattleCards(self))));
        if (Complete(owner, applied)) MasqueradeBattleDeckApi.FillHand(self);
    }

    public static int StaffDamage(IStatusManager? owner) => MasqueradeCardRules.StaffDamage(
        BuffApi.Level(owner, MasqueradeIds.RecordBuff), Find(owner)?.Record);

    public static void Staff(ScriptExecutor self)
    {
        if (self == null || !MasqueradeStatusApi.CanAct(self.Self) || !DamageApi.HasNativeDamageIdentity(self)) return;
        TargetApi.SetStatusForTarget(self, TargetApi.PrimaryTarget(self), "Target");
        // Zero base damage still uses native normal-damage modifiers, including flat bonuses.
        self.Damage(StaffDamage(self.Self).ToString());
    }

    public static void ApplyKeywords(ScriptExecutor self, string transaction, bool faces, bool selves)
    {
        if (self == null || (!faces && !selves) || !MasqueradeStatusApi.CanAct(self.Self) || !Session.ClaimKeywords(transaction)) return;
        if (faces) MasqueradeCarrierService.GainLayer(self);
        if (!selves) return;
        var beforeSelf = self.Self; var beforeTarget = self.Target; var beforeStatus = self.status; var beforeObject = self.Object;
        try
        {
            self.Object = new List<IStatusManager> { beforeSelf };
            self.Target = beforeSelf; self.status = beforeSelf;
            if (!MasqueradeBattleDeckApi.GrantStaff(self)) TerriasLog.Warn("[Masquerade] staff could not be granted.");
        }
        finally { self.Self = beforeSelf; self.Target = beforeTarget; self.status = beforeStatus; self.Object = beforeObject; }
    }

    public static void Smile(ScriptExecutor self)
    {
        if (!Owner(self, out var owner, out var state)) return;
        Complete(owner, state.CaptureVitals(Capture(owner), MasqueradeCardRules.SmilePeakIncrease));
    }

    public static void Sorrow(ScriptExecutor self)
    {
        if (!Owner(self, out var owner, out var state)) return;
        if (Complete(owner, state.Capture(Capture(owner), MasqueradeFields.Power)))
            Draw(self, state.Maximum.Power!.Value);
    }

    public static void Faces(ScriptExecutor self)
    {
        if (!Owner(self, out var owner, out var state)) return;
        Complete(owner, state.CaptureBuffs(Capture(owner), MasqueradeCardRules.BuffIncrease));
    }

    private static void ExchangeDirect(ScriptExecutor self, MasqueradeFields fields, int draw = 0)
    {
        if (!Owner(self, out var owner, out var state)) return;
        if (Complete(owner, Exchange(owner, state, fields))) Draw(self, draw);
    }

    private static void Draw(ScriptExecutor self, int count)
    {
        var available = Math.Min(count, MasqueradeBattleDeckApi.AvailableSlots());
        // The host loops once per requested card, even after the hand is full.
        if (available > 0 && MasqueradeStatusApi.CanAct(self.Self))
            CombatCardApi.TryDrawPlayerCards(available, "Masquerade.RecordInteraction");
    }

    private static bool Exchange(IStatusManager owner, MasqueradeState state, MasqueradeFields fields, string? buffId = null)
    {
        var before = Capture(owner);
        var success = state.Exchange(before, fields,
            next => MasqueradeStatusApi.TryApply(owner, next, fields, MasqueradeBuffCatalog.CanRecord), buffId);
        TerriasLog.Info("[Masquerade] exchange fields=" + fields + ", buff=" + (buffId ?? "all")
            + ", success=" + success + ", before=" + BuffSummary(before) + ", after=" + BuffSummary(Capture(owner))
            + ", record=" + BuffSummary(state.Record));
        return success;
    }

    private static string BuffSummary(MasqueradeSnapshot snapshot) => string.Join("|",
        snapshot.Buffs.Values.Where(buff => buff.Level > 0).OrderBy(buff => buff.Id).Select(buff => buff.Id + ":" + buff.Level));

    private static MasqueradeSnapshot Capture(IStatusManager owner) => MasqueradeStatusApi.Capture(owner, MasqueradeBuffCatalog.CanRecord);

    private static bool Owner(ScriptExecutor self, out IStatusManager owner, out MasqueradeState state)
    {
        owner = self?.Self!;
        state = null!;
        if (!MasqueradeStatusApi.CanAct(owner)) return false;
        state = Find(owner)!;
        return state != null && !state.Busy;
    }

    private static IEnumerable<MasqueradeBuff> PositiveChoices(MasqueradeSnapshot current, MasqueradeSnapshot record) =>
        current.Buffs.Values.Concat(record.Buffs.Values).Where(buff => buff.Positive && buff.Level > 0)
            .GroupBy(buff => buff.Id, StringComparer.Ordinal).Select(group => group.First());

    private static string BuffPreview(MasqueradeSnapshot current, MasqueradeSnapshot record, string id) =>
        MasqueradePresentation.Text("current") + ": " + current.BuffLevel(id) + "\n"
        + MasqueradePresentation.Text("record") + ": " + record.BuffLevel(id);

    private static bool Complete(IStatusManager owner, bool success)
    {
        if (!MasqueradeStatusApi.CanAct(owner)) return false;
        if (success && Find(owner) is { } state)
        {
            MasqueradeCarrierService.Save(owner, state);
            return true;
        }
        PlayerApi.ShowCaption(MasqueradePresentation.Text("unavailable"));
        return false;
    }

    private static void Select(ScriptExecutor self, IStatusManager owner, MasqueradeState state,
        IEnumerable<Choice> choices, Action? afterCommit = null)
    {
        var offered = choices.ToDictionary(choice => choice.Key, StringComparer.Ordinal);
        if (offered.Count == 0) { Complete(owner, false); return; }
        var epoch = Session.Epoch;
        var revision = state.Revision;
        var consumed = false;
        var cards = offered.Values.Select(choice => MasqueradeStatusApi.CreateChoice(self, choice.Key, choice.Name, choice.Description)).ToArray();
        var opened = CardSelectionApi.SelectOneFromCards(self, cards, _ => true, selected =>
        {
            if (consumed) return;
            consumed = true;
            if (!MasqueradeStatusApi.CanAct(owner) || !Session.IsCurrent(epoch) || !ReferenceEquals(Find(owner), state)) return;
            if (state.Revision != revision || !offered.TryGetValue(DictionaryUtil.Get(selected.Vars, "MasqueradeChoice"), out var choice))
            { Complete(owner, false); return; }
            try { if (Complete(owner, choice.Apply())) afterCommit?.Invoke(); }
            catch (Exception ex) { TerriasLog.Error("[Masquerade] choice failed", ex); Complete(owner, false); }
        }, MasqueradePresentation.Text("choose"));
        if (!opened) Complete(owner, false);
    }

    private sealed class Choice
    {
        public Choice(string key, string name, string description, Func<bool> apply)
        { Key = key; Name = name; Description = description; Apply = apply; }
        public string Key { get; }
        public string Name { get; }
        public string Description { get; }
        public Func<bool> Apply { get; }
    }
}
