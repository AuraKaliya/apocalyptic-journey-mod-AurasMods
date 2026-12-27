using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop;
using static Aura.Services.Tests.Checks;

namespace Aura.Services.Tests;

internal static class WorkshopArtworkChecks
{
    internal static void Run(string root)
    {
        CheckColorAndLayout();
        IWorkshopArtworkApi art;
        const string icon = "Icon/Card/Example";
        const string other = "Icon/Card/Other";
        WorkshopArtworkItem item;
        static ContentDefinition Definition(string path) => new("Gallery", ContentKind.Card,
            new Dictionary<string, string> {
                ["Name"] = "卡图", ["Type"] = "技能牌", ["Description"] = "预览",
                ["Icon"] = path, ["Rarity"] = "1", ["Expend"] = "1"
            });
        using (var editor = new WorkshopContext(root,provider:"GalleryMaker"))
        {
            art = (IWorkshopArtworkApi)editor.Api;
            var registration = Take(editor.Content.RegisterContent(Definition(icon)));
            item=Take(art.ListCardArt("zh-CN")).Single();
            WorkshopArtworkItem Pretend(string nativeId,string address)=>new(nativeId,address,
                item.Name,item.Origin,item.Provider,item.Aliases,item.Version);
            Check(item.Icon==icon&&item.Aliases.Single()=="卡图"&&
                art.PreviewCardArt(item,64).Error.Code == CoreErrorCode.SourceUnavailable,
                "目录卡图身份有效，离线环境不伪造宿主图像");
            Check(art.PreviewCardArt(item,129).Error.Code==CoreErrorCode.InvalidInput&&
                new[]{"Raw:private.png","Icon/Avatar/Example","Icon/../Card/Example","Icon/Card/Example.png","AuraWorkshop/hidden.png"}
                    .All(address=>art.PreviewCardArt(Pretend(item.NativeId,address),64).Error.Code==CoreErrorCode.StaleRevision),
                "拒绝无效尺寸、本地文件、目录外和工坊私图");
            var sample=new PixelArt{Width=64,Height=64,Frames={new PixelFrame{Rgba=new byte[64*64*4]}}};
            var fake=new WorkshopArtworkPreview(item,64,64,sample);
            sample.Frames[0].Rgba[0]=1;fake.Sample.Frames[0].Rgba[0]=2;
            Check(fake.Sample.Frames[0].Rgba[0]==0&&art.AcceptCardArt(fake).Error.Code==CoreErrorCode.StaleRevision,
                "预览持有独立像素且不能伪造预览回执");
            ArtworkEligibilityChecks.Run(Take(editor.Content.GetCardTable(new ContentQuery(editor.Runtime))).Rows.Single());
            bool denied = false;
            var thread = new Thread(() =>
            {
                var result = art.PreviewCardArt(item,64);
                denied = !result.IsSuccess && result.Error.Code == CoreErrorCode.NotAuthorized;
            });
            thread.Start();
            thread.Join();
            Check(denied, "后台线程不能访问宿主卡面");
            var revised = Take(editor.Content.UpdateContent(registration, registration.Revision, Definition(other)));
            var current=Take(art.ListCardArt("zh-CN")).Single();
            Check(art.PreviewCardArt(item,64).Error.Code == CoreErrorCode.StaleRevision &&
                art.PreviewCardArt(Pretend(item.NativeId+"*",other),64).Error.Code==CoreErrorCode.StaleRevision &&
                art.PreviewCardArt(current,64).Error.Code == CoreErrorCode.SourceUnavailable,
                "再创作按原生卡牌和当前有效图像地址同时复核，拒绝曾经可用的旧图或别名");
            Take(editor.Content.Unregister(revised, revised.Revision));
            Check(art.PreviewCardArt(current,128).Error.Code == CoreErrorCode.StaleRevision &&
                Take(editor.Api.ListDrafts(WorkKind.Card)).Count == 0, "已撤回的卡图不再允许转换，读取不写草稿");
        }
        Check(art.PreviewCardArt(item,64).Error.Code == CoreErrorCode.ScopeClosed,
            "关闭会话后无法通过旧接口读取游戏素材");
    }

    private static void CheckColorAndLayout()
    {
        static uint Pixel(PixelArt art, int x, int y)
        {
            int p = 4 * (y * art.Width + x);
            var rgba = art.Frames.Single().Rgba;
            return ((uint)rgba[p] << 24) | ((uint)rgba[p + 1] << 16) | ((uint)rgba[p + 2] << 8) | rgba[p + 3];
        }
        const uint red = 0xB82E35FF, blue = 0x3579A8FF;
        var edge = new WorkshopRaster(2, 1, (x, _) => x == 0 ? red : blue & 0xFFFFFF00);
        Check(WorkshopPalette.Colors.Count == 32 && WorkshopPalette.Colors[0] == 0 &&
            edge.Sample(.5, .5) == 0xB82E3580 && Pixel(edge.Convert(1, 1, ArtworkFit.Stretch), 0, 0) == red,
            "透明区域隐藏色不污染边缘，采样使用与画笔相同的 31 色加透明色板");
        var boundary = new WorkshopRaster(2, 1, (x, _) => x == 0 ? 0xB82D354Cu : 0xB82D354Du).Convert(2, 1);
        Check(Pixel(boundary, 0, 0) == 0 && Pixel(boundary, 1, 0) == red,
            "透明度门槛两侧分别映射为透明与最近的不透明色");
        var tall = new WorkshopRaster(1, 2, (_, y) => y == 0 ? red : blue);
        var square = tall.Convert(64, 64);
        Check(Pixel(square, 15, 0) == 0 && Pixel(square, 16, 0) == blue &&
            Pixel(square, 47, 63) == red && Pixel(square, 48, 63) == 0,
            "等比居中并透明补边，Unity 底行转为编辑器末行");
        square.Frames.Single().Rgba[16 * 4 + 3] = 0;
        Check(Pixel(tall.Convert(64, 64), 16, 0) == blue &&
            Pixel(tall.Convert(64, 64, ArtworkFit.Contain, 100, int.MaxValue), 0, 0) == 0 &&
            Pixel(tall.Convert(64, 64, ArtworkFit.Stretch), 0, 0) == blue,
            "修改预览不影响后续转换，平移受容器边缘约束，拉伸覆盖画布");
        var top = tall.Convert(128, 128, ArtworkFit.Cover, 200, 0, int.MaxValue);
        var bottom = tall.Convert(128, 128, ArtworkFit.Cover, 200, 0, int.MinValue);
        Check(Pixel(top, 0, 127) == blue && Pixel(bottom, 127, 0) == red,
            "覆盖裁剪以画布像素平移，正向下移保留图片上部");
    }
}
