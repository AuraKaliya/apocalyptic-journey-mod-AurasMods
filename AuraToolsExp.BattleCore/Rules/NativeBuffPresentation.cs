using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeBuffPresentation
{
    public static IReadOnlyDictionary<string, StateValue> ReadAssets(RuleArchiveCandidate archive)
    {
        var encoding = JObject.Parse(Encoding.UTF8.GetString(archive.Files["encoding.json"].ToArray()));
        if (encoding["nativePresentationAssets"] is not JObject assets || (string?)assets["schema"] != "aura.presentation-assets.v1" || assets["fields"] is not JObject fields)
            return new Dictionary<string, StateValue>();
        return fields.Properties().ToDictionary(p => p.Name, p => p.Value.Type switch { JTokenType.Boolean => StateValue.Boolean((bool)p.Value), JTokenType.Integer => StateValue.Int32((int)p.Value), JTokenType.String => StateValue.Text((string)p.Value!), _ => throw new NotSupportedException("Unknown native asset descriptor field.") }, StringComparer.Ordinal);
    }
    public static void Prepare(IReadOnlyDictionary<string, StateValue> assets)
    {
        foreach (var key in new[] { "presentation/buffPrefab/available", "presentation/buffPrefab/icon", "presentation/buffPrefab/level", "presentation/buffMaterial/available" })
            if (!assets.TryGetValue(key, out var flag) || !flag.AsBoolean()) throw new NotSupportedException("BUFF creation requires an exported asset descriptor: " + key);
        foreach (var component in assets["presentation/buffPrefab/behaviours"].AsText().Split('\n').Where(v => v.Length > 0))
            if (component is not ("TMPro.TextMeshPro" or "TMPro.TextMeshProUGUI" or "UnityEngine.UI.LayoutElement" or "UnityEngine.UI.ContentSizeFitter"))
                throw new NotSupportedException("Unbound BUFF prefab component: " + component);
    }
    public static void Initialize(SnapshotBuilder state, long buff, IReadOnlyDictionary<string, StateValue> assets)
    {
        Prepare(assets);
        var item = state.Entities[buff];
        item = item.WithField("ui/iconPresent", assets["presentation/buffPrefab/icon"]).WithField("ui/materialPresent", assets["presentation/buffMaterial/available"])
            .WithField("ui/glowPresent", StateValue.Boolean(true)).WithField("ui/glow", StateValue.Float32(0))
            .WithField("ui/levelPresent", assets["presentation/buffPrefab/level"]).WithField("ui/levelText", StateValue.Text(NativeDisplayText.Digits(item.Fields["level"].AsInt32().ToString(CultureInfo.GetCultureInfo(state.Entities.Values.Single(e => e.Kind == EntityKind.Adventure).Fields[NativeDifficultyPrograms.CultureField].AsText())))))
            .WithField("ui/tooltipAttached", StateValue.Boolean(false)).WithField("ui/effectsSubscribed", StateValue.Boolean(false)).WithField("ui/sortingPresent", assets["presentation/buffPrefab/sorting"]);
        if (item.Fields["ui/sortingPresent"].AsBoolean()) item = item.WithField("ui/sortingOrder", assets["presentation/buffPrefab/sortingOrder"]);
        state.Entities[buff] = item;
    }
    public static void Apply(SnapshotBuilder state, string phase, long subject, NativeBuffCatalogue catalogue, Action<string, long, IReadOnlyDictionary<string, StateValue>> enqueue)
    {
        var adventure = state.Entities.Values.Single(e => e.Kind == EntityKind.Adventure);
        if (phase == "status-narration")
        {
            if (adventure.Fields["account/settings/角色配音"].AsText() != "关闭") throw new NotSupportedException("Enabled narration requires its cooldown, probability and clip-state binding.");
            return;
        }
        var item = state.Entities[subject]; var config = state.Entities[item.Fields["config"].AsReference()]; var executor = config.Fields["executor"].AsReference(); var definition = catalogue.Definitions[config.Fields["definitionId"].AsText()];
        void Write(string name, StateValue value) { item = state.Entities[subject].WithField(name, value); state.Entities[subject] = item; }
        void Effect(string name, bool statusOverload = false)
        {
            var self = statusOverload ? item.OwnerId : state.Entities[executor].Fields["Self"].AsReference();
            var targets = statusOverload ? Array.Empty<long>() : NativeStatusLists.Read(state, NativeStatusLists.ObjectList(state, executor)).ToArray();
            enqueue("Effect", self, new Dictionary<string, StateValue> { ["name"] = StateValue.Text(name), ["self"] = StateValue.Reference(self), ["targets"] = StateValue.References(statusOverload ? new[] { self } : targets) });
            NativeEffectRules.Play(state, self, targets, name);
        }
        switch (phase)
        {
            case "gain-notice": case "remove-notice":
                // Reviewed ShowPopUpText has no gameplay callback; its newly allocated
                // private Random only positions the cosmetic text and never advances game RNG.
                if (state.Entities[item.OwnerId].Fields["status/isNull"].AsBoolean()) return;
                if (!state.Entities[item.OwnerId].Fields["status/hasStatusBar"].AsBoolean()) throw new NullReferenceException("BUFF notice status UI is absent.");
                return;
            case "level-text":
                if (!item.Fields.TryGetValue("ui/levelPresent", out var level) || !level.AsBoolean()) throw new NotSupportedException("BUFF level text is not captured.");
                Write("ui/levelText", StateValue.Text(NativeDisplayText.Digits(item.Fields["level"].AsInt32().ToString(CultureInfo.GetCultureInfo(adventure.Fields[NativeDifficultyPrograms.CultureField].AsText()))))); return;
            case "detach-tooltip": Write("ui/tooltipAttached", StateValue.Boolean(false)); return;
            case "trigger":
                if (!item.Fields.TryGetValue("ui/iconPresent", out var icon) || !item.Fields.TryGetValue("ui/materialPresent", out var material)) throw new NotSupportedException("BUFF renderer lifetime is not captured.");
                if (!icon.AsBoolean() || !material.AsBoolean()) return;
                if (!item.Fields["ui/glowPresent"].AsBoolean()) throw new NullReferenceException();
                // Native DOTween starts and ends at .5, so elapsed render time cannot change this value.
                Write("ui/glow", StateValue.Float32(.5f)); return;
            case "init-finish":
                Write("ui/effectsSubscribed", StateValue.Boolean(true));
                if (definition.Fields["Effects"].Length != 0) Effect(definition.Fields["Effects"]);
                // DOScale and fixed AudioManager.PlayEffect clips have no gameplay callback or shared RNG.
                Write("ui/tooltipAttached", StateValue.Boolean(true)); return;
            case "purify": Effect("净化", true); return;
            case "timelock-clear": Effect("slashBullet"); return;
            case "effects-changed": RefreshAttachedEffects(state, item.OwnerId); return;
            default: throw new NotSupportedException("Unbound BUFF presentation phase: " + phase);
        }
    }
    private static void RefreshAttachedEffects(SnapshotBuilder state, long owner)
    {
        var unit = state.Entities[owner];
        if (!unit.Fields.TryGetValue("ui/effects/present", out var present)) throw new NotSupportedException("Attached-effect view lifetime is not captured.");
        if (!present.AsBoolean()) return;
        var count = unit.Fields["effects"].AsReferences().Count;
        state.Entities[owner] = unit.WithField("ui/effects/active", StateValue.Boolean(count != 0));
        if (!unit.Fields["ui/effects/contentPresent"].AsBoolean() || !unit.Fields["ui/effects/templatePresent"].AsBoolean()) throw new NullReferenceException("Native attached-effect list template is absent.");
        foreach (var component in unit.Fields["ui/effects/templateBehaviours"].AsText().Split('\n').Where(s => s.Length != 0))
            if (component is not ("Witch.UI.KeywordDisplay" or "UnityEngine.UI.Image" or "TMPro.TextMeshProUGUI" or "TMPro.TextMeshPro" or "UnityEngine.UI.LayoutElement" or "UnityEngine.UI.ContentSizeFitter"))
                throw new NotSupportedException("Unbound attached-effect prefab behaviour: " + component);
        // SetText has no language-event subscription. The native view rebuild uses
        // the existing ordered effect configs, with no rule callback or game RNG.
        // Old rows finish their visual-only OnDestroy at the outer frame fence.
        state.Entities[owner] = state.Entities[owner].WithField("rule/effects/viewRefreshPending", StateValue.Boolean(true));
    }
    public static void FinishAttachedEffects(SnapshotBuilder state)
    {
        foreach (var unit in state.Entities.Values.Where(e => e.Fields.ContainsKey("rule/effects/viewRefreshPending")).ToArray())
        {
            var fields = unit.Fields.Where(p => p.Key != "rule/effects/viewRefreshPending").ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            fields["ui/effects/rows"] = StateValue.Int32(unit.Fields["effects"].AsReferences().Count);
            state.Entities[unit.Id] = new StateEntity(unit.Id, unit.Kind, unit.Definition, unit.OwnerId, unit.Lifetime, fields);
        }
    }
    public static void Sort(SnapshotBuilder state, long owner, NativeBuffCatalogue catalogue)
    {
        var unit = state.Entities[owner];
        if (!unit.Fields.TryGetValue("buffBar/updatesEnabled", out var enabled)) throw new NotSupportedException("BUFF bar update lifetime was not captured.");
        if (!enabled.AsBoolean()) return;
        if (!unit.Fields.TryGetValue("buffBar/contentPresent", out var content)) throw new NotSupportedException("BUFF hierarchy was not captured.");
        state.Entities[owner] = unit.WithField("buffBar/isDirty", StateValue.Boolean(false)).WithField("buffBar/statusDisplayDirty", StateValue.Boolean(false));
        if (!content.AsBoolean() || !unit.Fields["buffBar/isDirty"].AsBoolean()) return;
        int Rank(long id)
        {
            var buff = state.Entities[id]; var definition = catalogue.Definitions[state.Entities[buff.Fields["config"].AsReference()].Fields["definitionId"].AsText()];
            var type = definition.Fields.TryGetValue("Type", out var raw) && raw.Length != 0 ? raw : buff.Fields["Type"].AsText();
            return type.Trim() switch { "特性" => 0, "能力" => 1, "正面" => 2, "负面" => 3, "契印" => 4, _ => 5 };
        }
        var children = unit.Fields["buffBar/children"].AsReferences(); var buffs = children.Where(id => id != 0).OrderBy(Rank).ToArray();
        // SetSiblingIndex moves BUFF objects to the front; non-BUFF children retain their relative order.
        var sorted = buffs.Concat(children.Where(id => id == 0)).ToArray();
        state.Entities[owner] = state.Entities[owner].WithField("buffBar/children", StateValue.References(sorted));
        for (var i = 0; i < buffs.Length; i++) if (state.Entities[buffs[i]].Fields["ui/sortingPresent"].AsBoolean()) state.Entities[buffs[i]] = state.Entities[buffs[i]].WithField("ui/sortingOrder", StateValue.Int32(-i));
    }
}
