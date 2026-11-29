using System;
using System.Collections.Generic;
using System.Linq;
using AuraSkin.Shared.Mechanics;
using UnityEngine;
using UnityEngine.UI;

namespace AuraSkin.Shared.Hooks;

internal sealed class SkinImageBinding : MonoBehaviour
{
    private static readonly List<WeakReference<SkinImageBinding>> Bindings = new();
    private Image image = null!;
    private DataConfig career = null!;
    private string field = "";
    private string boundCareerId = "";
    private string instanceId = "";
    private bool nativeSize;
    private Sprite? baseline;
    private Sprite? applied;
    private Vector2 baselineSize;

    internal static void Bind(Image image, DataConfig career, string field, string instanceId, bool nativeSize, bool nativeAssigned = false)
    {
        var binding = image.GetComponent<SkinImageBinding>();
        if (binding == null)
        {
            binding = image.gameObject.AddComponent<SkinImageBinding>();
            binding.image = image;
            Bindings.Add(new WeakReference<SkinImageBinding>(binding));
        }
        var careerId = SkinRuntime.CareerId(career);
        if (nativeAssigned || !string.Equals(binding.boundCareerId, careerId, StringComparison.OrdinalIgnoreCase)
            || binding.field != field || binding.instanceId != instanceId
            || binding.applied == null || image.sprite != binding.applied)
        {
            binding.baseline = image.sprite;
            binding.baselineSize = image.rectTransform.sizeDelta;
        }
        binding.career = career;
        binding.boundCareerId = careerId;
        binding.field = field;
        binding.instanceId = instanceId;
        binding.nativeSize = nativeSize;
        binding.Refresh();
    }

    internal static void RefreshAll()
    {
        foreach (var weak in Bindings.ToArray())
        {
            if (!weak.TryGetTarget(out var binding) || binding == null) { Bindings.Remove(weak); continue; }
            if (binding.gameObject.activeInHierarchy) binding.Refresh();
        }
    }

    private void Refresh()
    {
        if (image == null || career == null) return;
        var sprite = SkinRuntime.LoadSelectedSprite(career, field, instanceId);
        if (sprite == null) { Restore(); return; }
        image.sprite = applied = sprite;
        if (nativeSize) image.SetNativeSize();
    }

    private void Restore()
    {
        if (image != null && applied != null && image.sprite == applied)
        {
            image.sprite = baseline;
            if (nativeSize) image.rectTransform.sizeDelta = baselineSize;
        }
        applied = null;
    }

    private void OnEnable() => Refresh();
    private void OnDisable() => Restore();
}
