using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Fight.ActionCommand;
using Witch.Core;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers;

/// <summary>Use these entry points in the native ApplyScript and ClearScript of the required status.</summary>
public static class HolderRoundStatusBridge
{
    public static void Apply(object executor)=>CareerScriptBridge.Current?.BindHolderListener(executor as ScriptExecutor);
    public static void Clear(object executor)=>CareerScriptBridge.Current?.UnbindHolderListener(executor as ScriptExecutor);
}

internal sealed partial class CareerRuleService
{
    private sealed class HolderListener
    {
        internal ScriptExecutor Script=null!;
        internal StatusManager Body=null!;
        internal IBuffItem Original=null!;
    }
    private sealed class HolderPulse
    {
        internal FightManager Fight=null!;
        internal object Epoch=null!;
        internal StatusManager Actor=null!;
        internal int Birth;
        internal readonly Dictionary<string,OriginalOpponent> Targets=new(StringComparer.Ordinal);
    }
    private sealed class HolderDispatch
    {
        internal HolderFrame? Current,Previous;
    }
    private readonly Dictionary<ScriptExecutor,HolderListener> holderListeners=new();
    private readonly Dictionary<(ScopeRef Scope,string Frame,string Rule,string Id),HolderPulse> holderPulses=new();
    private readonly HashSet<(ScopeRef Scope,string Owner,string Id)> holderPeerSignals=new();
    [ThreadStatic] private static HolderFrame? holderDispatch;
    [ThreadStatic] private static EventTriggerSync? holderPacket;
    private const string HolderPulseName="Aura.HolderRound/1/";

    internal void BindHolderListener(ScriptExecutor? script)
    {
        if(script?.Self is not StatusManager body||body.GetBuff(script.Id) is not IBuffItem original||
            !ReferenceEquals(original.scriptExecutor,script)||holderListeners.ContainsKey(script))return;
        var listener=new HolderListener{Body=body,Original=original,Script=script};
        holderListeners.Add(script,listener);
        // ScriptExecutor supplies this object's original position in EventCenter and removes its handlers on Clear.
        script.AddEvent("StartRound",(Action)(()=>ObservePhysicalHolder(listener)));
    }
    internal void UnbindHolderListener(ScriptExecutor? script){if(script!=null)holderListeners.Remove(script);}

