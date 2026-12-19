using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Workshop;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private long imageRequest;
    private PixelArt? resizeSample;
    private bool ArtPrompt=>reference!=null||resizeSample!=null;
    private void ResetCandidate()
    {
        ResetArtworkSelection();
        craftAttempt=null;
    }

    private void ResetArtworkSelection()
    {
        imageRequest++;
        choosing?.Dispose();choosing=null;
        ResetGallery();
        ResetPaintingPrompt();
    }

    private void ResetPaintingPrompt()
    {
        resizeSample=null;
        cropSample=null;
        cropRaw=null;
    }

    private ViewComponent ArtTabs(bool drawing)
    {
        bool loaded=reference!=null;
        var controls=new List<ViewComponent>();
        void Select(string id,string title,bool selected,bool enabled=true)=>
            controls.Add(GuiControls.Action(id,title,enabled).WithAction(GuiActionRole.Segment,selected,size:GuiControlSize.Compact));
        Select("DrawMode","像素绘制",drawing,!loaded);
        Select("GameArt","选择素材",browseArt&&!loaded,!loaded);
        Select("ImportImage","导入图片",loaded,!loaded&&choosing==null&&(imageFiles??workshop as IWorkshopImageFiles)!=null);
        if(drawing)
        {
            int size=draft!.Content.Art?.Width??0;
            controls.Add(Label("ArtCommandSpace",""));
            controls.Add(Label("CanvasSize","画布尺寸"));
            Select("Size64","64 × 64",size==64);
            Select("Size128","128 × 128",size==128);
            controls.Add(Command("ExportPng","导出 PNG",size>0&&(imageFiles??workshop as IWorkshopImageFiles)!=null));
        }
        return GuiControls.ToolStrip("ArtTabs",controls.ToArray());
    }

    private static ViewComponent ShowPixels(string key,PixelArt art,string name)=>
        new(key,new PixelCanvas(art.Width,art.Height,art.Frames[0].Rgba,0,PixelCanvasGesture.Point),enabled:false,accessibleName:name);

    private ViewComponent Artwork(ViewContext ctx)
    {
        if(reference!=null)return CropBoard();
        if(browseArt)return ArtworkGallery(ctx,ArtTabs(false));
        var art=draft!.Content.Art;
        if(art==null||!Editable(art,WorkKind.Card))
            return Column("ArtEditor",ArtTabs(true),Label("Setup",art==null?"选择尺寸后新建画布。":"原画布数据不完整，请选择尺寸重新绘制。"));
        if(resizeSample!=null)return ResizePrompt(art,resizeSample);
        var brushes=Column("Brushes",
            GuiControls.Choice("Pencil","铅笔  B",tool==ArtTool.Brush),
            GuiControls.Choice("Erase","橡皮  E",tool==ArtTool.Eraser),
            GuiControls.Choice("Flood","填充  G",tool==ArtTool.Fill),
            GuiControls.Choice("Picker","吸色  I",tool==ArtTool.Pick),
            GuiControls.Choice("Pan","平移",tool==ArtTool.Pan),
            GuiControls.Choice("Grid","网格",artViewport.ShowGrid),
            Command("CenterArt","居中"),GuiControls.Danger("ClearArt","清空"));
        var gesture=tool switch
        {
            ArtTool.Pick or ArtTool.Fill=>PixelCanvasGesture.Point,
            ArtTool.Pan=>PixelCanvasGesture.Pan,
            _=>PixelCanvasGesture.Brush
        };
        var paint=new ViewComponent("Paint",new PixelCanvas(art.Width,art.Height,art.Frames[0].Rgba,Ink,gesture,artViewport),
            accessibleName:"像素画布");
        var nav=GuiControls.Toolbar("Navigation",Label("Size",art.Width+" × "+art.Height),Command("Smaller","−"),
            Label("Scale","缩放"),Command("Larger","＋"));
        var swatches=new ViewComponent("Swatches",PixelCanvas.Swatches(8,4,palette,brush),
            accessibleName:"选择画笔颜色");
        var recent=new ViewComponent("RecentColors",PixelCanvas.Swatches(8,1,recentColors,brush),
            enabled:recentColors.Count!=0,accessibleName:"最近使用的颜色");
        var inspector=Column("InkSide",GuiControls.Section("SideTitle","实时预览"),Proof("InkProof"),
            GuiControls.Section("PaletteTitle","调色板"),swatches,Label("RecentTitle","最近使用"),recent);
        return Column("ArtEditor",ArtTabs(true),GuiControls.Studio("ArtBoard",brushes,Column("CanvasArea",paint,nav),inspector));
    }

    private ViewComponent ResizePrompt(PixelArt art,PixelArt after)=>
        Column("ResizePrompt",GuiControls.Heading("ResizeTitle","缩小画布"),
            GuiControls.Studio("ResizeImages",null,
                Column("BeforeCanvas",Label("BeforeLabel","当前画布　"+art.Width+" × "+art.Height),ShowPixels("BeforeArt",art,"当前画布")),
                Column("AfterCanvas",Label("AfterLabel","缩小后　"+after.Width+" × "+after.Height),ShowPixels("AfterArt",after,"缩小后"))),
            Label("ResizeHint","缩小会丢失部分细节，应用后可撤销。"),
            GuiControls.TableRow("ResizeActions",Button("CancelResize","取消"),GuiControls.Primary("ApplyResize","应用尺寸")));

    private Result<Unit>? ArtInterruption(string key,string value)
    {
        if(reference!=null)return CropCommand(key,value);
        if(resizeSample!=null)
        {
            if(key=="ApplyResize")return ReplaceDrawing(resizeSample);
            if(key is "CancelResize" or "Close")resizeSample=null;
            return Message("");
        }
        if(key=="Close"&&browseArt&&pendingSwitch.Length==0)
        {
            if(galleryTrial)galleryTrial=false;
            else {browseArt=false;ResetArtworkSelection();}
            return Message("");
        }
        return null;
    }

    private Result<Unit>? ArtCommand(ViewContext ctx,string key,string value)
    {
        if(browseArt&&GalleryCommand(ctx,key,value) is {} galleryResult)return galleryResult;
        if(key=="Paint"&&value.StartsWith("@",StringComparison.Ordinal))
        {
            if(value is "@WorkUndo" or "@WorkRedo")
            {
                bool redo=value=="@WorkRedo";
                return editing!=null&&(redo?editing.CanRedo:editing.CanUndo)?MoveWorkHistory(redo):Result<Unit>.Success(Unit.Value);
            }
            if(value is "@Pencil" or "@Erase" or "@Flood" or "@Picker")return EditArt(value.Substring(1),"");
            return Refresh();
        }
        switch(key)
        {
            case "DrawMode":case "GameArt":
                browseArt=key=="GameArt";ResetArtworkSelection();return Message("");
            case "Pan":tool=ArtTool.Pan;return Refresh();
            case "Larger":case "Smaller":artViewport.ZoomBy(key=="Larger"?1:-1);return Refresh();
            case "CenterArt":artViewport.Reset();return Refresh();
            case "Grid":artViewport.ShowGrid=!artViewport.ShowGrid;return Refresh();
            case "Size64":case "Size128":
                return ChangeCanvasSize(key=="Size128"?128:64);
            case "ImportImage":return ChooseArtwork();
            case "RecentColors":
                if(int.TryParse(value,out int n)&&n>=0&&n<recentColors.Count)
                    SelectColor(recentColors[n],tool==ArtTool.Fill?ArtTool.Fill:ArtTool.Brush);
                return Refresh();
            case "ClearArt":
                if(draft?.Content.Art is not {} current||!Editable(current,WorkKind.Card))return Message("请选择画布。");
                if(!current.Frames[0].Rgba.Any(b=>b!=0))return Refresh();
                RememberArt(current);
                Array.Clear(current.Frames[0].Rgba,0,current.Frames[0].Rgba.Length);
                return Edited();
            default:return null;
        }
    }

    private Result<Unit> ChangeCanvasSize(int size)
    {
        var old=draft!.Content.Art;
        if(old==null||!Editable(old,WorkKind.Card))
        {
            width=height=size;
            return EditArt("ResetCanvas","");
        }
        if(old.Width==size&&old.Height==size)return Refresh();
        var after=new PixelArt {Width=size,Height=size,PlayOnce=old.PlayOnce,Source=old.Source};
        var pixels=new byte[size*size*4];
        for(int y=0;y<size;y++)
        for(int x=0;x<size;x++)
            Buffer.BlockCopy(old.Frames[0].Rgba,((y*old.Height/size)*old.Width+x*old.Width/size)*4,pixels,(y*size+x)*4,4);
        after.Frames.Add(new PixelFrame {Rgba=pixels,DurationMs=old.Frames[0].DurationMs});
        if((old.Width>size||old.Height>size)&&old.Frames[0].Rgba.Any(b=>b!=0))
        {resizeSample=after;return Message("");}
        return ReplaceDrawing(after);
    }

    private Result<Unit> ReplaceDrawing(PixelArt art)
    {
        RememberArt(draft!.Content.Art);
        reference?.Dispose();reference=null;
        ResetArtworkSelection();artViewport.Reset();
        frame=offsetX=offsetY=0;scale=100;
        draft.Content.Art=art;draft.Content.GameIcon="";width=art.Width;height=art.Height;browseArt=false;
        return Edited();
    }
}
