using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop;

namespace Aura.Content.Tests;

// Gallery-only local author. No file chooser, active mod registry, external player or warehouse.
internal sealed class StudioPreviewMedia : IWorkshopArtworkApi,IWorkshopImageFiles
{
    private readonly Func<string,Tuple<int,int,byte[]>>? image;
    private static readonly (string key,string label)[] Cards={
        ("spark","星火"),("afterglow_omen_card","圣庭净裁"),("star_map","星图"),("burning_crown_oath","燃冠誓言"),("draw_flame","引炎"),
        ("gathered_flame_shield","聚炎护盾"),("morning_light_bulwark","晨光壁垒"),("solar_coronation","日耀：授冕"),
        ("void_study","无力感"),("radiant_flame_slash","耀焰斩"),("ember_tower","凝烬成塔"),
        ("gold_butterfly","鎏金蝴蝶"),("morning_star_stage","晨星：星台"),("solar_prayer","太阳圣祷"),("solar_ignition","日耀：引燃")
    };
    private readonly WorkshopArtworkItem[] items=Cards.Select(c=>c.key=="void_study"
        ?new WorkshopArtworkItem(c.key,"Icon/Card/无力感",c.label,ArtworkOrigin.Game,"游戏主体",new[]{"亏空","生机窃取"},"preview")
        :new WorkshopArtworkItem(
        "Terrias_terrias_"+(c.key=="gold_butterfly"?"gilded_butterfly":c.key),c.key,c.label,ArtworkOrigin.Mod,"Terrias",new[]{c.label},"preview")).ToArray();
    public StudioPreviewMedia(Func<string,Tuple<int,int,byte[]>>? image)=>this.image=image;
    internal PixelArt Illustration(string key)
    {
        using var picture=Read(key);
        return picture.ConvertArt(64,ArtworkFit.Contain,100,0,0).Value;
    }
    internal PixelArt Shield(int size)=>Read("morning_light_bulwark").ConvertArt(size,ArtworkFit.Contain,100,0,0).Value;
    public Result<IReadOnlyList<WorkshopArtworkItem>> ListCardArt(string locale)=>Result<IReadOnlyList<WorkshopArtworkItem>>.Success(items);
    public Result<WorkshopArtworkPreview> PreviewCardArt(WorkshopArtworkItem item,int size)
    {
        using var input=Read(item.Origin==ArtworkOrigin.Game?item.NativeId:item.Icon);
        return Result<WorkshopArtworkPreview>.Success(new WorkshopArtworkPreview(item,input.SourceWidth,input.SourceHeight,
            input.ConvertArt(size,ArtworkFit.Contain,100,0,0).Value));
    }
    public Result<PixelArt> AcceptCardArt(WorkshopArtworkPreview preview)=>Result<PixelArt>.Success(preview.Sample);
    public Result<IDisposable> ChooseReference(WorkDraft draft,Action<Result<IWorkshopReferenceImage>> completed)
    {
        completed(Result<IWorkshopReferenceImage>.Success(Read("garden")));
        return Result<IDisposable>.Success(new Request());
    }
    public Result<string> ExportFrames(WorkDraft draft)=>Result<string>.Failure(CoreErrorCode.SourceUnavailable,"预览中不写出文件。");
    private sealed class Request : IDisposable { public void Dispose(){} }
    private Reference Read(string id)=>new(image?.Invoke(id)??Tuple.Create(2,1,new byte[]{246,221,106,255,53,121,168,255}));

    private sealed class Reference : IWorkshopCropSource
    {
        private readonly WorkshopRaster raster;
        public int SourceWidth {get;}
        public int SourceHeight {get;}
        internal Reference(Tuple<int,int,byte[]> input)
        {
            var (width,height,rgba)=input;
            SourceWidth=width; SourceHeight=height;
            raster=new WorkshopRaster(width,height,(x,y)=>{
                int i=4*(width*y+x);
                return (uint)(rgba[i]<<24|rgba[i+1]<<16|rgba[i+2]<<8|rgba[i+3]);
            });
        }
        public Result<byte[]> Preview(int w,int h)=>Result<byte[]>.Success(raster.Preview(w,h));
        public Result<PixelArt> ConvertArt(int size,ArtworkFit fit,int zoom,int x,int y)=>
            Result<PixelArt>.Success(raster.Convert(size,size,fit,zoom,x,y));
        public Result<byte[]> Sample(int w,int h,int zoom,int x,int y)=>Preview(w,h);
        public void Dispose(){}
    }
}
