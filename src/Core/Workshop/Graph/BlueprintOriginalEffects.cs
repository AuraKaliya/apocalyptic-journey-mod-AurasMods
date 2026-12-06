using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Workshop;
using Aura.Core.Companions;
using Aura.Foundation.Storage;
using HarmonyLib;

namespace Aura.Core.Workshop.Graph;

public sealed partial class BlueprintExecution
{
    private int deliverySerial;
    private readonly Dictionary<(StatusManager Body,string Field,string Buff),double> observed = new();
    public bool IsRemote(IStatusManager target) => runtime.Network.CurrentMembership.Connected && target is StatusManager body &&
        runtime.Companions.WorkshopWriter(body) != runtime.Network.CurrentMembership.LocalMember;
    public double ReadRemote(IStatusManager target,string field,string buff)
    {
        if (!Contains(target)||target is not StatusManager body||!observed.TryGetValue((body,field,buff??""),out double actual))
            throw new InvalidOperationException("未取得该原身体、本字段及状态的真实持有者回执。");
        return actual;
    }
    private BlueprintOrder Order(string node,StatusManager target,string method,string field,string buff,int input)
    {
        if (!Contains(target)) throw new InvalidOperationException("蓝图的原目标已更换或退场。");
        var m=runtime.Network.CurrentMembership;
        var o=new BlueprintOrder{Room=m.RoomId,Generation=m.Generation,Battle=runtime.Network.WorkshopBattleToken(scope),Activation=Id,
            Node=node,Serial=++deliverySerial,Trigger=Trigger.ToString(),Play=Play,Step=OriginalStep,Card=Card,
            Phase=PhaseName,Batch=NativeBatch,ActionRole=ActionRole,Source=actor.InstanceId,SourceStamp=runtime.Companions.WorkshopBody(scope,actor),Target=target.InstanceId,
            TargetStamp=runtime.Companions.WorkshopBody(scope,target),Writer=runtime.Companions.WorkshopWriter(target),
            Method=method,Field=field,Buff=buff??"",Input=input,SourceRound=runtime.Careers.ObservedPlayerRound(scope,actor.InstanceId,m.IsHost)};
        o.Id=o.Key();
        if(o.Battle.Length==0||o.SourceStamp.Length==0||o.TargetStamp.Length==0||!m.Members.Contains(o.Writer))
            throw new InvalidOperationException("该节点缺少原房间、身体代次或真实持有者。");
        return o;
    }
    public void Observe(string node,IStatusManager target,string field,string buff,Action ready,Action cancelled)
    {
        if(!Contains(target)||target is not StatusManager body){cancelled();return;}
        var order=Order(node,body,"Read",field,buff,0);
        runtime.Deliver(this,order,body,reply=>
        {
            if(!Active||!Contains(body)||reply.State!="Applied"){cancelled();return;}
            observed[(body,field,buff??"")]=reply.Value;
            ready();
        });
    }
    public void Dispatch(string node,string kind,int amount,string buff,Action original,Action complete,Action cancelled)
    {
        if(!Active||amount<0||amount>1000000||!Enum.TryParse(kind,false,out CardEffectKind effect))
        {cancelled();return;}
        var targets=script.Object.OfType<StatusManager>().ToArray();
        var m=runtime.Network.CurrentMembership;
        var quotes=new List<BlueprintOrder>();
        var stamps=new Dictionary<StatusManager,BlueprintOrder>();
        foreach(var target in targets)
        {
            if(!Contains(target))throw new InvalidOperationException("原目标已失效。");
            if(!IsRemote(target))
            {
                if(!NativeCompanions.IsRoleWriter(target)||!string.IsNullOrEmpty(buff)&&!SameStatus(target,buff))
                    throw new InvalidOperationException("本机未持有该目标的原生状态，或其原状态已换版。");
            }
            else stamps[target]=Order(node,target,BlueprintOrder.MethodName(effect),"",buff,amount);
        }
        runtime.Quote(this,script,targets,stamps,quotes,BlueprintOrder.MethodName(effect),original);
        int index=0;
        void Next()
        {
            if(!Active){cancelled();return;}
            if(index==quotes.Count){complete();return;}
            var next=quotes[index++];
            var physical=targets.First(t=>t.InstanceId==next.Target);
            runtime.Deliver(this,next,physical,reply=>{if(reply.State=="Applied")Next();else cancelled();});
        }
        Next();
    }
}

