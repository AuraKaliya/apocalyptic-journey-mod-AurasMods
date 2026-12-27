using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Presentation;

namespace Aura.Content.Tests;

internal static class StudioArtworkGalleryChecks
{
    internal static void Run(string root,Assembly runtime)
    {
        using var view=new StudioPreviewSession(runtime,Path.GetFullPath(Path.Combine(root,"gallery","card-images")),"CardStudioPainting");
        ViewComponent Get(string key)=>view.Current.Components[key];
        void Check(bool success,string outcome)
        {
            if(!success)throw new InvalidDataException("卡图再创作 / "+outcome);
        }
        var before=Get("Paint").Pixels!.Rgba.ToArray();
        const string pick="ArtPick/Terrias_terrias_morning_light_bulwark";
        view.Send("GameArt");view.Send("ArtSourceGame");
        Check(!view.Current.Components.ContainsKey(pick)&&!Get("Recreate").Enabled,"游戏来源误入 MOD 素材");
        foreach(var alias in new[]{"亏空","生机窃取"})
        {
            view.Send("ArtSearch",alias);
            Check(Get("ArtCount").Text=="共 1 幅"&&Get("ArtPick/void_study").Text.StartsWith("无力感"),"关联牌名未指向同一素材");
        }
        view.Send("ArtSourceMod");view.Send("ArtSearch","晨光");
        Check(Get(pick).Artwork?.UseTableIcon==true&&Get("ArtCount").Text=="共 1 幅","按名称筛选且跳过个人换肤");
        view.Send(pick);view.Send("ArtSize128");view.Send("TrialArt");
        Check(Get("ArtTrialProof").Card?.Art?.Width==128,"试装未采用当前选择的尺寸");
        view.Send("Close");view.Send("Close");
        Check(Get("Paint").Pixels!.Rgba.SequenceEqual(before),"两次返回应依次取消试装和选图，不覆盖已绘制像素");
        view.Send("GameArt");view.Send(pick);
        Check(Get("ArtConverted").Pixels!.Width==64,"再次打开应沿用原画布尺寸");
        view.Send("ArtSize128");
        var preview=Get("ArtConverted").Pixels!;
        view.Send("TrialArt");
        var card=Get("ArtTrialProof").Card!.Art!;
        Check(card.Width==128&&card.Rgba.SequenceEqual(preview.Rgba),"试装卡牌与限色预览不同");
        view.Send("TrialArt");view.Send("Recreate");
        Check(Get("Paint").Pixels!.Rgba.SequenceEqual(preview.Rgba)&&Get("Paint").Pixels!.Width==128,
            "确认时应应用预览的同一份像素");
        view.Send("WorkUndo");
        Check(Get("Paint").Pixels!.Rgba.SequenceEqual(before)&&Get("Paint").Pixels!.Width==64,
            "一次撤销应同时恢复尺寸与内容");
        view.Send("ImportImage");view.Send("Crop128");view.Send("Cover");
        view.Send("ZoomIn");view.Send("CropFrame","24,0");
        var expected=Get("CropResult").Pixels!.Rgba.ToArray();
        view.Send("ApplyCrop");
        Check(Get("Paint").Pixels!.Width==128&&Get("Paint").Pixels!.Rgba.SequenceEqual(expected),
            "应用后像素与裁剪结果不同");
        view.Send("ImportImage");view.Send("Crop64");view.Send("Close");
        Check(Get("Paint").Pixels!.Rgba.SequenceEqual(expected),"取消裁剪改动了当前画布");
        view.Send("WorkUndo");
        Check(Get("Paint").Pixels!.Rgba.SequenceEqual(before),"取消裁剪消耗了绘制撤销记录");
    }
}
