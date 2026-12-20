using System;
using System.Collections.Generic;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Core.GUI;

/// <summary>One verified bundle for books and embedded summaries. The host owns its lifetime.</summary>
internal sealed class PrefabPool : IDisposable
{
    private readonly Func<string,string,byte[]> read;
    private readonly Action<string> log;
    private readonly Dictionary<(string Provider,string Bundle),AssetBundle> volumes=new();
    private readonly Dictionary<(string Provider,string Bundle,string Asset),GameObject> assets=new();
    internal PrefabPool(Func<string,string,byte[]> read,Action<string> log){this.read=read;this.log=log;}
    internal GameObject Get(string provider,string bundle,string path)
    {
        var address=(provider,bundle,path);
        if(assets.TryGetValue(address,out var cached)&&cached!=null)return cached;
        var key=(provider,bundle);
        if(!volumes.TryGetValue(key,out var pack)||pack==null)
        {
            pack=AssetBundle.LoadFromMemory(read(provider,bundle));
            if(pack==null)throw new InvalidOperationException("Missing GUI bundle "+bundle);
            volumes[key]=pack;
        }
        var prefab=pack.LoadAsset<GameObject>(path);
        if(prefab==null||prefab.activeSelf||prefab.transform is not RectTransform)
            throw new InvalidOperationException("Invalid GUI prefab "+path);
        assets[address]=prefab;
        Diag.For(log,"gui.template.loaded")?.Write(("provider",provider),("resource",bundle));
        return prefab;
    }
    // Interactive templates are only mounted for their owner. The passive publication path below
    // still rejects all input components, including Buttons with no persistent calls.
    internal (GameObject Prefab,Dictionary<string,Sprite> Palette,TextAsset? Placements) Panel(string provider,PanelSheet sheet)
    {
        var prefab=Get(provider,sheet.Bundle,sheet.Prefab);
        PanelSurface.ValidatePrefab(prefab);
        var palette=new Dictionary<string,Sprite>(StringComparer.Ordinal);
        foreach(var sprite in volumes[(provider,sheet.Bundle)].LoadAssetWithSubAssets<Sprite>(sheet.Palette))
            palette.Add(sprite.name,sprite);
        return (prefab,palette,volumes[(provider,sheet.Bundle)].LoadAsset<TextAsset>(System.IO.Path.ChangeExtension(sheet.Palette,".bytes")));
    }
    internal bool Draw(Transform parent,ViewComponent node,LayoutElement size)
    {
        var template=node.Template!;
        var spec=template.Spec;
        GameObject? instance=null;
        try
        {
            var prefab=Get(template.Registration.Provider,spec.Bundle,spec.Prefab);
            // Published summaries cannot bring their own listeners or scripts into a consumer's view.
            foreach(var component in prefab.GetComponentsInChildren<UnityEngine.Component>(true))
                if(!PanelSurface.Passive(component))
                    throw new InvalidOperationException("Unsupported component in passive prefab");
            var font=parent.GetComponentInParent<Canvas>()?.GetComponentInChildren<TMP_Text>(true)?.font;
            instance=Object.Instantiate(prefab,parent,false);
            var rect=(RectTransform)instance.transform;
            var dimensions=rect.sizeDelta;
            if(dimensions.x<=0||dimensions.y<=0)throw new InvalidOperationException("Invalid card size");
            size.minHeight=size.preferredHeight=dimensions.y;
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,.5f);rect.anchoredPosition=Vector2.zero;
            var resize=instance.AddComponent<FitPassiveCard>();
            resize.Set(rect,dimensions);
            foreach(var graphic in instance.GetComponentsInChildren<Graphic>(true))graphic.raycastTarget=false;
            for(int i=0;i<spec.Slots.Count;i++)
            {
                var label=rect.Find(spec.Slots[i])?.GetComponent<TMP_Text>();
                if(label==null)throw new InvalidOperationException("Missing text slot "+spec.Slots[i]);
                if(font!=null)label.font=font;
                label.richText=false;label.text=node.Values[i];
            }
            instance.SetActive(true);return true;
        }
        catch(Exception ex)
        {
            if(instance!=null)Object.Destroy(instance);
            Diag.For(log,"gui.template.unavailable")?.Write(("provider",template.Registration.Provider),("view",spec.Id),("reason",ex.GetBaseException()));
            return false;
        }
    }
    public void Dispose()
    {
        assets.Clear();
        foreach(var pack in volumes.Values)if(pack!=null)pack.Unload(true);
        volumes.Clear();
    }
}

internal sealed class FitPassiveCard : MonoBehaviour
{
    private RectTransform? rect;
    private Vector2 size;
    internal void Set(RectTransform current,Vector2 dimensions){rect=current;size=dimensions;OnRectTransformDimensionsChange();}
    private void OnRectTransformDimensionsChange()
    {
        if(rect==null||rect.parent is not RectTransform host||host.rect.width<=0)return;
        float factor=Mathf.Min(1,host.rect.width/size.x);
        if(!Mathf.Approximately(rect.localScale.x,factor))rect.localScale=Vector3.one*factor;
    }
}
