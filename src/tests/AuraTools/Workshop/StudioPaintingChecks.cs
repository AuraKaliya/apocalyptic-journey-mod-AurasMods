using System;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Core.Workshop;

namespace Aura.Content.Tests;

internal static class StudioPaintingChecks
{
    internal static void Run(RoundServices world,Func<ViewHost.Instance> current)
    {
        void Check(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException(message);
        }
        void Press(string key,string? value=null)
        {
            var view=current();
            Check(view.Components.TryGetValue(key,out var action)&&action.Enabled,"Missing art command "+key);
            var result=world.Views.Input(view,key,value);
            Check(result.IsSuccess,result.IsSuccess?"":result.Error.Message);
        }
        PixelCanvas Board()=>current().Components["Paint"].Pixels!;
        var start=Board();
        Check(start.Width==128&&start.Rgba.Any(b=>b!=0),"The painting fixture needs a populated 128 × 128 canvas.");
        Press("Size64");
        var size=current();
        Check(!size.Components.ContainsKey("Paint")&&size.Components["BeforeArt"].Pixels!.Width==128&&
            size.Components["AfterArt"].Pixels!.Width==64,"Reduction must show two independent rasters before applying.");
        Press("CancelResize");
        Check(start.Rgba.SequenceEqual(Board().Rgba)&&start.Viewport==Board().Viewport,"Cancelling reduced the canvas or reset its camera.");
        Press("Swatches","10");
        uint yellow=Board().BrushRgba;
        Press("Paint","@Erase");
        Check(Board().BrushRgba==0,"Eraser must clear alpha.");
        Press("Paint","0,1,2");
        Check(Board().Rgba.Take(12).All(x=>x==0),"Eraser did not erase.");
        Press("Paint","@Pencil");
        Check(Board().BrushRgba==yellow&&yellow!=0,"Pencil lost the previous pigment.");
        Press("Paint","@WorkUndo");
        Check(Board().Rgba.SequenceEqual(start.Rgba),"A stroke must be a single history step.");
        Press("Paint","@Flood");Press("Paint","@Picker");Press("Paint","0");
        Check(current().Components["Flood"].Selected&&Board().BrushRgba==0xffffffff,
            "Color sampler must restore the prior tool and pick original ink.");
        Press("RecentColors","1");
        Check(Board().BrushRgba==yellow,"The previous color is not selectable.");
        Press("Pan");Check(Board().Gesture==PixelCanvasGesture.Pan,"Pan must not start a paint stroke.");
        Press("Pencil");Press("ClearArt");Check(Board().Rgba.All(n=>n==0),"Clear did not clear the full frame.");
        Press("WorkUndo");Check(Board().Rgba.SequenceEqual(start.Rgba),"Clear must be reversible.");
        var original=new WorkshopRaster(2,2,(x,y)=>y==0?0x0000ffffU:0xff0000ffU);
        var picture=original.Preview(2,2);
        Check(picture[0]==255&&picture[2]==0&&picture[8]==0&&picture[10]==255,"Original preview flipped the source.");
        var crop=new PixelCrop(400,200,64,100,16,10);
        Check(crop.Width==.5&&crop.Height==1&&crop.Left==.125&&crop.Top==0,"Crop guides diverged from covered pixels.");
        var swatches=PixelCanvas.Swatches(8,1,new[]{yellow},yellow);
        var stroke=new PixelStroke();
        stroke.Add(swatches,.8,.25,(_,_)=>throw new InvalidOperationException("Empty swatch painted."));
        Check(stroke.Complete(swatches)==null,"Empty swatch slots must ignore input.");
    }
}
