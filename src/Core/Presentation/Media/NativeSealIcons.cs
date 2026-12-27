using System;
using System.Collections.Generic;
using System.Globalization;
using Data.Save;
using UnityEngine;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    // Keep the supplied sprite untouched. A seal may also be used as a full-size buff.
    private readonly SealIconLayout seals=new();
    internal static float SealFill(string? value) =>
        float.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out float scale)&&scale>0&&scale<=1?scale:1;
    private static float SealFillOf(DataConfig? data) =>
        data!=null&&data.Type==DataType.EnchTag&&data.data.TryGetValue("AuraIconFill",out string value)?SealFill(value):1;
    private static void SealEntry(DictEnchItem __instance,DataConfig __0)=>Guard(h=>
    {
        if(__instance==null)return;
        float fill=SealFillOf(__0);
        foreach(string path in new[]{"Normal/Icon","Highlighted/Icon","Pressed/Icon"})
            h.seals.Scale(__instance.transform.Find(path),fill);
    });
    private static void SealShop(ShopItem __instance)=>Guard(h=>
    {
        if(__instance==null||(__instance.ItemType!="EnchTag"&&!h.seals.HasChanges))return;
        var fill=SealFillOf(__instance.dataConfig);
        if(fill<1&&__instance.itemIcon!=null)
        {
            // ShopItem uses SetNativeSize(), unlike the dictionary and card sockets.
            var rect=__instance.itemIcon.rect;
            float edge=Math.Max(rect.width,rect.height);
            if(edge>0)fill=130f*fill/edge;
        }
        h.seals.Scale(__instance.transform.Find("Item/Normal/Icon"),fill);
        h.seals.Scale(__instance.transform.Find("Item/Highlight/Icon"),fill);
    });
    private static float AttachedSeal(DataConfig? card)
    {
        if(card==null||string.IsNullOrEmpty(card.InstanceID)||RoleTable.Instance?.enchasedDict==null||
            !RoleTable.Instance.enchasedDict.TryGetValue(card.InstanceID,out var seal))return 1;
        return SealFillOf(seal);
    }
    private void SealOnCard(Transform face,DataConfig card)
    {
        float fill=AttachedSeal(card);
        if(fill!=1||seals.HasChanges)seals.Scale(face.Find("Front/Icons/Ench/Item"),fill);
    }
    private static void SealRow(Witch.UI.Window.Item __instance)=>Guard(h=>
    {
        if(__instance!=null&&__instance.transform.Find("Ench") is RectTransform icon)
            h.seals.FitRow(icon,__instance.transform.Find("Mask") as RectTransform,AttachedSeal(__instance.dataConfig));
    });
}

internal sealed class SealIconLayout
{
    private readonly Dictionary<Transform,Placement> changes=new();
    internal bool HasChanges=>changes.Count!=0;
    internal void FitRow(RectTransform icon,RectTransform? thumbnail,float fill)
    {
        if(fill==1||thumbnail==null){Scale(icon,1);return;}
        // The large socket is offset for transparent margins on native art. Fit the ink
        // inside the card thumbnail, whose right and bottom edges vary between row types.
        var bounds=thumbnail.rect;
        var fit=CompactSeal(fill,Math.Max(icon.rect.width,icon.rect.height),bounds.width,bounds.height);
        var center=thumbnail.localPosition+new Vector3(bounds.xMax-fit.Inset,bounds.yMin+fit.Inset);
        Scale(icon,fit.Scale,center);
    }
    internal static (float Scale,float Inset) CompactSeal(float fill,float socket,float width,float height)
    {
        float edge=fill*Math.Min(width,height);
        return (socket>0?edge/socket:fill,edge*.5f);
    }
    private readonly struct Placement
    {
        private readonly Vector3 original,fitted;
        private readonly Vector2? anchor,applied;
        internal Placement(Transform target,float factor,Vector3? center)
        {
            original=target.localScale;
            fitted=new Vector3(original.x*factor,original.y*factor,original.z);
            anchor=applied=null;
            if(center.HasValue&&target is RectTransform rect)
            {
                anchor=rect.anchoredPosition;
                rect.localPosition=new Vector3(center.Value.x,center.Value.y,rect.localPosition.z);
                applied=rect.anchoredPosition;
            }
            target.localScale=fitted;
        }
        internal void Restore(Transform target)
        {
            if(target.localScale==fitted)target.localScale=original;
            if(anchor.HasValue&&target is RectTransform rect&&rect.anchoredPosition==applied)
                rect.anchoredPosition=anchor.Value;
        }
    }
    internal void Scale(Transform target,float factor,Vector3? center=null)
    {
        if(target==null)return;
        if(changes.Remove(target,out var saved))saved.Restore(target);
        if(factor==1&&!center.HasValue)return;
        if(changes.Count>=32)
        {
            foreach(var key in new List<Transform>(changes.Keys))if(key==null)changes.Remove(key!);
        }
        changes[target]=new Placement(target,factor,center);
    }
    internal void Restore()
    {
        foreach(var entry in changes)
            if(entry.Key!=null)entry.Value.Restore(entry.Key);
        changes.Clear();
    }
}
