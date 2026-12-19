using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private sealed class MaterialUse
    {
        internal Action? ReturnBundle;
        internal Material? Owned,Original;
        internal int TargetId;
        internal MeshRenderer? Mesh;
        internal Image? Graphic,Overlay;
        internal Texture? LastTexture;
        internal Vector2 BaseScale,BaseOffset;
    }
    private readonly HashSet<MaterialUse> previewMaterials=new();
    private readonly Dictionary<int,MaterialUse> activeMaterials=new();
    private static Material? CardBaseMaterial(MeshRenderer target)
    {
        if(current!=null&&current.activeMaterials.TryGetValue(target.GetInstanceID(),out var use)&&target.sharedMaterial==use.Owned)return use.Original;
        return target.sharedMaterial;
    }
    private static void UpdateCardMaterialTexture(MeshRenderer? mesh,Image? graphic)
    {
        var target=(UnityEngine.Object?)mesh??graphic;
        if(target==null||current==null||!current.activeMaterials.TryGetValue(target.GetInstanceID(),out var use)||use.Owned==null)return;
        if(mesh!=null&&mesh.sharedMaterial!=use.Owned||graphic!=null&&(use.Overlay?use.Overlay:graphic).material!=use.Owned)return;
        if(use.Overlay&&graphic!=null)use.Overlay!.sprite=graphic.overrideSprite;
        var next=mesh!=null?use.Original?.mainTexture:graphic?.overrideSprite?.texture;
        if(next!=null&&use.Owned.mainTexture==use.LastTexture){use.Owned.mainTexture=next;use.LastTexture=next;}
    }
    private bool MakeCardMaterial(Aura.Core.Api.Hosting.ScopeRef scope,string subject,MediaService.Asset option,CardMaterialStyle style,
        bool mesh,Texture underlying,Texture effect,out MaterialUse use,out string reason,CardTryOn? trial=null)
    {
        use=new MaterialUse();reason="";
        try
        {
            var file=media.CardMaterialFile(scope,option,style);
            if(!file.IsSuccess){reason=file.Error.Message;return false;}
            var values=media.MaterialValueMap(scope,subject,option.Id,trial);
            if(!values.IsSuccess){reason=values.Error.Message;return false;}
            var entry=effectBundles.Open(file.Value,style.Bundle.Sha256);
            use.ReturnBundle=entry.Release;
            string name=mesh?style.MeshMaterial:style.UiMaterial;
            var source=entry.Bundle.LoadAsset<Material>(name);
            if(source==null)
            {
                string key=Path.GetFileNameWithoutExtension(name);
                var names=entry.Bundle.GetAllAssetNames().Where(n=>n.EndsWith(".mat",StringComparison.OrdinalIgnoreCase)&&
                    Path.GetFileNameWithoutExtension(n).Equals(key,StringComparison.OrdinalIgnoreCase)).ToArray();
                if(names.Length==1)source=entry.Bundle.LoadAsset<Material>(names[0]);
            }
            string pass=mesh?style.MeshPass:style.UiPass;
            if(source==null||source.shader==null||!source.shader.isSupported||source.shader.name=="Hidden/InternalErrorShader"||source.passCount<1||
                pass.Length>0&&source.FindPass(pass)<0||style.PipelineTag.Length>0&&
                (!UnityEngine.Rendering.GraphicsSettings.isScriptableRenderPipelineEnabled||source.GetTag("RenderPipeline",false,"")!=style.PipelineTag))
                throw new InvalidDataException("游戏当前的渲染管线未提供这份原材质或声明的渲染通道。");
            if(!source.HasProperty("_MainTex")||!source.HasProperty(style.TextureProperty)||values.Value.Keys.Concat(style.Colors.Keys).Any(key=>!source.HasProperty(key)))
                throw new InvalidDataException("实际材质缺少声明的贴图、颜色或数值属性。");
            var copy=use.Owned=new Material(source){name="Aura.CardMaterial."+option.Id};
            foreach(var pair in values.Value)copy.SetFloat(pair.Key,pair.Value);
            if(trial!=null)
            {
                if(trial.Paused)
                    foreach(string property in values.Value.Keys.Where(k=>k.EndsWith("Speed",StringComparison.Ordinal)))
                        copy.SetFloat(property,0);
            }
            foreach(var pair in style.Colors){ColorUtility.TryParseHtmlString(pair.Value,out var c);copy.SetColor(pair.Key,c);}
            copy.SetTexture(style.TextureProperty,effect);copy.mainTexture=underlying;use.LastTexture=underlying;
            return true;
        }
        catch(Exception e){reason=e.GetBaseException().Message;ReleaseCardMaterial(use);return false;}
    }
    private static void BindCardSurface(MaterialUse use,Image picture,CardMaterialStyle style)
    {
        use.Graphic=picture;use.Original=picture.material;
        if(style.Layer!=CardMaterialLayer.Frame){picture.material=use.Owned;return;}
        // A transparent, unsupported or clipped foil pass must leave the host frame readable.
        var layer=new GameObject("Aura.FrameEffect",typeof(RectTransform),typeof(LayoutElement),typeof(Image));
        layer.GetComponent<LayoutElement>().ignoreLayout=true;
        var rect=(RectTransform)layer.transform;rect.SetParent(picture.transform,false);rect.SetAsFirstSibling();
        rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;
        var overlay=use.Overlay=layer.GetComponent<Image>();overlay.raycastTarget=false;
        overlay.type=picture.type;overlay.preserveAspect=picture.preserveAspect;overlay.color=picture.color;
        overlay.sprite=picture.overrideSprite;overlay.material=use.Owned;
    }
    private void ReleaseCardMaterial(MaterialUse use)
    {
        if(activeMaterials.TryGetValue(use.TargetId,out var assigned)&&ReferenceEquals(assigned,use))activeMaterials.Remove(use.TargetId);
        if(use.Mesh!=null)
        {
            if(use.Owned!=null&&use.Mesh.sharedMaterial==use.Owned)
            {
                if(use.Original!=null)
                {
                    if(use.Owned.mainTexture!=use.LastTexture)use.Original.mainTexture=use.Owned.mainTexture;
                    if(use.Owned.mainTextureScale!=use.BaseScale&&use.Original.mainTextureScale==use.BaseScale)
                        use.Original.mainTextureScale=use.Owned.mainTextureScale;
                    if(use.Owned.mainTextureOffset!=use.BaseOffset&&use.Original.mainTextureOffset==use.BaseOffset)
                        use.Original.mainTextureOffset=use.Owned.mainTextureOffset;
                }
                use.Mesh.sharedMaterial=use.Original;
            }
        }
        if(use.Overlay!=null){use.Overlay.enabled=false;UnityEngine.Object.Destroy(use.Overlay.gameObject);}
        if(use.Graphic!=null)
        {
            if(use.Graphic.material==use.Owned)use.Graphic.material=use.Original==use.Graphic.defaultMaterial?null:use.Original;
        }
        if(use.Owned!=null){UnityEngine.Object.Destroy(use.Owned);use.Owned=null;}
        previewMaterials.Remove(use);
        var release=use.ReturnBundle;use.ReturnBundle=null;
        release?.Invoke();
    }
    internal Action? ApplyCardMaterial(ScopeRef scope,string subject,MediaService.Asset asset,Image picture,Sprite effect,CardTryOn? trial=null)
    {
        var plan=media.MaterialStyle(asset);
        if(plan==null||!scopes.IsLive(scope)||!owner.HasLocalPlayer||!picture||!picture.sprite||!effect)return null;
        if(!MakeCardMaterial(scope,subject,asset,plan,false,picture.sprite.texture,effect.texture,out var use,out var reason,trial))
        {Diag.For(log,"presentation.card-material-preview-unavailable")?.Write(("reason",reason));return null;}
        previewMaterials.Add(use);
        BindCardSurface(use,picture,plan);
        return ()=>ReleaseCardMaterial(use);
    }
    private Action? PreviewCardMaterial(ScopeRef scope,string subject,MediaService.Asset asset,Image picture,Sprite effect)
    {
        var style=media.MaterialStyle(asset);if(style==null||!scopes.IsLive(scope)||!owner.HasLocalPlayer)return null;
        var card=bound.Values.FirstOrDefault(b=>b.Slot==PresentationSlot.CardFrame&&b.Subject==subject&&b.Node!=null&&b.Node.gameObject.activeInHierarchy);
        var node=style.Layer==CardMaterialLayer.Frame?card?.Node:card?.Node.parent?.Find("background");
        Sprite? image=node?.GetComponent<Image>()?.overrideSprite;Sprite? owned=null;
        if(node?.GetComponent<MeshRenderer>() is MeshRenderer renderer&&CardBaseMaterial(renderer)?.mainTexture is Texture2D real)
            image=owned=Sprite.Create(real,new Rect(0,0,real.width,real.height),Vector2.one*.5f);
        if(image==null&&style.Layer==CardMaterialLayer.Frame)image=NativeMediaSource.Sprite("Icon/CardTemplate/NewTemplate/铜卡");
        if(image==null)return null;
        if(!MakeCardMaterial(scope,subject,asset,style,false,image.texture,effect.texture,out var use,out var reason))
        {if(owned!=null)UnityEngine.Object.Destroy(owned);Diag.For(log, "presentation.card-material-preview-unavailable")?.Write(("reason", reason));return null;}
        previewMaterials.Add(use);
        picture.sprite=image;BindCardSurface(use,picture,style);
        return ()=>{ReleaseCardMaterial(use);if(owned!=null)UnityEngine.Object.Destroy(owned);};
    }
    private void PrepareCardMaterial(Binding b,MediaService.Asset asset,string lease,Func<bool> currentSelection,Action<bool> finished)
    {
        var plan=media.MaterialStyle(asset);var front=b.Node.parent;if(plan==null||front==null){finished(false);return;}
        var paper=front.Find("background");bool mesh=paper!=null&&paper.GetComponent<MeshRenderer>()!=null;
        var node=plan.Layer==CardMaterialLayer.Frame?b.Node:paper;if(node==null){finished(false);return;}
        var image=mesh?null:node.GetComponent<Image>();
        var renderer=mesh?node.GetComponent<MeshRenderer>():null;
        if(image==null&&renderer==null){finished(false);return;}
        var original=mesh?renderer!.material:image!.material;
        player.Probe(asset,lease,ok=>{
            if(b.Exit!=null||b.Lease!=lease||b.Node==null||b.Node.parent!=front||node==null||!node.gameObject.activeInHierarchy||
                !owner.HasLocalPlayer||profile!=owner.LocalPlayer.Id||!scopes.IsLive(b.Scope)||!currentSelection())return;
            if(mesh?renderer==null||renderer.sharedMaterial!=original:image==null||image.material!=original)return;
            var texture=mesh?original?.mainTexture:image!.overrideSprite?.texture;
            var effect=ok?player.SpriteFor(asset)?.texture:null;
            if(texture==null||effect==null){finished(false);return;}
            if(!MakeCardMaterial(b.Scope,b.Subject,asset,plan,mesh,texture,effect,out var use,out var reason))
            {Diag.For(log, "presentation.card-material-unavailable")?.Write(("selection", asset.Id), ("reason", reason));finished(false);return;}
            use.Original=original;use.Mesh=renderer;use.Graphic=image;
            if(mesh)
            {
                use.Owned!.mainTextureScale=use.BaseScale=original!.mainTextureScale;
                use.Owned.mainTextureOffset=use.BaseOffset=original.mainTextureOffset;
                renderer!.sharedMaterial=use.Owned;
            }
            else BindCardSurface(use,image!,plan);
            use.TargetId=mesh?renderer!.GetInstanceID():image!.GetInstanceID();
            activeMaterials[use.TargetId]=use;
            b.Restore=()=>ReleaseCardMaterial(use);
            finished(true);
        });
    }
}
