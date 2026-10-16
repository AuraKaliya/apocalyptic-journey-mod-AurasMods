using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static AuraToolsExp.Dll.Features.CustomCards.CustomCardWorkshopController;
using Object=UnityEngine.Object;

namespace AuraToolsExp.Dll.Features.CustomCards;

internal sealed class CustomCardCropDialog : MonoBehaviour
{
    private CustomCardImageSource? source;
    private Func<CustomCardArtwork,bool> apply=null!;
    private readonly CardImagePlacement placement=new();
    private RectTransform viewport=null!,imageRect=null!,frame=null!;
    private readonly RectTransform[] masks=new RectTransform[4];
    private RawImage original=null!,result=null!;
    private Texture2D? resultTexture;
    private TMP_Text hint=null!;
    private Button minus=null!,plus=null!;
    private Button[] modeButtons=Array.Empty<Button>();
    private int size;
    private float square,previewAt;
    private bool pending=true;
    private Vector2 previousSize,dragStart,offsetStart;

    internal static void Show(Transform parent,CustomCardImageSource image,int resolution,Func<CustomCardArtwork,bool> commit)
    {
        GameObject? window=null;
        try
        {
            window=Overlay("CustomCards.ImageImport",parent,TextCatalog.Text("导入底图 · 裁剪预览"),fullWindow:true);
            window.AddComponent<CustomCardCropDialog>().Build(image,resolution,commit);
        }
        catch{image.Dispose();if(window!=null)CustomCardUiLifetime.Destroy(window.transform.parent.gameObject);throw;}
    }
    private void Build(CustomCardImageSource image,int resolution,Func<CustomCardArtwork,bool> commit)
    {
        source=image;size=resolution==128?128:64;apply=commit;
        var layout=GetComponent<VerticalLayoutGroup>();layout.padding=new(20,20,12,16);layout.spacing=12;
        Hint(transform,TextCatalog.Text("调整取景后点击“确定”，才会替换画布。导入后可撤销恢复原卡面。"));
        var tools=Row(transform,"CropOptions");
        modeButtons=CustomCardControls.Segments(tools,new[]{TextCatalog.Text("完整放入"),TextCatalog.Text("裁剪铺满"),TextCatalog.Text("拉伸填满")},0,i=>SetFit((CardImageFit)i),112,false).GetComponentsInChildren<Button>();
        Select(tools,new[]{"64 × 64","128 × 128"},size==128?1:0,i=>{size=i==0?64:128;pending=true;},120);
        Secondary(Button(tools,TextCatalog.Text("重置"),()=>{placement.Reset(placement.Fit);RefreshPlacement();},70));
        var body=CustomCardUi.CreateLayout("CropWorkspace",transform);body.AddComponent<LayoutElement>().flexibleHeight=1;
        var split=body.AddComponent<HorizontalLayoutGroup>();split.spacing=16;split.childControlWidth=split.childControlHeight=true;split.childForceExpandWidth=false;split.childForceExpandHeight=true;
        var stage=CustomCardUi.CreateLayout("CropViewport",body.transform);var stageSize=stage.AddComponent<LayoutElement>();stageSize.flexibleWidth=stageSize.flexibleHeight=1;stageSize.minWidth=160;
        viewport=(RectTransform)stage.transform;CustomCardUi.AddImage(stage,CustomCardVisuals.Well);stage.AddComponent<RectMask2D>();stage.AddComponent<CustomCardCropPointer>().Owner=this;
        var checker=CustomCardUi.CreateRect("CropFrame",viewport,new(.5f,.5f),new(.5f,.5f),new(.5f,.5f),Vector2.one);frame=(RectTransform)checker.transform;checker.AddComponent<CardPixelBackdrop>().raycastTarget=false;
        var picture=CustomCardUi.CreateRect("CropOriginal",viewport,new(.5f,.5f),new(.5f,.5f),new(.5f,.5f),Vector2.one);imageRect=(RectTransform)picture.transform;original=picture.AddComponent<RawImage>();original.texture=source.Texture;original.raycastTarget=false;
        for(int i=0;i<4;i++){var mask=CustomCardUi.CreateRect("CropMask"+i,viewport,new(.5f,.5f),new(.5f,.5f),new(.5f,.5f),Vector2.one);masks[i]=(RectTransform)mask.transform;CustomCardUi.AddImage(mask,new Color(0,0,0,.6f)).raycastTarget=false;}
        var border=CustomCardUi.CreateRect("CropBoundary",viewport,new(.5f,.5f),new(.5f,.5f),new(.5f,.5f),Vector2.one);CustomCardControls.Border(border,CustomCardVisuals.Gold);
        var preview=Column(body.transform,"CropResult");var previewSize=preview.gameObject.AddComponent<LayoutElement>();previewSize.minWidth=previewSize.preferredWidth=160;previewSize.flexibleWidth=0;
        Hint(preview,TextCatalog.Text("画布效果"));var sample=CustomCardUi.CreateLayout("CropPixels",preview);CustomCardUi.SetFixedSize(sample,160,160);sample.AddComponent<CardPixelBackdrop>().raycastTarget=false;
        var pixels=CustomCardUi.CreateRect("Pixels",sample.transform,Vector2.zero,Vector2.one,new(.5f,.5f),Vector2.zero);result=pixels.AddComponent<RawImage>();result.raycastTarget=false;
        Hint(preview,TextCatalog.Text("转换为画布色板\n透明区域会保留"));
        hint=CustomCardUi.AddTmpText(transform,"",14,TextAnchor.MiddleLeft,CustomCardVisuals.Muted,30);
        var actions=CommandRow(transform,"CropActions");
        minus=Secondary(Button(actions,"−",()=>Zoom(-1),40));plus=Secondary(Button(actions,"＋",()=>Zoom(1),40));Spacer(actions);
        Secondary(Button(actions,TextCatalog.Text("取消"),Close,80));var confirm=Button(actions,TextCatalog.Text("确定"),Confirm,100);CustomCardControls.Style(confirm,CardControlKind.Primary);
        SetFit(CardImageFit.Contain);
    }
    internal void SetFit(CardImageFit fit)
    {
        placement.Reset(fit);
        for(int i=0;i<modeButtons.Length;i++)CustomCardControls.Style(modeButtons[i],i==(int)fit?CardControlKind.Segment:CardControlKind.Menu);
        RefreshPlacement();
    }
    private void RefreshPlacement()
    {
        if(source==null||viewport==null)return;
        square=Mathf.Max(1,Mathf.Min(viewport.rect.width,viewport.rect.height)-48);
        frame.sizeDelta=Vector2.one*square;((RectTransform)viewport.Find("CropBoundary")).sizeDelta=Vector2.one*square;
        var b=placement.Bounds(source.Raster.Width,source.Raster.Height);
        placement.OffsetX=b.X-(1-b.Width)/2;placement.OffsetY=b.Y-(1-b.Height)/2;
        imageRect.sizeDelta=new((float)b.Width*square,(float)b.Height*square);
        imageRect.anchoredPosition=new((float)(b.X+b.Width/2-.5)*square,(float)(b.Y+b.Height/2-.5)*square);
        void Mask(int i,float x,float y,float width,float height){masks[i].anchoredPosition=new(x,y);masks[i].sizeDelta=new(Mathf.Max(0,width),Mathf.Max(0,height));}
        float w=viewport.rect.width,h=viewport.rect.height;
        Mask(0,-(w+square)/4,0,(w-square)/2,h);Mask(1,(w+square)/4,0,(w-square)/2,h);
        Mask(2,0,(h+square)/4,square,(h-square)/2);Mask(3,0,-(h+square)/4,square,(h-square)/2);
        minus.interactable=placement.Fit==CardImageFit.Cover&&placement.Zoom>1;plus.interactable=placement.Fit==CardImageFit.Cover&&placement.Zoom<8;
        hint.text=placement.Fit==CardImageFit.Cover?TextCatalog.Text("拖动原图调整取景 · 滚轮或 ＋／− 缩放 · 框外内容不会导入"):placement.Fit==CardImageFit.Contain?TextCatalog.Text("保持比例完整放入 · 可拖动调整留白位置 · 留白填充透明"):TextCatalog.Text("原图拉伸至整个画布，比例可能改变");
        pending=true;
    }
    internal void Begin(PointerEventData e)
    {
        if(e.button!=PointerEventData.InputButton.Left)return;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport,e.position,e.pressEventCamera,out dragStart);offsetStart=new((float)placement.OffsetX,(float)placement.OffsetY);
    }
    internal void Drag(PointerEventData e)
    {
        if(e.button!=PointerEventData.InputButton.Left||placement.Fit==CardImageFit.Stretch||square<=0)return;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport,e.position,e.pressEventCamera,out var point);
        placement.OffsetX=offsetStart.x+(point.x-dragStart.x)/square;placement.OffsetY=offsetStart.y+(point.y-dragStart.y)/square;RefreshPlacement();
    }
    internal void Zoom(float delta)
    {
        if(placement.Fit!=CardImageFit.Cover)return;placement.Zoom=Math.Max(1,Math.Min(8,placement.Zoom*Math.Pow(1.15,delta)));RefreshPlacement();
    }
    internal CustomCardArtwork Generate()=>source==null?throw new InvalidOperationException(TextCatalog.Text("图片已关闭。")):CardBlueprintImage.Convert(source.Raster,size,placement);
    private void LateUpdate()
    {
        if(source==null)return;
        if(previousSize!=viewport.rect.size){previousSize=viewport.rect.size;RefreshPlacement();}
        if(!pending||Time.unscaledTime<previewAt)return;pending=false;previewAt=Time.unscaledTime+.05f;
        var artwork=Generate();
        if(resultTexture==null||resultTexture.width!=size){result.texture=null;if(resultTexture!=null)Object.Destroy(resultTexture);resultTexture=CustomCardArtworkRuntime.Texture(artwork);result.texture=resultTexture;}
        else CustomCardArtworkRuntime.Refresh(resultTexture,Convert.FromBase64String(artwork.Pixels));
    }
    private void Confirm()
    {
        try{if(apply(Generate()))Close();else hint.text=TextCatalog.Text("编辑对象已改变，请返回画布重新导入。");}
        catch(Exception error){hint.text=TextCatalog.Text("导入失败：{0}", error.Message);}
    }
    private void Close()=>CustomCardUiLifetime.Destroy(transform.parent.gameObject);
    private void Release()
    {
        if(original!=null)original.texture=null;if(result!=null)result.texture=null;
        source?.Dispose();source=null;if(resultTexture!=null){Object.Destroy(resultTexture);resultTexture=null;}
    }
    private void OnDisable()=>Release();
    private void OnDestroy()=>Release();
}

internal sealed class CustomCardCropPointer : MonoBehaviour,IPointerDownHandler,IDragHandler,IScrollHandler
{
    internal CustomCardCropDialog Owner=null!;
    public void OnPointerDown(PointerEventData e)=>Owner.Begin(e);
    public void OnDrag(PointerEventData e)=>Owner.Drag(e);
    public void OnScroll(PointerEventData e)=>Owner.Zoom(e.scrollDelta.y);
}
