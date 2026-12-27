using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Presentation.Media;
using HarmonyLib;
using UnityEngine;

namespace Aura.Core.Adventure.Modes;

// The game's custom LoadAll supports Texture and Sprite, but MapItem requests
// Texture2D and indexes Idle[0] on a miss. Intercept only its fight /Map read.
internal sealed partial class NativeModes
{
    private readonly HashSet<ChapterFrame> frames=new();
    private bool chapterFramesUnavailable;
    private void AttachChapterFrames()
    {
        try
        {
            var init=AccessTools.DeclaredMethod(typeof(MapItem),"$Rougamo_Init",new[]{typeof(MapTree.Node)});
            patches.Patch(init,prefix:new HarmonyMethod(typeof(NativeModes),nameof(RebindChapterItem)),
                transpiler:new HarmonyMethod(typeof(NativeModes),nameof(MapFrameRead)));
        }
        catch(Exception error)
        {
            chapterFramesUnavailable=true;
            FrameError("MapItem.Init",error);
        }
    }
    private static void RebindChapterItem(MapItem __instance)
    {
        if(current is not {} h)return;
        if(h.frames.Count>0&&__instance.GetComponent<ChapterFrame>() is {} old)old.Retire();
        if(h.chapterArt.Count>0&&__instance.GetComponent<ChapterCard>() is {} prior)prior.Retire();
    }
    private static IEnumerable<CodeInstruction> MapFrameRead(IEnumerable<CodeInstruction> instructions)
    {
        var code=instructions.ToList();
        var reads=code.Where(i=>i.opcode==OpCodes.Call&&i.operand is MethodInfo m&&m.DeclaringType==typeof(ResourceLoader)&&
            m.Name==nameof(ResourceLoader.LoadAll)&&m.ReturnType==typeof(Texture2D[])&&m.GetParameters().Length==1&&
            m.GetParameters()[0].ParameterType==typeof(string)).ToArray();
        int at=reads.Length==3?code.IndexOf(reads[0]):-1;
        if(at<2||code[at-2].opcode!=OpCodes.Ldstr||!Equals(code[at-2].operand,"/Map")||reads[0].blocks.Count!=0)
            throw new InvalidOperationException("MapItem.Init no longer has the expected map frame read.");
        reads[0].opcode=OpCodes.Ldarg_0;reads[0].operand=null;
        code.Insert(at+1,new CodeInstruction(OpCodes.Call,AccessTools.DeclaredMethod(typeof(NativeModes),nameof(ReadChapterFrame))));
        return code;
    }

    private static Texture2D[] ReadChapterFrame(string folder,MapItem item)
    {
        if(!folder.StartsWith("Mods/",StringComparison.Ordinal)||!folder.EndsWith("/Map",StringComparison.Ordinal)||
            CurrentRoute(out var host) is not ModeRoute route||item.node?.data==null||
            !route.Nodes.Any(n=>n.Kind==RouteNodeKind.Encounter&&Matches(item.node,n)))
            return ResourceLoader.LoadAll<Texture2D>(folder);
        try
        {
            var media=host!.World.RouteMedia??throw new InvalidOperationException("地图图像服务尚未就绪。");
            var tables=Singleton<GameConfigManager>.Instance;
            var level=tables.AllowedRow(DataType.Level,item.node.data["NodeId"]);
            if(level==null||!level["EnemyIds"].Replace(" ","").Split(',').Any(id=>
                tables.AllowedRow(DataType.Enemy,id) is {} actor&&actor["Animation"]+"/Map"==folder))
                throw new InvalidOperationException("当前战斗未声明这组地图图像。");
            foreach(string path in new[]{folder,folder.Substring(0,folder.Length-4)+"/Idle"})
            {
                try
                {
                    foreach(var file in media.FrameSources(path))
                    {
                        ResourceLease<Sprite>? held=null;
                        try
                        {
                            held=media.Resources.Sprite(file);
                            var texture=held.Value.texture;
                            if(texture==null)continue;
                            var lease=item.GetComponent<ChapterFrame>()??item.gameObject.AddComponent<ChapterFrame>();
                            lease.Bind(held,host.frames);held=null;
                            return new[]{texture};
                        }
                        catch(Exception error){host.FrameError(file.Name,error);}
                        finally{held?.Dispose();}
                    }
                }
                catch(Exception error){host.FrameError(path,error);}
            }
            throw new InvalidOperationException("战斗地图图像及待机帧均不可用。");
        }
        catch(Exception error){host!.FrameError(folder,error);}
        // A placeholder must also be a non-empty array so the native stat and
        // input setup can complete. Never transfer ownership of a host texture.
        Texture2D? fallback=null;
        try{fallback=ResourceLoader.Load<Texture2D>("Icon/Map/事件  新的故事");}
        catch(Exception error){host!.FrameError(folder,error);}
        return new[]{fallback!=null?fallback:Texture2D.whiteTexture};
    }
    private void FrameError(string id,Exception error)=>
        Diag.For(World.Log,"mode.chapter-art-unavailable")?.Write(("node",id),("reason",error.GetBaseException()));
}

internal sealed class ChapterFrame:MonoBehaviour
{
    private ResourceLease<Sprite>? image;
    private HashSet<ChapterFrame>? mounted;
    private Transform? icon;
    private Vector3 prior,written;
    internal void Bind(ResourceLease<Sprite> held,HashSet<ChapterFrame> frames)
    {
        Retire();
        var texture=held.Value.texture;
        icon=transform.Find("Front/icon");
        if(icon!=null)
        {
            prior=icon.localScale;
            written=MapArtworkBounds.FightFrame(texture.width,texture.height,prior.z);
            icon.localScale=written;
        }
        image=held;mounted=frames;frames.Add(this);
    }
    internal void Retire()
    {
        mounted?.Remove(this);mounted=null;
        if(icon!=null&&icon.localScale==written)icon.localScale=prior;
        icon=null;var held=image;image=null;held?.Dispose();
    }
    private void OnDestroy()=>Retire();
}
