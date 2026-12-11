using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Newtonsoft.Json;
using Witch.Core;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class EquipmentFrame
    {
        public string Player="",Room="",Seat="";public long Epoch,Number;public int Birth;
        public Dictionary<string,int> Levels=new(StringComparer.Ordinal);
    }
    private sealed class EquipmentOpening
    {
        internal bool NativeReturned;internal int Birth;internal Action? Run;
        internal readonly Dictionary<string,int> Levels=new(StringComparer.Ordinal);
    }
    private readonly Dictionary<(ScopeRef Scope,string Player,bool Host),long> gearRoundNumber=new();
    private readonly Dictionary<(ScopeRef Scope,string Seat,string Player,long Number),EquipmentFrame> gearFrames=new();
    private readonly Dictionary<(ScopeRef Scope,string Seat,string Player,long Number),EquipmentOpening> gearOpenings=new();
    private readonly ConditionalWeakTable<Fight_PlayerTurn,HashSet<string>> seenGearOwnerTurns=new();
    private long NextGearRound(ScopeRef scope,string actor,bool host)
    {
        var key=(scope,actor,host);gearRoundNumber.TryGetValue(key,out long n);return gearRoundNumber[key]=checked(n+1);
    }
    internal long ObservedPlayerRound(ScopeRef scope,string actor,bool hostObservation=true)
        =>gearRoundNumber.TryGetValue((scope,actor,hostObservation),out long number)?number:0;
    internal event Action<ScopeRef,StatusManager,long,string>? OriginalPlayerRoundStarted;
    private void ConfigureGearFrames()
    {
        Result<Unit> Valid(NetworkActionContext<EquipmentFrame> c)
        {
            var p=c.Payload;var room=network.CurrentMembership;
            if(p==null||p.Player!=c.Player.Id||p.Room!=room.RoomId||p.Epoch!=room.Generation||p.Birth<1||p.Number<1||p.Levels==null||p.Levels.Count>128||
                !RankSeat(c.Scope,p.Seat,p.Room,p.Epoch)||p.Levels.Any(s=>!ValidId(s.Key)||s.Value<0)||c.IntentId!="gear-round/"+p.Seat+"/"+p.Number)
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Invalid original owner equipment observation.");
            var key=(c.Scope,p.Seat,p.Player,p.Number);
            if(gearFrames.TryGetValue(key,out var prior)&&JsonConvert.SerializeObject(prior)!=JsonConvert.SerializeObject(p))
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"The original owner's round observation changed.");
            return Result<Unit>.Success(Unit.Value);
        }
        var add=commands.RegisterNetworkAction<EquipmentFrame>(new NetworkActionSpec("ObserveEquipmentOwnerTurn",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
            "Gear.OriginalPlayer.v1","Gear.FreezeOwner.v1","Gear.Frozen.v1"),Valid,(stage,c)=>{
                var p=c.Payload;var k=(c.Scope,p.Seat,p.Player,p.Number);
                var stored=transactions.StageMemory(system,stage,"gear/frame/"+p.Seat+"/"+p.Player+"/"+p.Number,()=>Valid(c),()=>gearFrames.TryAdd(k,p),()=>PumpGearOpening(k));
                return stored.IsSuccess?NetworkCommandWire.TextReceipt(p.Seat+"/"+p.Number):Result<string>.Failure(stored.Error);
            });
        if(!add.IsSuccess)throw new InvalidOperationException(add.Error.Message);
    }
    private void ObserveGearOwnerRound(string name,bool remote)
    {
        if(remote||cards.Current is not ScopeRef scope||!scopes.IsLive(scope)||FightManager.Instance is not FightManager f||f.IsFake||
            f.fightType!=FightType.Player||NativeTurn.GetValue(f) is not Fight_PlayerTurn turn||FightPlayer.Instance?.Status is not StatusManager b||
            b.state!=IStatusManager.State.Default||!Living(f,b)||!IsLocalBuffOwner(b)||name!="StartRound"+b.InstanceId)return;
        if(!seenGearOwnerTurns.GetValue(turn,_=>new HashSet<string>()).Add(b.InstanceId))return;
        long ordinal=NextGearRound(scope,b.InstanceId,false);
        if(equipmentRules.Count==0)return;
        var room=network.CurrentMembership;
        Slot? slot=IsFieldAuthority?FieldSlot(scope):fieldSlots.TryGetValue(scope,out var known)?known:null;
        if(slot==null||!RankSeat(scope,slot.Nonce,room.RoomId,room.Generation)){RankWarn(scope,"equipment original turn "+ordinal+" owner seat unavailable");return;}
        ObserveFieldBody(b);if(!fieldBodies.TryGetValue((scope,b.InstanceId),out var identity)||!ReferenceEquals(b,identity.Status))return;
        var frame=new EquipmentFrame{Player=b.InstanceId,Room=room.RoomId,Epoch=room.Generation,Seat=slot.Nonce,Birth=identity.Birth,Number=ordinal};
        foreach(var id in equipmentRules.Values.SelectMany(r=>r.Statuses).Distinct().OrderBy(x=>x,StringComparer.Ordinal))frame.Levels[id]=b.GetBuff(id)?.buffConfig?.Level??0;
        var k=(scope,frame.Seat,frame.Player,frame.Number);
        if(IsFieldAuthority){gearFrames[k]=frame;return;}
        var sent=commands.SubmitNetworkAction(new NetworkActionRequest<EquipmentFrame>(system.Provider.Value+"/ObserveEquipmentOwnerTurn",1,scope,"gear-round/"+frame.Seat+"/"+frame.Number,frame));
        if(!sent.IsSuccess)RankWarn(scope,"equipment owner evidence "+sent.Error.Message);
    }
    private Action? AdmitGearOwnerRound(ScopeRef scope,string player,string id,StatusManager unit)
    {
        long ordinal=NextGearRound(scope,player,true);
        try{OriginalPlayerRoundStarted?.Invoke(scope,unit,ordinal,id);}catch(Exception e){RankWarn(scope,"original player round observer "+e.GetBaseException().Message);}
        foreach(var old in gearOpenings.Keys.Where(k=>k.Scope.Equals(scope)&&k.Player==player&&k.Number<ordinal).ToArray())
        {RankWarn(scope,"equipment original turn "+old.Number+" for "+player+" expired before its owner evidence");gearOpenings.Remove(old);}
        if(equipmentRules.Count==0)return null;
        var slot=FieldSlot(scope);var k=(scope,slot.Nonce,player,ordinal);
        ObserveFieldBody(unit);if(!fieldBodies.TryGetValue((scope,player),out var born)||!ReferenceEquals(born.Status,unit))return null;
        var entry=new EquipmentOpening{Birth=born.Birth};
        entry.Run=FreezeGear(scope,player,id,EquipmentMoment.OwnerTurn,null,entry.Levels);if(entry.Run==null)return null;
        gearOpenings[k]=entry;
        return ()=>{entry.NativeReturned=true;PumpGearOpening(k);};
    }
    private void PumpGearOpening((ScopeRef Scope,string Seat,string Player,long Number) k)
    {
        if(!gearOpenings.TryGetValue(k,out var entry)||!entry.NativeReturned||!gearFrames.TryGetValue(k,out var f)||f.Birth!=entry.Birth)return;
        if(gearOpenings.Keys.Any(x=>x.Scope.Equals(k.Scope)&&x.Seat==k.Seat&&x.Player==k.Player&&x.Number<k.Number))return;
        foreach(var value in f.Levels)entry.Levels[value.Key]=value.Value;
        gearOpenings.Remove(k);entry.Run?.Invoke();
        var next=gearOpenings.Keys.Where(x=>x.Scope.Equals(k.Scope)&&x.Seat==k.Seat&&x.Player==k.Player).OrderBy(x=>x.Number).ToArray();
        if(next.Length>0)PumpGearOpening(next[0]);
    }
    private void ClearGearRound(ScopeRef scope)
    {
        foreach(var k in gearRoundNumber.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())gearRoundNumber.Remove(k);
        foreach(var k in gearFrames.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())gearFrames.Remove(k);
        foreach(var k in gearOpenings.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())
        {Diag.For(log, "equipment.owner-turn-closed")?.Write(("player", k.Player), ("original", k.Number));gearOpenings.Remove(k);}
    }
    private void SendGearTrigger(RankMember source,string original,CombatUnitRef target,StatusManager body,string buff,string ev,string offset)
    {
        var owner=FieldOwner(body);if(owner==null){RankWarn(source.Scope,"equipment target owner unavailable "+target.InstanceId);return;}
        ObserveFieldBody(body);if(!fieldBodies.TryGetValue((source.Scope,body.InstanceId),out var birth)||!ReferenceEquals(birth.Status,body))return;
        var recipient=new RankMember{Player=owner,Birth=birth.Birth,Scope=source.Scope,Seat=source.Seat,Room=source.Room,Members=source.Members,Track=source.Track};
        string step=RankHash(original,buff,ev,offset,target.InstanceId,target.Generation);
        var order=new RankOrder{Id=step,Action=original,Target=target.InstanceId,OriginalHolder=source.Player,HeldCareer=source.Track.Substring("equipment/".Length),
            Buff=buff,Event=ev,Offset=offset};
        PlaceRank(recipient,order);
    }
    private void ApplyGearTrigger(ScopeRef scope,RankOrder o,RankOrderResult result)
    {
        if(FightManager.Instance is not FightManager fight||!fight.statuses.TryGetValue(o.Target,out var body)||!Living(fight,body)||
            FieldOwner(body)!=o.Player||!IsLocalBuffOwner(body))return;
        ObserveFieldBody(body);if(!fieldBodies.TryGetValue((scope,o.Target),out var identity)||identity.Birth!=o.Birth||!ReferenceEquals(identity.Status,body))return;
        int Count(string id)=>Math.Max(0,body.GetBuff(id)?.buffConfig.Level??0);
        result.Before=Count(o.Buff);
        int offset=o.Offset.Length==0?0:Math.Min(result.Before,Count(o.Offset));
        if(offset>0)
        {
            var original=body.GetBuff(o.Buff)?.buffConfig;
            if(original!=null)original.Level=Math.Max(0,original.Level-offset);
            int removed=Math.Min(offset,Math.Max(0,result.Before-Count(o.Buff)));
            var counter=body.GetBuff(o.Offset)?.buffConfig;
            if(counter!=null&&removed>0)
            {
                int prior=counter.Level;counter.Level=Math.Max(0,prior-removed);
                int consumed=Math.Min(removed,Math.Max(0,prior-Count(o.Offset)));
                if(consumed!=removed){result.Outcome="NeedsReconciliation";return;}
                if(o.OriginalHolder==o.Player&&o.Target==o.Player&&active.TryGetValue(o.HeldCareer,out var rule)&&ReferenceEquals(rule.Unit,body))
                    Send(rule,CareerMoment.EquipmentOffsetConsumed,o.Offset,debit:consumed);
            }
            else if(removed>0){result.Outcome="NeedsReconciliation";return;}
        }
        if(!Living(fight,body)||!fight.statuses.TryGetValue(o.Target,out var current)||!ReferenceEquals(current,body))return;
        var actual=body.GetBuff(o.Buff);if(actual?.scriptExecutor!=null)EventCenter.Instance.EventTrigger(o.Event+body.InstanceId,(object)actual.scriptExecutor);
        result.After=Count(o.Buff);result.Outcome="Applied";
    }
}
