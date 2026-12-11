using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private static readonly MethodInfo NativeRoll=AccessTools.Method(typeof(ScriptExecutor.DiceWrapper),nameof(ScriptExecutor.DiceWrapper.Roll));
    private static readonly MethodInfo IdentifiedRoll=AccessTools.Method(typeof(CareerRuleService),nameof(RollCompiled));
    private static readonly MethodInfo RememberOwner=AccessTools.Method(typeof(CareerRuleService),nameof(RememberCompiledOwner));
    private readonly ConditionalWeakTable<object,CompiledDieOwner> compiledDiceOwners=new();
    private readonly HashSet<Type> diceClosures=new();

    private sealed class CompiledDieOwner
    {
        internal readonly ScriptExecutor Source;
        private readonly IDataConfig Config;
        private readonly IStatusManager Body;
        private readonly RoleTable Player;
        private readonly object? Epoch;

        internal CompiledDieOwner(ScriptExecutor source)
        {
            Source=source;Config=source.dataConfig;Body=source.Self;Player=RoleTable.Instance;Epoch=FightManager.Instance?.TempVarsMap;
        }
        internal bool Matches()=>ReferenceEquals(Source.dataConfig,Config)&&ReferenceEquals(Source.Self,Body)&&
            ReferenceEquals(RoleTable.Instance,Player)&&ReferenceEquals(FightManager.Instance?.TempVarsMap,Epoch);
    }

    // Precompiled game scripts keep the shared die in a closure. Bind that closure to the same executor
    // that registered it. Leave random ordering selectors and calls to the underlying range RNG untouched.
    private void AttachCompiledDice(Harmony patches)
    {
        var game=typeof(ScriptExecutor).Assembly.GetReferencedAssemblies().FirstOrDefault(a=>a.Name=="AllScripts");
        var root=game==null?null:Assembly.Load(game).GetType("AllScripts.AllScripts");
        if(root==null){Diag.For(log, "dice.compiled-source-unavailable")?.Write();return;}
        var operands=new Dictionary<int,bool>();
        int hooked=0;
        foreach(var script in root.GetNestedTypes(BindingFlags.Public|BindingFlags.NonPublic))
        {
            var start=script.GetMethod("Execute",BindingFlags.Static|BindingFlags.Public,null,new[]{typeof(ScriptExecutor)},null);
            if(start==null)continue;
            var nested=NestedScripts(script).ToArray();
            var methods=nested.SelectMany(t=>t.GetMethods(BindingFlags.DeclaredOnly|BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)).ToArray();
            var consumers=methods.Where(m=>HasRollReference(m,operands)&&!DiceSortKey(m)).ToArray();
            if(consumers.Length==0)continue;
            foreach(var t in nested.Where(t=>t!=script))diceClosures.Add(t);
            foreach(var m in methods)
            {
                bool consumes=consumers.Contains(m);
                if(m.IsStatic&&m!=start||!consumes&&m!=start&&!AllocatesDiceClosure(m))continue;
                patches.Patch(m,transpiler:new HarmonyMethod(typeof(CareerRuleService),nameof(BindCompiledDice)));
            }
            hooked+=consumers.Length;
        }
        Diag.For(log, "dice.compiled-sources")?.Write(("registered", hooked));
    }

    private static IEnumerable<Type> NestedScripts(Type current)
    {
        yield return current;
        foreach(var child in current.GetNestedTypes(BindingFlags.Public|BindingFlags.NonPublic))
            foreach(var t in NestedScripts(child))yield return t;
    }
    private static bool DiceSortKey(MethodInfo m)
    {
        var args=m.GetParameters();
        return m.ReturnType==typeof(int)&&args.Length==1&&
            (typeof(IDataConfig).IsAssignableFrom(args[0].ParameterType)||typeof(IBuffItem).IsAssignableFrom(args[0].ParameterType));
    }
    private static bool HasRollReference(MethodInfo site,Dictionary<int,bool> known)
    {
        var bytes=site.GetMethodBody()?.GetILAsByteArray();
        if(bytes==null)return false;
        for(int i=0;i+4<bytes.Length;i++)
        {
            if((bytes[i]!=OpCodes.Callvirt.Value&&bytes[i]!=OpCodes.Call.Value)||bytes[i+4]!=0x0a)continue;
            int token=BitConverter.ToInt32(bytes,i+1);
            if(!known.TryGetValue(token,out bool matches))
            {
                try{matches=Equals(site.Module.ResolveMethod(token),NativeRoll);}
                catch(ArgumentException){matches=false;}
                known[token]=matches;
            }
            if(matches)return true;
        }
        return false;
    }
    private bool AllocatesDiceClosure(MethodInfo method)
    {
        var bytes=method.GetMethodBody()?.GetILAsByteArray();
        if(bytes==null)return false;
        for(int i=0;i+4<bytes.Length;i++)
        {
            if(bytes[i]!=OpCodes.Newobj.Value||(bytes[i+4]!=0x06&&bytes[i+4]!=0x0a))continue;
            try{if(method.Module.ResolveMethod(BitConverter.ToInt32(bytes,i+1)) is ConstructorInfo ctor&&diceClosures.Contains(ctor.DeclaringType!))return true;}
            catch(ArgumentException){continue;}
        }
        return false;
    }
    private static IEnumerable<CodeInstruction> BindCompiledDice(IEnumerable<CodeInstruction> instructions,MethodBase __originalMethod)
    {
        var service=CareerScriptBridge.Current;
        foreach(var ins in instructions)
        {
            if(ins.Calls(NativeRoll)&&__originalMethod is MethodInfo site&&!DiceSortKey(site))
            {
                var invoke=new CodeInstruction(OpCodes.Call,IdentifiedRoll);
                invoke.blocks.AddRange(ins.blocks.Where(b=>b.blockType==ExceptionBlockType.EndExceptionBlock));
                ins.blocks.RemoveAll(b=>b.blockType==ExceptionBlockType.EndExceptionBlock);
                ins.opcode=OpCodes.Ldarg_0;ins.operand=null;
                yield return ins;yield return invoke;
            }
            else
            {
                yield return ins;
                if(ins.opcode!=OpCodes.Newobj||ins.operand is not ConstructorInfo ctor||service?.diceClosures.Contains(ctor.DeclaringType!)!=true)continue;
                yield return new CodeInstruction(OpCodes.Dup);
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Call,RememberOwner);
            }
        }
    }
    private static void RememberCompiledOwner(object created,object parent)
    {
        var service=CareerScriptBridge.Current;if(service==null)return;
        var owner=parent is ScriptExecutor source?new CompiledDieOwner(source):
            service.compiledDiceOwners.TryGetValue(parent,out var captured)?captured:null;
        if(owner!=null)service.compiledDiceOwners.Add(created,owner);
    }
    private static Dice.State RollCompiled(ScriptExecutor.DiceWrapper die,int? target,object context)
    {
        var service=CareerScriptBridge.Current;
        if(context is ScriptExecutor executing)return RollFromSource(die,target,executing);
        if(service!=null&&service.compiledDiceOwners.TryGetValue(context,out var owner)&&owner.Matches())
            return RollFromSource(die,target,owner.Source);
        var prior=diceRequest;
        try{diceRequest=null;return die.Roll(target);}
        finally{diceRequest=prior;}
    }
}