internal sealed partial class BlueprintRuntime
{
    private sealed class NativeQuote
    {
        internal BlueprintExecution Execution=null!;
        internal ScriptExecutor Script=null!;
        internal StatusManager[] Targets=Array.Empty<StatusManager>();
        internal Dictionary<StatusManager,BlueprintOrder> Remote=null!;
        internal List<BlueprintOrder> Orders=null!;
        internal int Next;
        internal string Method="";
        internal int Depth;
    }
    [ThreadStatic] private static NativeQuote? quoting;
    internal void Quote(BlueprintExecution execution,ScriptExecutor script,StatusManager[] targets,
        Dictionary<StatusManager,BlueprintOrder> remote,List<BlueprintOrder> orders,string method,Action native)
    {
        var previous=quoting;
        var quote=new NativeQuote{Execution=execution,Script=script,Targets=targets,Remote=remote,Orders=orders,Method=method};
        quoting=quote;
        try
        {
            native();
            if(quote.Next!=targets.Length||orders.Count!=remote.Count)
                throw new InvalidOperationException("原生分派未完成到每个原受益者，已发生的步骤保留。");
        }
        finally{quoting=previous;}
    }
    private static bool CaptureQuote(ScriptExecutor __instance,string __0,string[] __1,ref bool __result)
    {
        var q=quoting;
        if(q==null||q.Depth!=1||q.Method!=__0||!ReferenceEquals(__instance,q.Script)||__instance.status is not StatusManager target||
            q.Next>=q.Targets.Length||!ReferenceEquals(q.Targets[q.Next],target))return true;
        if(!q.Execution.Active||!q.Execution.Contains(target))throw new InvalidOperationException("原生写入前原卡、原阶段或身体已经离开。");
        q.Next++;
        if(!q.Remote.TryGetValue(target,out var op))
        {
            if(!NativeCompanions.IsRoleWriter(target))throw new InvalidOperationException("原生目标的写入席已变化。");
            __result=false;return false;
        }
        if(op.Method!=__0)throw new InvalidOperationException("原生效果与已批准的节点不同。");
        op.Args=__1?.ToArray()??Array.Empty<string>();
        if(!op.Parameters())throw new InvalidOperationException("原卡在发送前产生了不相符的金额、来源或状态。");
        q.Orders.Add(op);__result=true;return false;
    }
    private static void OriginalEnter(ScriptExecutor __instance,out bool __state)
    { __state=quoting!=null&&ReferenceEquals(quoting.Script,__instance);if(__state)quoting!.Depth++; }
    private static Exception? OriginalLeave(Exception? __exception,bool __state)
    {if(__state&&quoting!=null)quoting.Depth--;return __exception;}
}

internal sealed class BlueprintOrder
{
    public string Id="",Activation="",Card="",Node="",Source="",Target="",Room="",Battle="",Trigger="",Play="",Step="";
    public string SourceStamp="",TargetStamp="",Writer="",Method="",Field="",Buff="";
    public string Phase="",ActionRole="";
    public int Batch;
    public string[] Args=Array.Empty<string>(); public long Generation,SourceRound; public int Serial,Input;
    internal string Key()=>AtomicFileStore.Key(new Newtonsoft.Json.Linq.JArray(Room,Generation,Battle,Activation,Serial,Node,Source,Target).ToString(Newtonsoft.Json.Formatting.None));
    internal static string MethodName(CardEffectKind kind)=>kind switch
    {
        CardEffectKind.Damage or CardEffectKind.TrueDamage=>"OnlineDamage",CardEffectKind.Heal=>"ChangeHp",CardEffectKind.Shield=>"ChangeDefence",
        CardEffectKind.MaxHealth=>"ChangeMaxHp",CardEffectKind.AddBuff=>"AddBuff",CardEffectKind.RemoveBuff=>"RemoveBuff",
        _=>throw new InvalidOperationException("不支持跨端写入的节点。")
    };
    internal bool Parameters()
    {
        if(Args==null||Args.Length>4||Args.Any(a=>a==null||a.Length>256)||Input<0||Input>1000000)return false;
        if(Method=="Read")return Args.Length==0&&Input==0;
        if(Method=="RemoveBuff")return Args.Length==1&&Args[0]==Buff;
        if(Method=="OnlineDamage")return Args.Length==4&&Args[1]==Card&&Args[2]==Source&&Args[3] is "Normal" or "True"&&
            int.TryParse(Args[0],NumberStyles.None,CultureInfo.InvariantCulture,out int hit)&&hit>=0;
        int index=Method=="AddBuff"?1:0;
        return Args.Length==index+1&&(index==0||Args[0]==Buff)&&int.TryParse(Args[index],NumberStyles.None,CultureInfo.InvariantCulture,out int value)&&value==Input;
    }
}

internal sealed class BlueprintReport
{
    public string State="NeedsReconciliation",Reason="";
    public double Value;
    public int HpBefore,HpAfter,MaxBefore,MaxAfter,ShieldBefore,ShieldAfter,BuffBefore,BuffAfter;
}
