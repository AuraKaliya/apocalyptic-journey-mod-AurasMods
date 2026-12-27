using System.Collections.Generic;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

// Only the authored scenery renderers under com belong to this projection. SceneInfo, lights,
// groundPos and objects such as the reels in SlotMachScene must continue running.
internal sealed class BattlefieldDecorations
{
    private readonly List<Renderer> targets=new();
    private readonly List<Renderer> changed=new();
    internal static Transform? Ground(GameObject scene)=>scene.transform.Find("com/groundPos")??scene.transform.Find("groundPos");
    internal static BattlefieldDecorations? Identify(GameObject scene)=>Inspect(scene,r=>r.sortingLayerName);
    internal static BattlefieldDecorations? Inspect(GameObject scene,System.Func<Renderer,string> layerOf)
    {
        var root=scene.transform.Find("com");
        if(root==null||Ground(scene)==null)return null;
        var result=new BattlefieldDecorations();
        bool far=false,middle=false;
        foreach(var r in root.GetComponentsInChildren<Renderer>(true))
        {
            string layer=layerOf(r);
            if(layer!="background"&&layer!="middleground"&&layer!="foreground")continue;
            var node=r.transform;
            while(node.parent!=null&&node.parent!=root)node=node.parent;
            bool group=scene.name switch
            {
                "Forest" or "BalancedHolySee" or "Castle" or "Courtyard" or "DemonKing" or "DollFairyTale" or "Chessboard" or "Curia"=>
                    node.name is "远景" or "中景" or "前景"||scene.name=="Castle"&&node.name is "rain" or "fog",
                "PuppetTheater"=>node.name is "background" or "Center" or "Ground" or "Judges' panel" or "house" or "PumpkinList" or "OtherItemList",
                "SlotMachScene"=>node.name is "Background" or "Middle" or "Fore",
                "Break-Night"=>node.name is "background" or "background (1)" or "eatList" or "chef" or "Plant" or "table" or "table1" or "Box" or "LeftBox" or "sideItem" or "chandelier" or "ground" or "foreground",
                _=>false
            };
            if(!group||!(r is SpriteRenderer||scene.name=="Castle"&&r.GetType().Name=="VFXRenderer"))return null;
            far|=layer=="background";middle|=layer=="middleground";
            result.targets.Add(r);
        }
        return far&&middle?result:null;
    }

    internal void Hide()
    {
        foreach(var target in targets)
            if(target!=null&&!target.forceRenderingOff)
            {
                changed.Add(target);
                target.forceRenderingOff=true;
            }
    }

    // The native mirrored floor draws a separate sprite under each actor, outside com.
    // Never disable the FightObject or change its animation/ShowRef state.
    private readonly List<SpriteRenderer> mirrors=new();
    internal void UpdateMirrors(List<SpriteRenderer> present)
    {
        for(int i=mirrors.Count-1;i>=0;i--)
        {
            var old=mirrors[i];if(old!=null&&present.Contains(old))continue;
            if(old!=null)old.forceRenderingOff=false;
            mirrors.RemoveAt(i);
        }
        foreach(var next in present)
            if(next!=null&&!next.forceRenderingOff)
            {
                if(!mirrors.Contains(next))mirrors.Add(next);
                next.forceRenderingOff=true;
            }
    }

    internal void Restore()
    {
        foreach(var r in changed)if(r!=null&&r.forceRenderingOff)r.forceRenderingOff=false;
        changed.Clear();
        foreach(var reflected in mirrors)if(reflected!=null)reflected.forceRenderingOff=false;
        mirrors.Clear();
    }
}
