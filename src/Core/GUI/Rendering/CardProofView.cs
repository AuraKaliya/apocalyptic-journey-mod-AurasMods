using System;
using System.Collections.Generic;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Catalog;
using Aura.Core.Workshop;
using UnityEngine;
using UnityEngine.UI;
using Witch.Core;
using Witch.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private void DrawProof(GameObject obj,CardProof preview,ViewTheme theme,LayoutElement size)
    {
        size.minHeight=188;size.preferredHeight=394;size.flexibleHeight=1;
        GameObject? face=null;
        try
        {
            face=CardFace(obj.transform);
            if(face==null)throw new InvalidOperationException("DisplayCard");
            var props=new WorkContent{Name=preview.Name,Description=preview.Description,Cost=preview.Cost,
                Rarity=preview.Rarity,Note=preview.Note,Retain=preview.Retain,Burnout=preview.Burnout};
            var fields=WorkshopCardFace.Fields(props,preview.Targeted,"AuraCardPreview",preview.Icon);
            var config=new DataConfig {data=fields, Vars=new Dictionary<string,string>{{"Tag",fields["Tag"]}}};
            var tip=face.GetComponent<KeywordDisplay>()??face.AddComponent<KeywordDisplay>();
            var tags=fields["Tag"].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries);
            NativeCardViews.Preview(face.transform,tip,config,preview.Cost,tags);
            var mount=obj.AddComponent<CardProofView>();
            mount.Show(face,preview.Art);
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
    private Texture2D? texture;
    private Sprite? sprite;
    internal void Show(GameObject card,ViewBitmap? art)
    {
        face=card;
        if(art!=null)
        {
            var icon=card.transform.Find("Front/icon")?.GetComponent<Image>();
            if(icon==null)throw new InvalidOperationException("Missing card icon");
            texture=PixelTexture.Create(art.Width,art.Height,art.Bytes);
            sprite=Sprite.Create(texture,new Rect(0,0,art.Width,art.Height),new Vector2(.5f,.5f));
            icon.sprite=sprite;icon.preserveAspect=true;icon.enabled=true;
            if(card.TryGetComponent<KeywordDisplay>(out var keywords))keywords.icon=sprite;
        }
        OnRectTransformDimensionsChange();
    }
    private void OnRectTransformDimensionsChange()
    {
        if(face!=null)UnityViewHost.FitProof(face,((RectTransform)transform).rect.size);
    }
    private void OnDestroy()
    {
        if(sprite!=null)Destroy(sprite);
        if(texture!=null)Destroy(texture);
    }
}
