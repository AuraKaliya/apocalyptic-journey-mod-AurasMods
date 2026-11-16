using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using AuraToolsExp.BattleCore;
using Fight.ActionCommand;
using Fight.StatusCommand;
using HarmonyLib;
using MemoryPack;
using Newtonsoft.Json;

namespace AuraToolsBattleProbe;

/// <summary>Fixture-only command observation. Suppression is used only for synchronous component matrices;
/// the final real-server case leaves the original transport and settlement running.</summary>
internal sealed class NativeVitalObservation : IDisposable
{
    private static NativeVitalObservation? active;
    private readonly Harmony harmony = new("AuraToolsBattleProbe.VitalObservation");
    private readonly object listenerOwner = new();
    internal readonly List<string> Trace = new();
    internal readonly List<(string Name, string Owner, IReadOnlyDictionary<string,StateValue> Fields)> Commands = new();
    internal int HealPresentationCommands;
    internal bool Recording, Suppress;
    internal Exception? Error;
    internal Action<string,string,IReadOnlyDictionary<string,StateValue>>? Callback;
    private static readonly Dictionary<Type,Delegate> Decoders = new();
    // The game ships spans in its Mono mscorlib, whereas this probe targets net472.
    // Bind its actual codec signature at runtime instead of adding a competing span implementation.
    private static T Decode<T>(byte[] bytes)
    {
        if(!Decoders.TryGetValue(typeof(T),out var existing))
        {
            var method=typeof(MemoryPackSerializer).GetMethods(BindingFlags.Public|BindingFlags.Static).Single(x=>x.Name=="Deserialize"&&x.IsGenericMethodDefinition&&x.GetParameters().Length==2&&x.GetParameters()[0].ParameterType.IsGenericType&&x.GetParameters()[0].ParameterType.GetGenericTypeDefinition().FullName=="System.ReadOnlySpan`1").MakeGenericMethod(typeof(T));
            var span=method.GetParameters()[0].ParameterType;
            var conversion=span.GetMethods(BindingFlags.Public|BindingFlags.Static).Single(x=>x.Name=="op_Implicit"&&x.ReturnType==span&&x.GetParameters().Length==1&&x.GetParameters()[0].ParameterType==typeof(byte[]));
            var body=new DynamicMethod("DecodeNative"+typeof(T).Name,typeof(T),new[]{typeof(byte[])},typeof(NativeVitalObservation).Module,true);var il=body.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Call,conversion);il.Emit(OpCodes.Ldnull);il.Emit(OpCodes.Call,method);il.Emit(OpCodes.Ret);
            existing=body.CreateDelegate(typeof(Func<byte[],T>));Decoders.Add(typeof(T),existing);
        }
        return ((Func<byte[],T>)existing)(bytes);
    }
    internal NativeVitalObservation(params StatusManager[] statuses)
    {
        if (active != null) throw new InvalidOperationException("Vital observation already active."); active = this;
        harmony.Patch(typeof(FightManager).GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).Single(x=>x.Name=="EnqueueEvent"&&x.GetParameters().Length==1), prefix:new HarmonyMethod(typeof(NativeVitalObservation),nameof(BeforeCommand)));
        foreach(var status in statuses)
        {
            var id = status.InstanceId;
            foreach(var prefix in new[]{"HpChange","MaxHpAdd","BeforeDead","Dead","Resurrection","ResurrectionEnd","Heal"})
            { var name=prefix+id; Singleton<EventCenter>.Instance.AddEventListener(name,()=>Event(name,"",Fields()),listenerOwner); }
            Singleton<EventCenter>.Instance.AddEventListener<HurtData>("Hurt"+id, data=>Event("Hurt"+id,"HurtData",Fields(("val",StateValue.Text(data.val)),("damageType",StateValue.Text(data.damageType)),("sourceId",StateValue.Text(data.sourceId)),("fromDataId",StateValue.Text(data.fromDataId)))),listenerOwner);
            Singleton<EventCenter>.Instance.AddEventListener<OutHealData>("HealOut"+id,data=>Event("HealOut"+id,"OutHealData",Fields(("val",StateValue.Text(data.val)),("Id",StateValue.Text(data.Id)))),listenerOwner);
            Singleton<EventCenter>.Instance.AddEventListener<HealData>("Heal"+id,data=>Event("Heal"+id,"HealData",Fields(("val",StateValue.Text(data.val)),("Id",StateValue.Text(data.Id)))),listenerOwner);
        }
    }
    internal void Reset(bool suppress) { Trace.Clear(); Commands.Clear(); Error=null; Suppress=suppress; Recording=true; }
    internal void ObserveEvent(string name)=>Singleton<EventCenter>.Instance.AddEventListener(name,()=>Event(name,"",Fields()),listenerOwner);
    internal static Dictionary<string,StateValue> Fields(params (string Key, StateValue Value)[] pairs)=>pairs.ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal);
    internal static string Line(string kind,string name,string owner,IReadOnlyDictionary<string,StateValue> fields)
    {
        object Value(StateValue v)=>v.Kind switch {StateValueKind.Boolean=>v.AsBoolean(),StateValueKind.Int32=>v.AsInt32(),StateValueKind.Int64=>v.AsInt64(),StateValueKind.Float32=>"bits:"+v.AsFloat32Bits().ToString("x8",CultureInfo.InvariantCulture),StateValueKind.Text or StateValueKind.Symbol=>v.AsText(),_=>throw new NotSupportedException(v.Kind.ToString())};
        return kind+":"+name+":"+owner+":"+JsonConvert.SerializeObject(new SortedDictionary<string,object>(fields.ToDictionary(x=>x.Key,x=>Value(x.Value)),StringComparer.Ordinal));
    }
    private void Event(string name,string type,IReadOnlyDictionary<string,StateValue> fields)
    { if(!Recording)return; Trace.Add(Line("event",name,type,fields)); Callback?.Invoke(name,type,fields); }
    private static bool BeforeCommand(object __0)
    {
        var observer=active; if(observer==null||!observer.Recording)return true;
        try
        {
            string name=__0.GetType().Name,owner; IReadOnlyDictionary<string,StateValue> fields;
            if(__0 is ClientCommandBase scalar) { owner=scalar.InstanceId;fields=Fields(("value",StateValue.Int32(scalar.Value))); }
            else if(__0 is DamageText damage)
            {
                var data=Decode<DamageText.DamageTextData>(damage.Value);owner=data.to;
                var values=Fields(("hit",StateValue.Int32(data.hit)),("originalVal",StateValue.Int32(data.originalVal)),("to",StateValue.Text(data.to)),("damageType",StateValue.Text(data.damageType)));
                if(data.from==null)values["from/isNull"]=StateValue.Boolean(true);else values["from"]=StateValue.Text(data.from);fields=values;
            }
            else if(__0 is DynamicVariableSync dynamic)
            {
                var data=Decode<DynamicVariableSync.DynamicVariableData>(dynamic.Value);owner=data.InstanceId;
                fields=Fields(("key",StateValue.Text(data.Key)),("value",StateValue.Float32(data.Value)));
            }
            else if(__0 is Fight.ActionCommand.State state)
            {
                var data=Decode<Fight.ActionCommand.State.StateData>(state.Value);owner=data.To;
                fields=Fields(("value",StateValue.Int64((long)Enum.Parse(typeof(IStatusManager.State),data.Value))));
            }
            else if(__0 is EventTriggerSync broadcast)
            {
                var data=Decode<EventTriggerSync.EventTriggerData>(broadcast.Value);var type=data.ParamTypeName?.Split(',')[0]??"";
                fields=Fields();
                if(type=="HurtData"){var p=Decode<HurtData>(data.ParamBytes);fields=Fields(("val",StateValue.Text(p.val)),("damageType",StateValue.Text(p.damageType)),("sourceId",StateValue.Text(p.sourceId)),("fromDataId",StateValue.Text(p.fromDataId)));}
                else if(type=="HealData"){var p=Decode<HealData>(data.ParamBytes);fields=Fields(("val",StateValue.Text(p.val)),("Id",StateValue.Text(p.Id)));}
                else if(type=="OutHealData"){var p=Decode<OutHealData>(data.ParamBytes);fields=Fields(("val",StateValue.Text(p.val)),("Id",StateValue.Text(p.Id)));}
                else if(type!="")throw new NotSupportedException("Unexpected event payload: "+type);
                observer.Trace.Add(Line("broadcast",data.EventName,type,fields));return !observer.Suppress;
            }
            else if(__0 is Effect effect)
            {
                var data=Decode<Effect.EffectData>(effect.Value);
                if(data.effectName!="heal"&&data.effectName!="治疗")throw new NotSupportedException("Unreviewed presentation effect: "+data.effectName);
                observer.HealPresentationCommands++;return !observer.Suppress;
            }
            else throw new NotSupportedException("Unexpected fixture command: "+__0.GetType().FullName);
            observer.Commands.Add((name,owner,fields));observer.Trace.Add(Line("command",name,owner,fields));
        }
        catch(Exception error){observer.Error=error;}
        return !observer.Suppress;
    }
    public void Dispose(){Recording=false;Singleton<EventCenter>.Instance.Clear(listenerOwner);harmony.UnpatchAll(harmony.Id);active=null;}
}
