using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    // In build 25641160 the same frame sequence is opened for Length and [0].
    // Keep the cache on the method stack. Redirects, other controls and other
    // resource requests continue to go through ResourceLoader normally.
    private static MethodInfo EnemyInit()=>AccessTools.DeclaredMethod(typeof(EnemyItem),"$Rougamo_Init",new[]{typeof(DataConfig)});
    private static bool ReadsPortrait(CodeInstruction instruction)=>
        instruction.opcode==OpCodes.Call&&instruction.operand is MethodInfo method&&method.IsGenericMethod&&
        method.DeclaringType==typeof(ResourceLoader)&&method.Name==nameof(ResourceLoader.LoadAll)&&
        method.ReturnType==typeof(Sprite[])&&method.GetParameters().Length==1&&method.GetParameters()[0].ParameterType==typeof(string);
    private void InstallEnemyPortraitRead()
    {
        try
        {
            patches.Patch(EnemyInit(),transpiler:new HarmonyMethod(typeof(NativeMediaSignals),nameof(ReusePortraitRead)));
        }
        catch(Exception ex)
        {
            Diag.For(log,"presentation.signal-unavailable")?.Write(("point","EnemyItem.Init"),("reason",ex.GetBaseException()));
        }
    }
    private static IEnumerable<CodeInstruction> ReusePortraitRead(IEnumerable<CodeInstruction> instructions,ILGenerator generator)
    {
        var code=instructions.ToList();
        var reads=code.Where(ReadsPortrait).ToArray();
        if(reads.Length!=2||reads.Any(i=>i.blocks.Count!=0))return code;
        var key=generator.DeclareLocal(typeof(string));
        var frames=generator.DeclareLocal(typeof(Sprite[]));
        var reuse=AccessTools.DeclaredMethod(typeof(NativeMediaSignals),nameof(PortraitFrames));
        foreach(var read in reads)
        {
            int i=code.IndexOf(read);
            // Mutate the existing instruction to retain any incoming labels.
            read.opcode=OpCodes.Ldloca;
            read.operand=key;
            code.Insert(i+1,new CodeInstruction(OpCodes.Ldloca,frames));
            code.Insert(i+2,new CodeInstruction(OpCodes.Call,reuse));
        }
        return code;
    }
    private static Sprite[] PortraitFrames(string path,ref string? key,ref Sprite[]? frames)
    {
        if(frames==null||path!=key)
        {
            key=path;
            frames=ResourceLoader.LoadAll<Sprite>(path);
        }
        return frames;
    }
}