    private static void EnterHolderSignal(string __0,bool __1,out HolderDispatch __state)
    {
        var service=CareerScriptBridge.Current;
        __state=new HolderDispatch{Previous=holderDispatch};holderDispatch=null;
        if(service==null||!__0.StartsWith("StartRound",StringComparison.Ordinal)||__0.StartsWith("StartRoundEnd",StringComparison.Ordinal))return;
        var w=runningHolder;bool fromOwner=false,scheduled=true;
        if(__1)
        {
            var fight=FightManager.Instance;var packet=holderPacket;var member=service.network.CurrentMembership;
            string actor=__0.Substring("StartRound".Length);
            if(packet==null||!member.Connected||fight?.statuses==null||!fight.statuses.TryGetValue(actor,out var body)||
                !OriginalPacketName(packet,__0)||NativeTurn.GetValue(fight) is not FightUnit turn)return;
            bool player=body.fatherObject is OtherPlayer or FightPlayer;
            if(player?packet.From!=actor:packet.From!=member.HostMember)return;
            w=service.OpenHolderWindow(fight,turn,body,player,true);
            scheduled=player||w!=null&&service.holderFrames.Values.Any(x=>x.Scheduled&&!x.Retired&&x.Window.Scope.Equals(w.Scope)&&
                x.Window.Batch==w.Batch&&ReferenceEquals(x.Window.Actor,body));
        }
        else
        {
            if(w==null||__0!="StartRound"+w.Actor.InstanceId||w.Player&&(!ReferenceEquals(FightPlayer.Instance?.Status,w.Actor)||
                w.Actor.state!=IStatusManager.State.Default))return;
            fromOwner=service.IsFieldAuthority;
        }
        if(w==null||!service.HolderWindowLive(w))return;
        var frame=service.CaptureHolderRound(w,fromOwner,scheduled);
        if(frame==null||frame.Retired||frame.Started)return;
        frame.Started=true;__state.Current=holderDispatch=frame;
    }
    private static void LeaveHolderSignal(HolderDispatch? __state)
    {
        if(__state==null)return;
        if(__state.Current is HolderFrame frame)frame.Finished=true;
        holderDispatch=__state.Previous;
    }
    private static bool OriginalPacketName(EventTriggerSync pc,string name)
    {
        if(pc.Value==null||pc.Value.Length>4096)return false;
        var evt=MemoryPack.MemoryPackSerializer.Deserialize<EventTriggerSync.EventTriggerData>(pc.Value);
        return evt.EventName==name&&(evt.ParamBytes==null||evt.ParamBytes.Length==0);
    }
    private static void EnterHolderPacket(EventTriggerSync __instance,out EventTriggerSync? __state)
    {
        __state=holderPacket;holderPacket=__instance;
        var svc=CareerScriptBridge.Current;if(svc==null||__instance.Value==null||__instance.Value.Length>4096)return;
        try
        {
            var evt=MemoryPack.MemoryPackSerializer.Deserialize<EventTriggerSync.EventTriggerData>(__instance.Value);
            if(evt.EventName?.StartsWith(HolderPulseName,StringComparison.Ordinal)==true&&(evt.ParamBytes==null||evt.ParamBytes.Length==0))
                svc.ReceiveHolderPulse(__instance.From,evt.EventName);
        }
        catch(Exception e){Diag.For(svc.log, "holder.pulse-invalid")?.Write(("reason", e.GetType().Name));}
    }
    private static void LeaveHolderPacket(EventTriggerSync? __state)=>holderPacket=__state;
    internal void WitnessHolderPacket(string owner,EventTriggerSync packet)
    {
        var m=network.CurrentMembership;
        if(!m.Connected||!m.IsHost||owner==m.HostMember||!m.Members.Contains(owner)||packet.From!=owner||packet.Value==null||
            packet.Value.Length>4096||cards.Current is not ScopeRef scope||!scopes.IsLive(scope))return;
        try
        {
            var evt=MemoryPack.MemoryPackSerializer.Deserialize<EventTriggerSync.EventTriggerData>(packet.Value);
            if(evt.EventName?.StartsWith(HolderPulseName,StringComparison.Ordinal)==true&&(evt.ParamBytes==null||evt.ParamBytes.Length==0))
                holderPeerSignals.Add((scope,owner,evt.EventName));
        }
        catch(Exception e){RankWarn(scope,"holder peer marker "+e.GetType().Name);}
    }
    private void ObservePhysicalHolder(HolderListener item)
    {
        var f=holderDispatch;
        if(f==null||f.Retired||!holderListeners.TryGetValue(item.Script,out var active)||!ReferenceEquals(active,item)||
            !ReferenceEquals(item.Script.Self,item.Body)||!ReferenceEquals(item.Body,f.Window.Actor)||!IsLocalBuffOwner(item.Body)||
            !ReferenceEquals(item.Body.GetBuff(item.Script.Id),item.Original)||item.Original.buffConfig.Level<=0||!HolderWindowLive(f.Window))return;
        foreach(var decl in f.Rules.Where(p=>p.Value.Spec.RequiredStatus==item.Script.Id))
        {
            if(f.Source.ContainsKey(decl.Key)||!f.Terms.TryGetValue(decl.Key,out var terms))continue;
            string source=HolderBuffSource(item.Script.Id,item.Body);
            if(source!=terms.Required)continue;
            string nonce=Guid.NewGuid().ToString("N");
            f.Source[decl.Key]=(source,nonce);
            CaptureHolderPulse(f.Window.Scope,f.Id,decl.Key,nonce,item.Body,f.Birth,decl.Value);
            var m=network.CurrentMembership;
            if(m.Connected)
            {
                var seat=FieldSlot(f.Window.Scope);
                if(RankSeat(f.Window.Scope,seat.Nonce,m.RoomId,m.Generation))
                {
                    string message=HolderPulseName+string.Join("/",f.Id,decl.Key,nonce,RankHash(m.RoomId,m.Generation,seat.Nonce),
                        f.Window.Batch.ToString(System.Globalization.CultureInfo.InvariantCulture),f.Birth.ToString(System.Globalization.CultureInfo.InvariantCulture),item.Body.InstanceId);
                    f.Window.Fight.EnqueueEvent(new EventTriggerSync().Create(message));
                }
            }
            // Local observers after this physical event see any locally authorized native writes in their native order.
            TickHolderOrders();TickHolderOrders();
        }
    }
    private void ReceiveHolderPulse(string owner,string message)
    {
        var m=network.CurrentMembership;var fight=FightManager.Instance;
        if(!m.Connected||fight==null||fight.IsFake||FightUI.IsReset||fight.statuses==null||cards.Current is not ScopeRef scope||
            !scopes.IsLive(scope)||owner==scopes.LocalPlayer.Id||!m.Members.Contains(owner))return;
        string[] fields=message.Substring(HolderPulseName.Length).Split(new[]{'/'},7);
        if(fields.Length!=7||fields[0].Length!=64||fields[1].Length!=64||!Guid.TryParseExact(fields[2],"N",out _)||
            fields[3]!=RankHash(m.RoomId,m.Generation,FieldSlot(scope).Nonce)||!int.TryParse(fields[4],out int batch)||
            (int)ConsumedBatch.GetValue(fight)!=batch||!int.TryParse(fields[5],out int birth)||!fight.statuses.TryGetValue(fields[6],out var body)||
            FieldOwner(body)!=owner||!Living(fight,body)||OriginalBodyBirth(scope,body)!=birth||
            IsFieldAuthority&&!holderPeerSignals.Remove((scope,owner,message)))return;
        var rule=holderFrames.TryGetValue((scope,fields[0]),out var f)&&f.Rules.TryGetValue(fields[1],out var original)?original:
            holderRules.Values.FirstOrDefault(x=>x.Signature==fields[1]);
        if(rule!=null)CaptureHolderPulse(scope,fields[0],fields[1],fields[2],body,birth,rule);
    }
    private void CaptureHolderPulse(ScopeRef scope,string frame,string sig,string nonce,StatusManager actor,int birth,RoundConversion rule)
    {
        var k=(scope,frame,sig,nonce);var fight=FightManager.Instance;
        if(holderPulses.ContainsKey(k)||fight==null)return;
        var pulse=new HolderPulse{Fight=fight,Epoch=fight.TempVarsMap,Actor=actor,Birth=birth};
        foreach(var body in OriginalOpponents(actor))
        {
            if(!Living(fight,body)||FieldOwner(body) is not string owner)continue;
            int targetBirth=OriginalBodyBirth(scope,body);if(targetBirth<1)continue;
            var target=new OriginalOpponent{Body=body,Owner=owner,Birth=targetBirth};
            pulse.Targets[body.InstanceId]=target;
            if(!IsLocalBuffOwner(body))continue;
            var s=rule.Spec;string input=HolderBuffSource(s.ReadStatus,body),output=HolderBuffSource(s.GrantedStatus,body);
            if(input.Length>0&&output.Length>0)target.Stacks[sig]=(Math.Max(0,body.GetBuff(s.ReadStatus)?.buffConfig.Level??0),input,output);
        }
        holderPulses.Add(k,pulse);
    }
}
