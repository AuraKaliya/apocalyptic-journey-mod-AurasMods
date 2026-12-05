using System;
using System.Collections.Generic;
using Aura.Core.Replay.LegacyV17.Contract;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI.Component;

namespace Aura.Core.Replay.LegacyV17.Native;

internal static class V17NativeCard
{
    private static readonly string[] BurnPaths={"Front/icon","Back/background","Front/background","Front/FrontBack","Front/Icons/Ench/Item"};
    internal static void Apply(Transform root,ReplayVisibleCardStateV17 state,ReplayCardDescriptorV17 card)
    {
        if(!string.IsNullOrEmpty(card.DynamicEffectId))throw new InvalidOperationException("原动态卡材质未携带可验证的渲染器："+card.DynamicEffectId);
        string frame=string.IsNullOrEmpty(card.ResolvedSkinFrameResourcePath)?card.FrameResourcePath:card.ResolvedSkinFrameResourcePath;
        Set(root.Find("Front/FrontBack"),card.FrameAssetSha256,frame,"原牌框");
        Set(root.Find("Front/icon"),card.ArtworkAssetSha256,card.IconResourcePath,"原牌图");
        if(!string.IsNullOrEmpty(card.ResolvedSkinBackgroundResourcePath))Set(root.Find("Front/background"),"",card.ResolvedSkinBackgroundResourcePath,"原牌底");
        Text(root,"Front/字体/nameTxt",!string.IsNullOrEmpty(state.RenderedName)?state.RenderedName:card.Name);
        Text(root,"Front/字体/msgTxt",!string.IsNullOrEmpty(state.RenderedDescription)?state.RenderedDescription:card.Description);
        root.Find("Front/cost/cost")?.GetComponent<TMP_Text>()?.SetCardCostText(state.DisplayedCost.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var ench=root.Find("Front/Icons/Ench");ench?.gameObject.SetActive(!string.IsNullOrEmpty(state.EnchantIconResourcePath));
        if(!string.IsNullOrEmpty(state.EnchantIconResourcePath))Set(root.Find("Front/Icons/Ench/Item"),"",state.EnchantIconResourcePath,"原附魔");
    }
    private static void Text(Transform root,string path,string? text)
    {var target=root.Find(path)?.GetComponent<TMP_Text>();if(target!=null)target.text=text??"";}
    private static void Set(Transform node,string hash,string path,string label)
    {
        if(node==null)throw new InvalidOperationException("原预制体缺少"+label+"节点。");
        Sprite? sprite=!string.IsNullOrEmpty(hash)?V17OriginalArt.Embedded(hash):ReplayResourceResolverV17.Sprite(path);
        if(node.TryGetComponent<Image>(out var image))
        {if(sprite==null)throw new InvalidOperationException(label+"缺少 Sprite "+path);image.sprite=sprite;return;}
        if(!node.TryGetComponent<MeshRenderer>(out var mesh))throw new InvalidOperationException("原预制体无法显示"+label);
        Texture? texture=sprite!=null?sprite.texture:V17NativeResources.Load<Texture>(path,true)??V17NativeResources.Load<Texture>(path,false);
        if(texture==null)throw new InvalidOperationException(label+"缺失 "+path);
        var props=new MaterialPropertyBlock();mesh.GetPropertyBlock(props);props.SetTexture("_MainTex",texture);mesh.SetPropertyBlock(props);
    }
    internal static void PrepareBurn(Transform root)
    {
        var template=V17NativeResources.Load<Material>("Material/CardBurn",true)??V17NativeResources.Load<Material>("Material/CardBurn",false)??throw new InvalidOperationException("缺原焚毁材质。");
        var owned=root.gameObject.AddComponent<V17CardMaterials>();
        foreach(string path in BurnPaths)
        {
            var mesh=root.Find(path)?.GetComponent<MeshRenderer>();if(mesh==null)continue;
            var props=new MaterialPropertyBlock();mesh.GetPropertyBlock(props);
            var material=new Material(template){mainTexture=props.GetTexture("_MainTex")??mesh.sharedMaterial?.mainTexture};material.SetFloat("_Fade",50);
            mesh.sharedMaterial=material;owned.Items.Add(material);
        }
    }
    internal static void SetBurnFade(Transform card,float fade)
    {
        var owned=card.GetComponent<V17CardMaterials>();if(owned==null)return;
        foreach(var material in owned.Items)if(material!=null&&material.HasProperty("_Fade"))material.SetFloat("_Fade",fade);
    }
}
internal sealed class V17CardMaterials:MonoBehaviour
{
    internal readonly List<Material> Items=new();
    private void OnDestroy(){foreach(var item in Items)if(item!=null)UnityEngine.Object.Destroy(item);Items.Clear();}
}
