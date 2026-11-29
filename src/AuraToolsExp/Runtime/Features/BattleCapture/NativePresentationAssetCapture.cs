using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal static class NativePresentationAssetCapture
{
    private static Dictionary<string, StateValue> Describe(GameObject? prefab, Material? material)
    {
        var fields = new Dictionary<string, StateValue> { ["presentation/buffPrefab/available"] = StateValue.Boolean(prefab != null), ["presentation/buffMaterial/available"] = StateValue.Boolean(material != null) };
        if (prefab == null) return fields;
        var image = prefab.transform.Find("Content/Image"); var level = prefab.transform.Find("Content/Level"); var sorting = prefab.GetComponent<UnityEngine.Rendering.SortingGroup>();
        fields["presentation/buffPrefab/icon"] = StateValue.Boolean(image != null && image.GetComponent<SpriteRenderer>() != null);
        fields["presentation/buffPrefab/level"] = StateValue.Boolean(level != null && level.GetComponent<TMPro.TMP_Text>() != null);
        fields["presentation/buffPrefab/sorting"] = StateValue.Boolean(sorting != null);
        if (sorting != null) fields["presentation/buffPrefab/sortingOrder"] = StateValue.Int32(sorting.sortingOrder);
        fields["presentation/buffPrefab/behaviours"] = StateValue.Text(string.Join("\n", prefab.GetComponentsInChildren<MonoBehaviour>(true).Where(c => c != null).Select(c => c.GetType().FullName).OrderBy(n => n, StringComparer.Ordinal)));
        return fields;
    }
    internal static JObject Export()
    {
        // Explicit rule export may resolve static assets, without instantiating scene objects.
        // Ordinary battle snapshots never call this static-asset resolver.
        var fields = Describe(ResourceLoader.Load("UI/BuffItem") as GameObject, ResourceLoader.Load<Material>("Material/BuffIcon"));
        var grave = ResourceLoader.Load<GameObject>("Effects/PlayerDeath/预制体/PlayerDeathGrave"); var animator = grave == null ? null : grave.GetComponent<Animator>();
        fields["presentation/gravePrefab/available"] = StateValue.Boolean(grave != null && animator != null && grave.GetComponent<SpriteRenderer>() != null);
        var clips = animator == null || animator.runtimeAnimatorController == null ? Array.Empty<AnimationClip>() : animator.runtimeAnimatorController.animationClips;
        foreach (var phase in new[] { "enter", "revive" })
        {
            var clip = clips.FirstOrDefault(c => c.name.IndexOf(phase, StringComparison.OrdinalIgnoreCase) >= 0);
            var duration = clip == null || animator == null || animator.speed <= 0 ? 5f : clip.length / animator.speed;
            fields["presentation/gravePrefab/" + phase + "Bits"] = StateValue.Int32(BitConverter.ToInt32(BitConverter.GetBytes(duration), 0));
        }
        return new JObject { ["schema"] = "aura.presentation-assets.v1", ["fields"] = new JObject(fields.Select(p => new JProperty(p.Key, p.Value.Kind switch {
            StateValueKind.Boolean => (JToken)new JValue(p.Value.AsBoolean()), StateValueKind.Int32 => new JValue(p.Value.AsInt32()), _ => new JValue(p.Value.AsText()) }))) };
    }
}
