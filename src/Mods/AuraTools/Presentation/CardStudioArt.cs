using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Workshop;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private const int ImagesPerPage=8;
    private string artSearch="";
    private int artPage;
    private (string Name,string Icon,string Native)[]? artChoices;
    private string selectedIcon="";
    private string selectedNative="";
    private long imageRequest;
    private void ResetCandidate()
    {
        ResetArtworkSelection();
        craftAttempt=null;
    }
    private void ResetArtworkSelection()
    {
        imageRequest++;
        choosing?.Dispose();choosing=null;
        selectedNative=selectedIcon=artSearch="";
        artChoices=null;artPage=0;
    }

    private (string Name,string Icon,string Native)[] GameArtworks(ViewContext ctx)
    {
        var cards=content.GetCardTable(new ContentQuery(ctx.Scope,ContentKind.Card,locale:ctx.Language));
        if(!cards.IsSuccess){status=cards.Error.Message;return Array.Empty<(string,string,string)>();}
        return cards.Value.Rows.Where(WorkshopGameArtwork.IsCandidate).Where(c=>c.Name.Length!=0)
            .Select(c=>(Name:c.Name,Icon:c.Effective["Icon"],Native:c.NativeId!)).OrderBy(x=>x.Name,StringComparer.Ordinal)
            .ToArray();
    }
    private ViewComponent Artwork(ViewContext ctx)
    {
        if(reference!=null)return CropBoard();
        var mode=GuiControls.Segments("Source",GuiControls.Choice("DrawMode","自绘卡面",!browseArt),
            GuiControls.Choice("GameArt","游戏卡面",browseArt));
        if(browseArt)
        {
            artChoices??=GameArtworks(ctx);
            var filtered=artChoices.Where(x=>x.Name.Contains(artSearch,StringComparison.OrdinalIgnoreCase))
                .GroupBy(x=>x.Icon,StringComparer.Ordinal).Select(g=>g.First()).ToArray();
            int pages=Math.Max(1,(filtered.Length+ImagesPerPage-1)/ImagesPerPage);
            artPage=Math.Clamp(artPage,0,pages-1);
            var list=new List<ViewComponent>{mode,GuiControls.Search("ArtSearch",artSearch,"搜索卡牌名称")};
            foreach(var item in filtered.Skip(artPage*ImagesPerPage).Take(ImagesPerPage))
                list.Add(GuiControls.Choice("ArtPick/"+item.Native,item.Name,item.Native==selectedNative)
                    .WithArtwork(new SelectionArtwork(ContentKind.Card,item.Native)));
            if(filtered.Length==0)list.Add(Label("EmptyImages","没有找到可用的卡图"));
            list.Add(GuiControls.TableRow("Pages",Button("ArtPrev","上一页",artPage>0),
                Label("ArtPage",(artPage+1)+" / "+pages),Button("ArtNext","下一页",artPage+1<pages)));
            string? candidate=filtered.Skip(artPage*ImagesPerPage).Take(ImagesPerPage).Any(x=>x.Icon==selectedIcon&&x.Native==selectedNative)?selectedIcon:null;
            return GuiControls.Studio("Gallery",GuiControls.List("Cards",list),Proof("GameProof",candidate),
                GuiControls.List("ImageActions",new[]{GuiControls.Section("UseTitle","卡面预览"),
                    GuiControls.Primary("Recreate","再创作",candidate!=null&&workshop is IWorkshopArtworkApi),
                    Button("Reload","刷新卡图")}));
        }
        var tools=new List<ViewComponent>{mode};DrawArt(tools);
        var canvas=tools.FirstOrDefault(x=>x.Key=="Paint");
        if(canvas!=null)tools.Remove(canvas);
        if(canvas!=null)
        {
            tools.Add(GuiControls.CheckBox("Grid","显示网格",artViewport.ShowGrid));
            tools.Add(GuiControls.Toolbar("Navigation",Command("Smaller","−"),Command("CenterArt","居中"),Command("Larger","＋")));
        }
        return GuiControls.Studio("ArtBoard",GuiControls.List("Brushes",tools),
            canvas??Label("Setup","选择尺寸后新建画布。"),Column("Side",GuiControls.Section("SideTitle","实时预览"),Proof("InkProof")));
    }

    private Result<Unit>? ArtCommand(ViewContext ctx,string key,string value)
    {
        switch(key)
        {
            case "DrawMode":case "GameArt":
                browseArt=key=="GameArt";ResetArtworkSelection();return Message("");
            case "Reload":ResetArtworkSelection();return Refresh();
            case "ArtPrev":selectedNative=selectedIcon="";artPage--;return Refresh();
            case "ArtNext":selectedNative=selectedIcon="";artPage++;return Refresh();
            case "ArtSearch":selectedNative=selectedIcon="";artSearch=value;artPage=0;return Refresh();
            case "Larger":case "Smaller":artViewport.ZoomBy(key=="Larger"?1:-1);return Refresh();
            case "CenterArt":artViewport.Reset();return Refresh();
            case "Grid":artViewport.ShowGrid=!artViewport.ShowGrid;return Refresh();
            case "Size64":case "Size128":
                width=height=key=="Size128"?128:64;
                return EditArt("Resize","");
            case "ImportImage":return ChooseArtwork();
            case "Recreate":
                artChoices=GameArtworks(ctx);
                if(!artChoices.Any(x=>x.Icon==selectedIcon&&x.Native==selectedNative))
                    return Message("该卡面已不可用，请重新选择。");
                if(workshop is IWorkshopArtworkApi converter)
                {
                    int size=draft!.Content.Art?.Width==128?128:64;
                    var art=converter.RecreateCardArt(selectedNative,selectedIcon,size,size);
                    return art.IsSuccess?ReplaceDrawing(art.Value):Fault(art.Error);
                }
                return Message("卡面转换暂不可用。");
        }
        if(!key.StartsWith("ArtPick/",StringComparison.Ordinal))return null;
        selectedNative=key.Substring(8);
        selectedIcon=artChoices?.FirstOrDefault(x=>x.Native==selectedNative).Icon??"";
        return Refresh();
    }

    private Result<Unit> ReplaceDrawing(PixelArt art)
    {
        ResetArtEditor();ResetArtworkSelection();
        draft!.Content.Art=art;width=art.Width;height=art.Height;browseArt=false;
        return Edited();
    }

    private ArtworkFit fit;
    private int cropSize;
    private Result<Unit> ChooseArtwork()
    {
        if(workshop is not IWorkshopImageFiles files||choosing!=null)return Message("图片选择器暂不可用。");
        var work=draft!;
        long request=++imageRequest;
        var result=files.ChooseReference(work,loaded=>
        {
            bool current=request==imageRequest;
            if(current)choosing=null;
            if(!current||!visible||page!=Page.Art||draft!=work||
                !scopes.HasLocalPlayer||!author.Equals(scopes.LocalPlayer))
            {
                if(loaded.IsSuccess)loaded.Value.Dispose();
                if(current&&visible&&page==Page.Art&&scopes.HasLocalPlayer&&author.Equals(scopes.LocalPlayer))
                    Message("作品已更新，请重新选择图片。");
                return;
            }
            if(!loaded.IsSuccess){Fault(loaded.Error);return;}
            reference=loaded.Value;cropSize=work.Content.Art?.Width==128?128:64;
            fit=ArtworkFit.Cover;scale=100;offsetX=offsetY=0;
            Message("拖动图片调整位置，应用后可继续绘制。");
        });
        if(!result.IsSuccess)return Fault(result.Error);
        choosing=result.Value;
        return Message("请选择 PNG 或 JPEG 图片。");
    }

    private ViewComponent CropBoard()
    {
        var options=new List<ViewComponent>{GuiControls.Section("CropTitle","裁剪图片"),
            GuiControls.Segments("Fit",GuiControls.Choice("Contain","完整",fit==ArtworkFit.Contain),
                GuiControls.Choice("Cover","裁剪",fit==ArtworkFit.Cover),GuiControls.Choice("Stretch","拉伸",fit==ArtworkFit.Stretch))};
        if(fit==ArtworkFit.Cover)
        {
            options.Add(GuiControls.Toolbar("Zoom",Command("ZoomOut","−",scale>100),Label("Scale",scale+"%"),Command("ZoomIn","＋",scale<800)));
            options.Add(Button("CenterCrop","重置位置与缩放"));
        }
        var sample=reference!.ConvertArt(cropSize,fit,scale,offsetX,offsetY);
        options.Add(GuiControls.Primary("ApplyCrop","应用到卡面",sample.IsSuccess));
        options.Add(Button("CancelCrop","取消"));
        var preview=sample.IsSuccess?new ViewComponent("CropFrame",
            new PixelCanvas(cropSize,cropSize,sample.Value.Frames[0].Rgba,brush,PixelCanvasGesture.Move),
            enabled:fit==ArtworkFit.Cover,accessibleName:"图片裁剪范围"):Label("InvalidCrop",sample.Error.Message);
        return GuiControls.Studio("CropBoard",GuiControls.List("CropSettings",options),preview,
            sample.IsSuccess?Proof("CropProof",sample:sample.Value):null);
    }

    private Result<Unit> CropCommand(string key,string value)
    {
        switch(key)
        {
            case "Close":case "CancelCrop":
                reference?.Dispose();reference=null;offsetX=offsetY=0;scale=100;return Message("");
            case "ApplyCrop":
                var art=reference!.ConvertArt(cropSize,fit,scale,offsetX,offsetY);
                return art.IsSuccess?ReplaceDrawing(art.Value):Fault(art.Error);
            case "Contain":case "Stretch":case "Cover":case "CenterCrop":
                if(key!="CenterCrop")fit=Enum.Parse<ArtworkFit>(key);
                scale=100;offsetX=offsetY=0;break;
            case "ZoomIn":case "ZoomOut":scale=Math.Clamp(scale+(key=="ZoomIn"?25:-25),100,800);break;
            case "CropFrame" when fit==ArtworkFit.Cover:
                var parts=value.Split(',');
                if(parts.Length==2&&int.TryParse(parts[0],out int dx)&&int.TryParse(parts[1],out int dy))
                {
                    offsetX=Math.Clamp(offsetX+dx,-8192,8192);
                    offsetY=Math.Clamp(offsetY+dy,-8192,8192);
                }
                break;
        }
        return Refresh();
    }
}
