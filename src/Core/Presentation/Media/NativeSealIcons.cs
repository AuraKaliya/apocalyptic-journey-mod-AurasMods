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
    private readonly Dictionary<Transform,(Vector3 Original,Vector3 Applied)> sealSizes=new();
    internal static float SealFill(string? value) =>
        float.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out float scale)&&scale>0&&scale<=1?scale:1;
    private static float SealFillOf(DataConfig? data) =>
        data!=null&&data.Type==DataType.EnchTag&&data.data.TryGetValue("AuraIconFill",out string value)?SealFill(value):1;
    private static void SealEntry(DictEnchItem __instance,DataConfig __0)=>Guard(h=>
    {
        if(__instance==null)return;
        float fill=SealFillOf(__0);
        foreach(string path in new[]{"Normal/Icon","Highlighted/Icon","Pressed/Icon"})
            h.ScaleSeal(__instance.transform.Find(path),fill);
    });
    private static void SealShop(ShopItem __instance)=>Guard(h=>
    {
        if(__instance==null||(__instance.ItemType!="EnchTag"&&h.sealSizes.Count==0))return;
        var fill=SealFillOf(__instance.dataConfig);
        if(fill<1&&__instance.itemIcon!=null)
        {
            // ShopItem uses SetNativeSize(), unlike the dictionary and card sockets.
            var rect=__instance.itemIcon.rect;
            float edge=Math.Max(rect.width,rect.height);
            if(edge>0)fill=130f*fill/edge;
        }
        h.ScaleSeal(__instance.transform.Find("Item/Normal/Icon"),fill);
        h.ScaleSeal(__instance.transform.Find("Item/Highlight/Icon"),fill);
    });
    private void SealOnCard(Transform face,DataConfig card)
    {
        float fill=1;
        if(!string.IsNullOrEmpty(card.InstanceID)&&RoleTable.Instance?.enchasedDict!=null&&
            RoleTable.Instance.enchasedDict.TryGetValue(card.InstanceID,out var seal))fill=SealFillOf(seal);
        if(fill!=1||sealSizes.Count!=0)ScaleSeal(face.Find("Front/Icons/Ench/Item"),fill);
    }
    private void ScaleSeal(Transform target,float factor)
    {
        if(target==null)return;
        if(sealSizes.TryGetValue(target,out var saved))
        {
            if(target.localScale==saved.Applied)target.localScale=saved.Original;
            sealSizes.Remove(target);
        }
        if(factor==1)return;
        if(sealSizes.Count>=32)
        {
            foreach(var key in new List<Transform>(sealSizes.Keys))if(key==null)sealSizes.Remove(key!);
        }
        var original=target.localScale;
        var fitted=new Vector3(original.x*factor,original.y*factor,original.z);
        sealSizes[target]=(original,fitted);
        target.localScale=fitted;
    }
    private void RestoreSeals()
    {
        foreach(var entry in sealSizes)
            if(entry.Key!=null&&entry.Key.localScale==entry.Value.Applied)entry.Key.localScale=entry.Value.Original;
        sealSizes.Clear();
    }
}
