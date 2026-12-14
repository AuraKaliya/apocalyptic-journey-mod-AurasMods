using System;
using System.Collections.Generic;
using Aura.Core.Presentation.Media;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    internal Func<string,ResourceLease<Sprite>>? LeaseIntentIcon;
    internal ResourceLease<Sprite>? IntentIcon(string path)
    {
        if(string.IsNullOrWhiteSpace(path))return null;
        try { return LeaseIntentIcon?.Invoke(path); }
        catch(Exception error)
        {
            Diag.For(log,"companion.intent-icon-unavailable")?.Write(("path",path),("reason",error.GetBaseException()));
            return null;
        }
    }
}

internal sealed partial class NativeCompanions
{
    private readonly HashSet<NativeIntentImage> intentImages=new();

    // A slot hidden by ShowAction(false) does not receive OnDisable a second time on reset.
    private static void IntentSlotsReset(OtherObj __instance)
    {
        if(active==null||active.intentImages.Count==0||__instance?.Status?.actionObj is not {} slots)return;
        foreach(var slot in slots)
        {
            if(slot==null)continue;
            foreach(var binding in slot.GetComponentsInChildren<NativeIntentImage>(true))
                if(active.intentImages.Contains(binding))binding.ReleaseIfCleared();
        }
    }

    private void DrawIntentIcon(Transform slot,KeywordDisplay display,string path,string fallback)
    {
        var image=slot.GetComponent<Image>();
        var binding=slot.GetComponent<NativeIntentImage>()??slot.gameObject.AddComponent<NativeIntentImage>();
        binding.Show(intentImages,image,display,world.IntentIcon(path)??world.IntentIcon(fallback));
    }
}

/// <summary>The host can replace one icon, hide a valid plan temporarily, or reset all four slots.</summary>
internal sealed class NativeIntentImage : MonoBehaviour
{
    private HashSet<NativeIntentImage>? owner;
    private ResourceLease<Sprite>? lease;
    private Image? image;
    private KeywordDisplay? display;

    internal void Show(HashSet<NativeIntentImage> images,Image target,KeywordDisplay label,ResourceLease<Sprite>? next)
    {
        Release();
        if(next==null){target.sprite=null;return;}
        owner=images;owner.Add(this);
        image=target;display=label;lease=next;
        try
        {
            target.sprite=next.Value;
            target.RegisterDirtyVerticesCallback(CheckSource);
        }
        catch { Release();throw; }
    }

    private void CheckSource()
    {
        if(lease!=null&&(!lease.Active||image==null||!ReferenceEquals(image.sprite,lease.Value)))Release();
    }
    private void OnEnable()=>CheckSource();
    private void OnDisable()=>ReleaseIfCleared();
    internal void ReleaseIfCleared()
    {
        // ResetActionObj clears the title before hiding. Temporary hiding preserves it.
        if(display==null||string.IsNullOrEmpty(display.text))Release();
    }
    private void OnDestroy()=>Release();

    internal void Release()
    {
        var prior=lease;
        if(prior==null)return;
        lease=null;
        owner?.Remove(this);owner=null;display=null;
        var target=image;image=null;
        try
        {
            if(target==null)return;
            target.UnregisterDirtyVerticesCallback(CheckSource);
            if(prior.Active&&ReferenceEquals(target.sprite,prior.Value))target.sprite=null;
        }
        finally { prior.Dispose(); }
    }
}
