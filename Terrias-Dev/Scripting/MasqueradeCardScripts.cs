using System;
using System.Collections.Generic;
using Terrias.Dll.Application;
using Terrias.Dll.Contracts;
using Terrias.Dll.GameApi;
using Terrias.Dll.Infrastructure;
using Terrias.Dll.Mechanics;

namespace Terrias.Dll.Scripting;

public static class MasqueradeCardScripts
{
    private static readonly Dictionary<string, Card> Cards = new(StringComparer.Ordinal)
    {
        ["initial"] = new(MasqueradeApplication.RecordAll),
        ["trace"] = new(MasqueradeApplication.RecordChoice),
        ["smile"] = new(MasqueradeApplication.Smile),
        ["faces"] = new(MasqueradeApplication.Faces),
        ["sorrow"] = new(MasqueradeApplication.Sorrow),
        ["switch"] = new(MasqueradeApplication.ExchangeChoice,
            usable: self => MasqueradeApplication.Has(self, MasqueradeFields.Health) || MasqueradeApplication.Has(self, MasqueradeFields.Shield)),
        ["encore"] = new(MasqueradeApplication.ExchangePower, usable: self => MasqueradeApplication.Has(self, MasqueradeFields.Power)),
        ["borrow"] = new(MasqueradeApplication.Borrow, usable: MasqueradeApplication.CanBorrow),
        ["other"] = new(MasqueradeApplication.ExchangeBuffs, usable: self => MasqueradeApplication.Has(self, MasqueradeFields.Buffs)),
        ["cleanse"] = new(MasqueradeApplication.Cleanse, usable: MasqueradeApplication.CanCleanse),
        ["gild"] = new(MasqueradeApplication.Gild, usable: MasqueradeApplication.CanGild),
        ["change"] = new(MasqueradeApplication.ExchangeVitals,
            usable: self => MasqueradeApplication.Has(self, MasqueradeFields.Health | MasqueradeFields.Shield)),
        ["unity"] = new(MasqueradeApplication.Peak, usable: MasqueradeApplication.CanPeak),
        ["staff"] = new(MasqueradeApplication.Staff, attack: true,
            init: self => ExecutorApi.AddDamageDescription(self, "1", MasqueradeApplication.StaffDamage(self.Self)))
    };

    public static void Init(ScriptExecutor self, string id)
    {
        try
        {
            if (!Cards.TryGetValue(id, out var card)) return;
            MasqueradeKeywordMigration.Apply(self.Vars, DictionaryUtil.Get(self.dataConfig.data, "Tag"),
                tags => CardMutationService.AddNativeTags(self.dataConfig, tags));
            ExecutorApi.SetBaseScript(self, card.Attack ? "AttackCardItem" : "CommonCardItem", !card.Attack);
            self.Vars["Usable"] = card.Usable?.Invoke(self) == false ? "0" : "1";
            card.Init?.Invoke(self);
        }
        catch (Exception ex) { TerriasLog.Error("[Masquerade] card presentation failed: " + id, ex); }
        finally
        {
            ScriptDelegateApi.BindParameterized(self, "InitScript", id, Init);
            ScriptDelegateApi.BindParameterized(self, "UseScript", id, Use);
        }
    }

    public static void Use(ScriptExecutor self, string id)
    {
        try
        {
            if (Cards.TryGetValue(id, out var card) && card.Usable?.Invoke(self) != false) card.Use(self);
        }
        catch (Exception ex) { TerriasLog.Error("[Masquerade] card use failed: " + id, ex); }
    }

    public static void QueryRecord(ScriptExecutor self) =>
        self.Vars["DesVal1"] = MasqueradePresentation.Query(MasqueradeApplication.Find(self.Self));

    public static void ApplyRecord(ScriptExecutor self) => MasqueradeCarrierService.Applied(self);
    public static void ClearRecord(ScriptExecutor self) => MasqueradeCarrierService.Cleared(self);

    private sealed class Card
    {
        public Card(Action<ScriptExecutor> use, bool attack = false, Func<ScriptExecutor, bool>? usable = null, Action<ScriptExecutor>? init = null)
        { Use = use; Attack = attack; Usable = usable; Init = init; }
        public Action<ScriptExecutor> Use { get; }
        public bool Attack { get; }
        public Func<ScriptExecutor, bool>? Usable { get; }
        public Action<ScriptExecutor>? Init { get; }
    }
}
