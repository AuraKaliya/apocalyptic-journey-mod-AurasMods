using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private const int ImagesPerPage=15;
    private readonly IWorkshopArtworkApi? artworkApi;
    private string artSearch="",galleryLocale="";
    private int artPage,gallerySize;
    private bool galleryTrial;
    private ArtworkOrigin? artOrigin;
    private IReadOnlyList<WorkshopArtworkItem>? artChoices;
    private WorkshopArtworkPreview? galleryPreview;
    private PixelArt? gallerySample;

    private void ClearGalleryPreview()
    {
        galleryTrial=false; galleryPreview=null; gallerySample=null;
    }

    private void ResetGallery()
    {
        ClearGalleryPreview();
        artSearch=galleryLocale="";artOrigin=null;artChoices=null;artPage=gallerySize=0;
    }

    private WorkshopArtworkItem[] FilteredArtwork()
    {
        var query=artSearch.Trim();
        bool Matches(string label)=>label.Contains(query,StringComparison.OrdinalIgnoreCase);
        return (artChoices??Array.Empty<WorkshopArtworkItem>()).Where(item=>
            (artOrigin==null||item.Origin==artOrigin)&&
            (query.Length==0||Matches(item.Name)||Matches(item.Provider)||item.Aliases.Any(Matches))).ToArray();
    }

    private static SelectionArtwork Illustration(WorkshopArtworkItem item)=>
        new(ContentKind.Card,item.NativeId,useTableIcon:true,creatorResource:item.CreatorResource);

    private ViewComponent ArtworkGallery(ViewContext ctx,ViewComponent mode)
    {
        if(artChoices==null||galleryLocale!=ctx.Language)
        {
            ClearGalleryPreview();
            galleryLocale=ctx.Language;
            var listing=artworkApi?.ListCardArt(ctx.Language);
            artChoices=listing is { IsSuccess:true }?listing.Value:Array.Empty<WorkshopArtworkItem>();
            if(listing is not { IsSuccess:true })status="暂时无法读取卡图，请刷新后重试。";
            if(gallerySize==0)gallerySize=draft!.Content.Art?.Width==128?128:64;
        }
        var filtered=FilteredArtwork();
        int pages=Math.Max(1,(filtered.Length+ImagesPerPage-1)/ImagesPerPage);
        artPage=Math.Clamp(artPage,0,pages-1);
        var preview=galleryPreview;
        var tiles=filtered.Skip(artPage*ImagesPerPage).Take(ImagesPerPage).Select(item=>
            GuiControls.Choice("ArtPick/"+item.NativeId,item.Name+"\n"+item.Provider,preview?.Item.NativeId==item.NativeId)
                .WithArtwork(Illustration(item))).ToArray();
        var categories=GuiControls.Segments("ArtSource",GuiControls.Choice("ArtSourceAll","全部",artOrigin==null),
            GuiControls.Choice("ArtSourceGame","游戏主体",artOrigin==ArtworkOrigin.Game),
            GuiControls.Choice("ArtSourceDlc","DLC",artOrigin==ArtworkOrigin.Dlc),
            GuiControls.Choice("ArtSourceMod","MOD",artOrigin==ArtworkOrigin.Mod));
        var catalog=Column("GalleryCatalog",
            GuiControls.TableRow("ArtFilters",GuiControls.Search("ArtSearch",artSearch,"搜索卡牌或素材名称"),categories),
            GuiControls.List("ArtScroll",new[]{tiles.Length>0?GuiControls.DetailGrid("ArtTiles",tiles,5,140):
                Label("EmptyImages","没有找到可用的卡图")}),
            GuiControls.Toolbar("ArtPages",Label("ArtCount","共 "+filtered.Length+" 幅"),
                Command("ArtPrev","上一页",artPage>0),Label("ArtPage",(artPage+1)+" / "+pages),
                Command("ArtNext","下一页",artPage+1<pages),Command("Reload","刷新")));
        var actions=new List<ViewComponent>{GuiControls.Section("UseTitle",galleryTrial?"卡面预览":"素材预览")};
        if(preview!=null&&gallerySample!=null)
        {
            var item=preview.Item;
            actions.Add(galleryTrial?Proof("ArtTrialProof",sample:gallerySample):
                GuiControls.TableRow("ArtComparison",
                    Column("OriginalColumn",Label("OriginalTitle","原图"),
                        Button("ArtOriginal","",false).WithArtwork(Illustration(item)),
                        Label("OriginalSize",preview.Width+" × "+preview.Height)),
                    Column("SampleColumn",Label("ConvertedTitle","转换结果"),
                        ShowPixels("ArtConverted",gallerySample,"限色后的卡面"),
                        Label("ConvertedSize",gallerySize+" × "+gallerySize))));
            actions.Add(Label("ArtName",item.Name));
            actions.Add(Label("ArtProvider",item.Provider));
            if(item.Aliases.Count>0)actions.Add(Label("ArtAliases","关联卡牌　"+string.Join("、",item.Aliases)));
        }
        else actions.Add(Label("NoArtwork","选择一幅卡图，查看原图与限色结果。"));
        actions.Add(GuiControls.Segments("ArtSize",GuiControls.Choice("ArtSize64","64 × 64",gallerySize==64),
            GuiControls.Choice("ArtSize128","128 × 128",gallerySize==128)));
        actions.Add(Command("TrialArt",galleryTrial?"查看原图与转换结果":"在卡牌中预览",preview!=null));
        actions.Add(GuiControls.Primary("Recreate","使用此素材再创作",preview!=null));
        return Column("GalleryEditor",mode,GuiControls.Studio("Gallery",null,catalog,GuiControls.List("ImageActions",actions)));
    }

    private Result<Unit> SampleIllustration(WorkshopArtworkItem item)
    {
        if(artworkApi==null)return Message("卡图服务暂不可用。");
        var result=artworkApi.PreviewCardArt(item,gallerySize);
        if(!result.IsSuccess)
        {
            ClearGalleryPreview();
            if(result.Error.Code==CoreErrorCode.StaleRevision)artChoices=null;
            return Message("无法读取这幅卡图，请刷新后重新选择。");
        }
        galleryPreview=result.Value;
        gallerySample=result.Value.Sample;
        return Message("再创作会替换当前画布，可撤销。");
    }

    private Result<Unit>? GalleryCommand(ViewContext ctx,string key,string value)
    {
        switch(key)
        {
            case "Reload":artChoices=null;ClearGalleryPreview();return Message("");
            case "ArtPrev":artPage=Math.Max(0,artPage-1);return Refresh();
            case "ArtNext":artPage++;return Refresh();
            case "ArtSearch":artSearch=value;break;
            case "ArtSourceAll":artOrigin=null;break;
            case "ArtSourceGame":artOrigin=ArtworkOrigin.Game;break;
            case "ArtSourceDlc":artOrigin=ArtworkOrigin.Dlc;break;
            case "ArtSourceMod":artOrigin=ArtworkOrigin.Mod;break;
            case "ArtSize64":case "ArtSize128":
                gallerySize=key=="ArtSize128"?128:64;
                return galleryPreview==null?Refresh():SampleIllustration(galleryPreview.Item);
            case "TrialArt":
                if(galleryPreview!=null)galleryTrial=!galleryTrial;
                return Refresh();
            case "Recreate":
                if(artworkApi==null||galleryPreview==null||galleryLocale!=ctx.Language)
                    return Message("请先选择并预览卡图。");
                var converted=artworkApi.AcceptCardArt(galleryPreview);
                if(converted.IsSuccess)return ReplaceDrawing(converted.Value);
                ClearGalleryPreview();artChoices=null;
                return Message("素材已不可用，原画布已保留。请重新选择。");
            default:
                if(!key.StartsWith("ArtPick/",StringComparison.Ordinal))return null;
                var selected=FilteredArtwork().Skip(artPage*ImagesPerPage).Take(ImagesPerPage)
                    .FirstOrDefault(item=>item.NativeId==key.Substring(8));
                if(selected==null)return Message("请重新选择卡图。");
                return SampleIllustration(selected);
        }
        artPage=0;
        if(galleryPreview!=null&&!FilteredArtwork().Any(row=>row.NativeId==galleryPreview.Item.NativeId))
        { ClearGalleryPreview();status=""; }
        return Refresh();
    }
}
