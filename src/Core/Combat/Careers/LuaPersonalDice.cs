using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using XLua;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class LuaDice
    {
        internal readonly ConditionalWeakTable<ScriptExecutor.DiceWrapper,CompiledDieOwner> Issued=new();
    }
    private readonly ConditionalWeakTable<ScriptExecutor,LuaDice> luaDice=new();
    [ThreadStatic] private static bool registeringLuaEvent;

    private void RememberLuaDie(ScriptExecutor source,ScriptExecutor.DiceWrapper die)
    {
        var issued=luaDice.GetOrCreateValue(source).Issued;
        if(issued.TryGetValue(die,out var old)&&old.Matches())return;
        issued.Remove(die);issued.Add(die,new CompiledDieOwner(source));
    }
    private static void AttachLuaDieCalls(Harmony patches)
    {
        void BeforeAfter(MethodInfo target,string enter,string leave)=>patches.Patch(target,
            prefix:new HarmonyMethod(typeof(CareerRuleService),enter),finalizer:new HarmonyMethod(typeof(CareerRuleService),leave));
        BeforeAfter(AccessTools.Method(typeof(OverloadMethodWrap),nameof(OverloadMethodWrap.Call)),
            nameof(EnterLuaDieCall),nameof(ExitLuaDieCall));
        var wrap=AccessTools.TypeByName("XLua.CSObjectWrap.ScriptExecutorWrap");
        foreach(var name in new[]{"AddEvent","AddTempEvent","AddEventWithVar"})
        {
            BeforeAfter(AccessTools.Method(wrap,"_m_"+name),nameof(EnterLuaListener),nameof(ExitLuaListener));
            bool argument=name=="AddEventWithVar";
            var target=AccessTools.Method(typeof(ScriptExecutor),name,new[]{typeof(string),argument?typeof(Action<object>):typeof(Action)});
            patches.Patch(target,prefix:new HarmonyMethod(typeof(CareerRuleService),argument?nameof(BindLuaArgument):nameof(BindLuaAction)));
        }
        BeforeAfter(AccessTools.Method(typeof(ScriptExecutor),"CallLuaFunc"),nameof(EnterDiceScript),nameof(ExitDiceScript));
    }
    private static void EnterLuaListener(out bool __state){__state=registeringLuaEvent;registeringLuaEvent=true;}
    private static void ExitLuaListener(bool __state)=>registeringLuaEvent=__state;
    private static void BindLuaAction(ScriptExecutor __instance,ref Action __1)
    {
        if(!registeringLuaEvent||__1==null)return;
        var owner=new CompiledDieOwner(__instance);var original=__1;
        __1=()=>RunLuaListener(owner,original);
    }
    private static void BindLuaArgument(ScriptExecutor __instance,ref Action<object> __1)
    {
        if(!registeringLuaEvent||__1==null)return;
        var owner=new CompiledDieOwner(__instance);var original=__1;
        __1=arg=>RunLuaListener(owner,()=>original(arg));
    }
    private static void RunLuaListener(CompiledDieOwner issuer,Action original)
    {
        var previous=scriptSource;var request=diceRequest;bool check=readingCheckDice;
        try {scriptSource=issuer.Matches()?issuer.Source:null;diceRequest=null;readingCheckDice=false;original();}
        finally {scriptSource=previous;diceRequest=request;readingCheckDice=check;}
    }
    private struct LuaCall
    {
        internal bool Active;
        internal Tuple<ScriptExecutor,ScriptExecutor.DiceWrapper>? Previous;
    }
    private static void EnterLuaDieCall(IntPtr __0,MethodBase ___method,ObjectTranslator ___translator,out LuaCall __state)
    {
        __state=default;
        if(!Equals(___method,NativeRoll))return;
        __state.Active=true;__state.Previous=diceRequest;diceRequest=null;
        var service=CareerScriptBridge.Current;
        if(scriptSource!=null&&service!=null&&___translator.GetObject(__0,1,typeof(ScriptExecutor.DiceWrapper)) is ScriptExecutor.DiceWrapper die&&
            service.luaDice.TryGetValue(scriptSource,out var seen)&&seen.Issued.TryGetValue(die,out var owner)&&owner.Matches())
            diceRequest=Tuple.Create(scriptSource,die);
    }
    private static void ExitLuaDieCall(LuaCall __state){if(__state.Active)diceRequest=__state.Previous;}
}
