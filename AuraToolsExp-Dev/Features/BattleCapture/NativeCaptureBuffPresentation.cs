using System;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using UnityEngine;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    private void CaptureAttachedEffectPresentation(object status, Dictionary<string, StateValue> fields)
    {
        var root = ReadField(status, "effectListObj") as GameObject;
        fields["ui/effects/present"] = StateValue.Boolean(root != null); if (root == null) return;
        fields["ui/effects/active"] = StateValue.Boolean(root.activeSelf);
        var content = root.transform.Find("ViewPort/List"); var template = content == null ? null : content.Find("Item");
        fields["ui/effects/contentPresent"] = StateValue.Boolean(content != null); fields["ui/effects/templatePresent"] = StateValue.Boolean(template != null);
        fields["ui/effects/rows"] = StateValue.Int32(content == null ? 0 : content.Cast<Transform>().Count(c => c.name != "Item"));
        if (template != null) fields["ui/effects/templateBehaviours"] = StateValue.Text(string.Join("\n", template.GetComponentsInChildren<MonoBehaviour>(true).Select(c => c == null ? "missing-script" : c.GetType().FullName).OrderBy(n => n, StringComparer.Ordinal)));
    }
    private void CaptureBuffPresentation(object value, Dictionary<string, StateValue> fields)
    {
        var buff = value as BuffItem; if (buff == null) return;
        var renderer = ReadField(buff, "iconRenderer") as SpriteRenderer;
        fields["ui/iconPresent"] = StateValue.Boolean(renderer != null);
        fields["ui/materialPresent"] = StateValue.Boolean(renderer != null && renderer.sharedMaterial != null);
        var block = ReadField(buff, "glowPropertyBlock") as MaterialPropertyBlock;
        fields["ui/glowPresent"] = StateValue.Boolean(block != null);
        if (block != null) fields["ui/glow"] = StateValue.Float32(block.GetFloat(Shader.PropertyToID("_GlowIntensity")));
        var level = buff.transform.Find("Content/Level")?.GetComponent<TMPro.TMP_Text>();
        fields["ui/levelPresent"] = StateValue.Boolean(level != null);
        if (level != null) PutScalar(fields, "ui/levelText", ReadField(level, "m_text"));
        var display = ReadField(buff, "keywordDisplay"); var shown = display == null ? null : ReadField(display, "OnShow") as Delegate;
        fields["ui/tooltipAttached"] = StateValue.Boolean(shown != null && shown.GetInvocationList().Any(d => ReferenceEquals(d.Target, buff) && d.Method.Name == "UpdateTooltip"));
        var effects = ReadField(buff, "effectList"); var changed = effects == null ? null : ReadField(effects, "CollectionChanged") as Delegate;
        fields["ui/effectsSubscribed"] = StateValue.Boolean(changed != null);
        var sorting = buff.GetComponent<UnityEngine.Rendering.SortingGroup>();
        fields["ui/sortingPresent"] = StateValue.Boolean(sorting != null);
        if (sorting != null) fields["ui/sortingOrder"] = StateValue.Int32(sorting.sortingOrder);
    }
}
