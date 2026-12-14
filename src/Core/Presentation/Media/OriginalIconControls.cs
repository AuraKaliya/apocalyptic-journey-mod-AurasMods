using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Presentation;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private sealed class BuffGeneration {internal long Number;}
    private sealed class BuffLoad
    {
        internal BuffItem Item=null!;internal BuffItemConfig Config=null!;internal StatusManager Status=null!;internal BuffBarUI Bar=null!;
        internal long Generation;internal BuffLoad? Parent;
    }
    private static readonly ConditionalWeakTable<BuffItem,BuffGeneration> buffSources=new();
    [ThreadStatic] private static BuffLoad? preparingBuffIcon;
    private void InstallBuffFrames()
    {
        try
        {
            var original=AccessTools.Method(typeof(BuffItem),"$Rougamo_Init")??throw new MissingMethodException();
            patches.Patch(original,prefix:new HarmonyMethod(typeof(NativeMediaSignals),nameof(NewBuffIcon)),
                transpiler:new HarmonyMethod(typeof(NativeMediaSignals),nameof(ObserveBuffSprite)),finalizer:new HarmonyMethod(typeof(NativeMediaSignals),nameof(EndBuffIcon)));
        }
        catch(Exception e){Diag.For(log, "presentation.signal-unavailable")?.Write(("point", "BuffItem.Init.Icon"), ("reason", e.GetBaseException()));}
    }
    private static void NewBuffIcon(BuffItem __instance,BuffItemConfig __0,StatusManager __1,BuffBarUI __2,out BuffLoad? __state)
    {
        __state=null;if(__instance==null)return;
        var epoch=buffSources.GetValue(__instance,_=>new BuffGeneration());
        __state=new BuffLoad{Item=__instance,Config=__0,Status=__1,Bar=__2,Generation=++epoch.Number,Parent=preparingBuffIcon};
        preparingBuffIcon=__state;
        Guard(h=>{if(__instance.transform.Find("Content/Image")?.GetComponent<SpriteRenderer>() is SpriteRenderer renderer)h.DropIcon(renderer.GetInstanceID());});
    }
    private static void EndBuffIcon(BuffLoad? __state)
    {if(__state!=null&&ReferenceEquals(preparingBuffIcon,__state))preparingBuffIcon=__state.Parent;}
    private static IEnumerable<CodeInstruction> ObserveBuffSprite(IEnumerable<CodeInstruction> instructions)
    {
        var body=instructions.ToList();
        var refs=body.Select((instruction,index)=>(instruction,index)).Where(p=>p.instruction.opcode==OpCodes.Newobj&&
            p.instruction.operand is ConstructorInfo constructor&&constructor.DeclaringType==typeof(Action<Sprite>)).ToArray();
        if(refs.Length!=1||refs[0].index<1||body[refs[0].index-1].opcode!=OpCodes.Ldftn||
            body[refs[0].index-1].operand is not MethodInfo callback||callback.DeclaringType!=typeof(BuffItem))
            throw new InvalidOperationException("原 BuffItem 加载图标的回调结构不匹配。");
        body.InsertRange(refs[0].index+1,new[]{new CodeInstruction(OpCodes.Ldarg_0),new CodeInstruction(OpCodes.Ldarg_1),
            new CodeInstruction(OpCodes.Ldarg_2),new CodeInstruction(OpCodes.Ldarg_3),
            new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(NativeMediaSignals),nameof(WatchBuffSprite)))});
        return body;
    }
    private static Action<Sprite> WatchBuffSprite(Action<Sprite> native,BuffItem item,BuffItemConfig config,StatusManager status,BuffBarUI bar)
    {
        var h=current;
        var original=preparingBuffIcon;
        if(h==null||item==null||original==null||!ReferenceEquals(original.Item,item)||!ReferenceEquals(original.Config,config)||
            !ReferenceEquals(original.Status,status)||!ReferenceEquals(original.Bar,bar))return native;
        var renderer=item.transform.Find("Content/Image")?.GetComponent<SpriteRenderer>();
        return sprite=>
        {
            // Unity's destroy token survives pool reuse. Only the current native Init may assign its asynchronous result.
            if(item==null||renderer==null||!buffSources.TryGetValue(item,out var latest)||latest.Number!=original.Generation||
                !ReferenceEquals(renderer,item.transform.Find("Content/Image")?.GetComponent<SpriteRenderer>()))return;
            if(!ReferenceEquals(preparingBuffIcon,original)&&(!ReferenceEquals(item.buffConfig,config)||!ReferenceEquals(item.status,status)||
                !ReferenceEquals(item.buffBarUI,bar)||bar==null||!bar.BuffDic.TryGetValue(config.BuffId,out var live)||!ReferenceEquals(live,item)))return;
            native(sprite);
            if(!ReferenceEquals(current,h)||item==null||sprite==null||latest.Number!=original.Generation)return;
            Guard(_=>h.BindBuffSprite(item,config,status,bar,sprite));
        };
    }
    private void BindBuffSprite(BuffItem item,BuffItemConfig config,StatusManager status,BuffBarUI bar,Sprite native)
    {
        var renderer=item.transform.Find("Content/Image")?.GetComponent<SpriteRenderer>();var fight=FightManager.Instance;
        if(renderer==null||renderer.sprite!=native||fight==null||fight.IsFake||FightUI.IsReset)return;
        var epoch=fight.TempVarsMap;string id=config.BuffId;
        AddIcon(renderer,item.gameObject,id,PresentationSlot.BuffIcon,native,()=>item!=null&&bar!=null&&status!=null&&
            ReferenceEquals(fight,FightManager.Instance)&&ReferenceEquals(fight.TempVarsMap,epoch)&&!fight.IsFake&&!FightUI.IsReset&&
            ReferenceEquals(item.buffConfig,config)&&ReferenceEquals(item.status,status)&&ReferenceEquals(item.buffBarUI,bar)&&
            bar.BuffDic.TryGetValue(id,out var live)&&ReferenceEquals(live,item),()=>renderer.sprite,s=>renderer.sprite=s,
            ()=>fight.statuses.TryGetValue(status.InstanceId,out var enrolled)&&ReferenceEquals(status,enrolled));
    }
    private void DiscoverOpenBuffIcons()
    {
        foreach(var item in UnityEngine.Object.FindObjectsByType<BuffItem>(FindObjectsSortMode.None))
        {
            if(item.buffConfig is not BuffItemConfig config||item.status is not StatusManager status||item.buffBarUI==null||
                !media.HasPresentation(PresentationSlot.BuffIcon,config.BuffId)||
                item.transform.Find("Content/Image")?.GetComponent<SpriteRenderer>() is not SpriteRenderer renderer||renderer.sprite==null||
                icons.ContainsKey(renderer.GetInstanceID())||string.IsNullOrWhiteSpace(config.Icon))continue;
            // This original load may predate the hooks. Compare its real sprite or complete pixels to the exact active source.
            Texture2D? sample=null;
            try
            {
                var visible=renderer.sprite;bool same;
                if(config.Icon.StartsWith("Mods/",StringComparison.Ordinal))
                {
                    string root=Path.GetFullPath(Globals.ModsPath).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar;
                    string path=Path.GetFullPath(ResourceLoader.ResolveModPath(config.Icon));
                    if(!path.StartsWith(root,StringComparison.OrdinalIgnoreCase))continue;
                    if(!Path.HasExtension(path))path=new[]{".png",".jpg",".jpeg"}.Select(ext=>path+ext).FirstOrDefault(File.Exists)??"";
                    if(!File.Exists(path)||new FileInfo(path).Length>16*1024*1024||!visible.texture.isReadable)continue;
                    sample=new Texture2D(2,2);
                    same=ImageConversion.LoadImage(sample,File.ReadAllBytes(path))&&visible.rect==new Rect(0,0,sample.width,sample.height)&&
                        visible.texture.width==sample.width&&visible.texture.height==sample.height&&visible.texture.GetPixels32().SequenceEqual(sample.GetPixels32());
                }
                else same=!Path.HasExtension(config.Icon)&&Resources.Load<Sprite>(config.Icon)==visible;
                if(same)BindBuffSprite(item,config,status,item.buffBarUI,visible);
            }
            catch(Exception error){Diag.For(log, "presentation.icon-original-unavailable")?.Write(("buff", config.BuffId), ("reason", error.GetType().Name));}
            finally
            {
                if(sample!=null)UnityEngine.Object.Destroy(sample);
            }
        }
    }

    private sealed class ChoiceIcons
    {
        internal ChoiceIcons? Parent;
        internal BlessingChoiceGenerator Generator=null!;
        internal Transform Root=null!;
        internal HashSet<GameObject> Prior=new();
        internal DataConfig[][]? Rows;
    }
    private ChoiceIcons? choiceFrames;
    private void InstallChoiceFrames()
    {
        Hook(typeof(BlessingChoiceGenerator),"$Rougamo_CreateBlessUI",nameof(BeginChoiceIcons),null,finalizer:nameof(EndChoiceIcons));
        Hook(typeof(BlessingChoiceGenerator),"GenerateThreeOptions",null,nameof(CaptureChoiceIcons));
        Hook(typeof(BlessingChoiceGenerator),"GenerateHighOptions",null,nameof(CaptureChoiceIcons));
    }
    private static void BeginChoiceIcons(BlessingChoiceGenerator __instance,Transform __0,out ChoiceIcons? __state)
    {
        var h=current;__state=null;
        if(h==null||!h.owner.HasLocalPlayer||__0==null)return;
        var frame=new ChoiceIcons{Generator=__instance,Root=__0,Parent=h.choiceFrames};
        foreach(Transform old in __0)frame.Prior.Add(old.gameObject);
        h.choiceFrames=frame;__state=frame;
    }
    private static void CaptureChoiceIcons(BlessingChoiceGenerator __instance,List<Tuple<List<DataConfig>,List<DataConfig>>> __result)
    {
        var frame=current?.choiceFrames;
        if(frame!=null&&ReferenceEquals(frame.Generator,__instance)&&frame.Rows==null&&__result!=null)
            frame.Rows=__result.Select(group=>group.Item1.ToArray()).ToArray();
    }
    private static Exception? EndChoiceIcons(ChoiceIcons? __state,Exception? __exception)
    {
        var h=current;
        if(h!=null&&__state!=null&&ReferenceEquals(h.choiceFrames,__state))
        {
            h.choiceFrames=__state.Parent;
            Guard(_=>h.BindChoiceIcons(__state,__exception==null));
        }
        return __exception;
    }
    private void BindChoiceIcons(ChoiceIcons frame,bool completed)
    {
        if(frame.Root==null)return;
        const string list="Window Manager/Windows/牌堆/Content/List View Custom/List";
        var created=frame.Root.Cast<Transform>().Where(t=>!frame.Prior.Contains(t.gameObject)&&t.Find(list)!=null).ToArray();
        if(frame.Parent!=null&&frame.Parent.Root==frame.Root)foreach(var child in created)frame.Parent.Prior.Add(child.gameObject);
        if(!completed||created.Length!=1||frame.Rows==null||frame.Rows.Length!=3)return;
        var window=created[0];var host=window.Find(list);
        for(int i=0;i<frame.Rows.Length;i++)
        {
            var parent=host.Find("Blessing"+(i+1)+"/BlessingList");if(parent==null)continue;
            var controls=parent.Cast<Transform>().Where(t=>t.name=="SampleItem(Clone)").ToArray();
            var rows=frame.Rows[i];if(rows.Length!=controls.Length)continue;
            for(int n=0;n<rows.Length;n++)
            {
                var target=controls[n].Find("Icon/Icon")?.GetComponent<Image>();var row=rows[n];
                if(target==null||target.sprite==null||row.Type!=DataType.Bless)continue;
                BindIcon(target.transform,window.gameObject,row,PresentationSlot.BlessingIcon,target.sprite,
                    ()=>window!=null&&frame.Root!=null&&window.parent==frame.Root&&target!=null&&parent!=null&&target.transform.IsChildOf(parent));
            }
        }
    }
}
