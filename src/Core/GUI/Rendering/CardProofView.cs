using System;
using System.Collections.Generic;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;
using Aura.Core.Api.Hosting;
using Aura.Core.Hosting;
using Aura.Core.Presentation.Media;
using Aura.Core.Content.Catalog;
using Aura.Core.Workshop;
using UnityEngine;
using UnityEngine.UI;
using Witch.Core;
using Witch.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private void DrawProof(GameObject obj,CardProof preview,ViewTheme theme,LayoutElement size,ScopeRef scope)
    {
        size.minHeight=188;size.preferredHeight=394;size.flexibleHeight=1;
        GameObject? face=null;
        try
        {
            face=CardFace(obj.transform);
            if(face==null)throw new InvalidOperationException("DisplayCard");
            var props=new WorkContent{Name=preview.Name,Description=preview.Description,Cost=preview.Cost,
                Rarity=preview.Rarity,Note=preview.Note,Retain=preview.Retain,Burnout=preview.Burnout};
            var icon=preview.Art==null&&appearances.Resources.AllowsProofImage(preview.Icon)?preview.Icon:"Icon/Card/卡面占位";
            var fields=WorkshopCardFace.Fields(props,preview.Targeted,"AuraCardPreview",icon);
            if(preview.Visual is {} reference&&GameConfigManager.Instance is {} game&&game.AllowedRow(DataType.Card,reference.Card) is {} source)
            {
                var known=game.DataConfigCache.TryGetValue(reference.Card,out var native)&&!native.isCompiling?native.Vars:null;
                var sampled=GameContentBoundary.PreviewValues(game,reference.Card,source.GetValueOrDefault("InitScript"));
                string? Reference(string id)
                {
                    if(!HostContentAccess.Allows(game.Dlc,id))return null;
                    var row=game.GetOneById(id);
                    if(row==null)return null;
                    string name=row.Localize("Name");
                    if(string.IsNullOrEmpty(name))name=row.Localize("Keywords");
                    return string.IsNullOrEmpty(name)?null:name;
                }
                fields["Description"]=Adventure.Modes.OrdinaryStartCatalog.Description(preview.Description,known,Reference,sampled);
                if(source.TryGetValue("Tag",out var tagsFromCard))fields["Tag"]=tagsFromCard;
                if(source.TryGetValue("Type",out var type))fields["Type"]=type;
            }
            var config=new DataConfig {data=fields, Vars=new Dictionary<string,string>{{"Tag",fields["Tag"]}}};
            var tip=face.GetComponent<KeywordDisplay>()??face.AddComponent<KeywordDisplay>();
            var tags=fields["Tag"].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries);
            NativeCardViews.Preview(face.transform,tip,config,preview.Cost,tags,ownArt:preview.Art!=null,isolated:preview.Visual!=null);
            var mount=obj.AddComponent<CardProofView>();
            mount.Show(face,preview.Art,appearances.Resources);
            if(preview.Visual is {} trial&&GameConfigManager.Instance.AllowedRow(DataType.Card,trial.Card) is {} row)
            {
                string field=trial.Face=="Back"?"BackIcon":"Icon";
                row.TryGetValue(field,out var original);
                mount.Style(appearances,scope,trial,original);
            }
        }
        catch(Exception e)
        {
            if(face!=null){face.SetActive(false);Destroy(face);}
            Diag.For(log,"gui.card-proof")?.Write(("reason",e.GetBaseException().Message));
            var message=Node("Missing",obj.transform); Stretch(message);
            Text(message,preview.Name+"\n卡牌预览暂不可用",theme,true);
        }
    }

    internal static void FitProof(GameObject face,Vector2 size)=>Fit(face,size);
}

internal sealed class CardProofView : MonoBehaviour
{
    private GameObject? face;
    private Media.ResourceLease<Sprite>? artwork;
    internal void Show(GameObject card,ViewBitmap? art,Media.MediaResourcePool pool)
    {
        face=card;
        if(art!=null)
        {
            var icon=card.transform.Find("Front/icon")?.GetComponent<Image>();
            if(icon==null)throw new InvalidOperationException("Missing card icon");
            artwork=pool.DraftSprite(art);
            var sprite=artwork.Value;
            icon.sprite=sprite;icon.preserveAspect=true;icon.enabled=true;
            if(card.TryGetComponent<KeywordDisplay>(out var keywords))keywords.icon=sprite;
        }
        OnRectTransformDimensionsChange();
    }
    private readonly List<IDisposable> images=new();
    private Action? release;
    internal void Style(MediaService media,ScopeRef scope,CardTryOn trial,string? icon)
    {
        var front=face!.transform.Find("Front");
        var art=front.Find("icon").GetComponent<Image>();
        var frame=front.Find("FrontBack").GetComponent<Image>();
        var paper=front.Find("background").GetComponent<Image>();
        Sprite Load(ResourceLease<Sprite> handle){images.Add(handle);return handle.Value;}
        if(!string.IsNullOrWhiteSpace(icon))art.sprite=Load(media.Resources.TableSprite(icon!));
        foreach(var item in media.PersonalAssets(scope,PresentationSlot.CardArtwork,trial.Face=="Back"?VisualScope.BackArt(trial.Card):trial.Card,trial))
        {art.sprite=Load(media.Resources.Sprite(item.Path));break;}
        var tip=face.GetComponent<KeywordDisplay>();if(tip)tip.icon=art.sprite;
        foreach(var theme in media.PersonalAssets(scope,PresentationSlot.CardFrame,trial.Card,trial))
        {
            var backing=media.CardPaper(scope,trial.Card,theme,trial);
            if(!backing.IsSuccess)continue;
            if(backing.Value!=null)paper.sprite=Load(media.Resources.Sprite(backing.Value.Path));
            if(!theme.PaperOnly)frame.sprite=Load(media.Resources.Sprite(theme.Path));
            break;
        }
        foreach(var effect in media.PersonalAssets(scope,PresentationSlot.CardMaterial,trial.Card,trial))
        {
            var style=media.MaterialStyle(effect);if(style==null)continue;
            release=media.ApplyCardMaterial(scope,trial.Card,effect,style.Layer==CardMaterialLayer.Frame?frame:paper,
                Load(media.Resources.Sprite(effect.Path)),trial);
            if(release!=null)break;
        }
    }
    private void OnRectTransformDimensionsChange()
    {
        if(face!=null)UnityViewHost.FitProof(face,((RectTransform)transform).rect.size);
    }
    private void OnDestroy()
    {
        release?.Invoke();release=null;foreach(var image in images)image.Dispose();images.Clear();
        artwork?.Dispose();artwork=null;
    }
}
