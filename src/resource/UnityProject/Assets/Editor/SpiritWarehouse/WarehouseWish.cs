using System;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static partial class Bag
        {
            internal static partial class Warehouse
            {
                // Independent, full-canvas presentation. Keep the warehouse itself at its authored size.
                internal static GameObject EnsureWish()=>Seed("WishPresentation",WishPresentation);
                static RectTransform FullLayer(Transform parent,string key)
                {
                    var r=Box(parent,key,0,0,0,0);
                    r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;
                    r.pivot=Vector2.one*.5f;
                    r.offsetMin=r.offsetMax=Vector2.zero;
                    return r;
                }
                static void CornerAction(Transform parent,string key,string value,int width)
                {
                    var r=Hit(parent,key,0,0,width,54);
                    r.pivot=Vector2.one*.5f;r.anchorMin=r.anchorMax=Vector2.one;
                    r.anchoredPosition=new Vector2(-34-width*.5f,-57);
                    r.GetComponent<Button>().transition=Selectable.Transition.None;
                    Label(r,"Label",value,0,0,width,54,24,new Color(1,1,1,.86f),false,true);
                }
                static GameObject WishPresentation()
                {
                    var r=Root("WishPresentation",1904,1036);
                    Fill(r,Color.black).raycastTarget=true;
                    var opening=FullLayer(r,"Opening");
                    var film=FullLayer(opening,"Film");
                    film.gameObject.AddComponent<RawImage>().raycastTarget=false;
                    var fit=film.gameObject.AddComponent<AspectRatioFitter>();
                    fit.aspectMode=AspectRatioFitter.AspectMode.FitInParent;fit.aspectRatio=16f/9;
                    var loading=Label(opening,"Status","祈愿准备中…",0,0,420,46,22,Color.white).rectTransform;
                    loading.pivot=Vector2.one*.5f;loading.anchorMin=loading.anchorMax=new Vector2(.5f,.08f);
                    loading.anchoredPosition=Vector2.zero;
                    CornerAction(opening,"Skip","跳过  ›",140);
                    var results=FullLayer(r,"Results");
                    var bg=FullLayer(results,"Backdrop");
                    Artwork(bg).preserveAspect=false;
                    var crop=bg.gameObject.AddComponent<AspectRatioFitter>();
                    crop.aspectMode=AspectRatioFitter.AspectMode.EnvelopeParent;crop.aspectRatio=16f/9;
                    var row=Box(results,"Cards",0,0,1552,554);
                    row.anchorMin=row.anchorMax=row.pivot=Vector2.one*.5f;
                    row.anchoredPosition=Vector2.zero;
                    var card=Seed("WishResultCard",WishResultCard);
                    for(int i=0;i<10;i++)
                    {
                        var child=Place(row,"Item"+i,card,156*i,0);
                        child.pivot=Vector2.one*.5f;child.anchoredPosition=new Vector2(156*i+74,-277);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(child);
                    }
                    var title=Label(results,"Heading","圣遗物祈愿结果",0,0,700,60,34,Honey,false,true).rectTransform;
                    title.pivot=Vector2.one*.5f;title.anchorMin=title.anchorMax=new Vector2(.5f,.92f);
                    title.anchoredPosition=Vector2.zero;
                    var footer=Label(results,"Hint","按 Esc 或点击右上角【确认并返回  ×】",0,0,670,44,21,C("E0E8F5")).rectTransform;
                    footer.pivot=Vector2.one*.5f;footer.anchorMin=footer.anchorMax=new Vector2(.5f,.08f);
                    footer.anchoredPosition=Vector2.zero;
                    CornerAction(results,"Return","确认并返回  ×",196);
                    Fill(FullLayer(results,"Flash"),Color.white);
                    return r.gameObject;
                }
                static GameObject WishResultCard()
                {
                    var r=Root("WishResultCard",148,554);
                    Fill(r,Color.white);
                    r.gameObject.AddComponent<Outline>().effectDistance=new Vector2(3,-3);
                    r.gameObject.AddComponent<CanvasGroup>().blocksRaycasts=false;
                    Illustration(r,"Icon",12,133,124,277);
                    Label(r,"Stars","",4,141,140,34,22,C("FFD747"));
                    Label(r,"Name","",5,402,138,64,20,Color.white,false,true,true);
                    Label(r,"Stat","",5,461,138,36,18,Color.white);
                    return r.gameObject;
                }
            }
        }
    }
}
