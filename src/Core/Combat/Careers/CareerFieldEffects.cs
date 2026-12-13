using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private static readonly FieldInfo NativeTurn=typeof(FightManager).GetField("fightUnit",BindingFlags.Instance|BindingFlags.NonPublic)!;
        private static readonly FieldInfo NativeBuffBar=typeof(StatusManager).GetField("buffBarUI",BindingFlags.Instance|BindingFlags.NonPublic)!;
        private sealed class FieldTurn
        {
            internal FightManager Fight=null!;
            internal ScopeRef Scope;
            internal bool Settled;
            internal readonly HashSet<string> OpenedMembers=new HashSet<string>(StringComparer.Ordinal);
            internal readonly HashSet<string> RemoteStarts=new HashSet<string>(StringComparer.Ordinal);
        }
        private sealed class FieldBody
        {
            internal StatusManager Status=null!;
            internal int Birth;
        }
        private readonly ConditionalWeakTable<Fight_PlayerTurn,FieldTurn> nativeFieldTurns=new ConditionalWeakTable<Fight_PlayerTurn,FieldTurn>();
        private readonly Dictionary<(ScopeRef Scope,string Id),FieldBody> fieldBodies=new Dictionary<(ScopeRef,string),FieldBody>();
        private readonly ConditionalWeakTable<IBuffItem,object> knownRoundBuffs=new ConditionalWeakTable<IBuffItem,object>();
        private bool fieldBodiesDirty,adoptRoundBuffs=true;
        private FieldPermit? executingFieldPermit;

        private static bool ValidFieldEffects(CareerFieldEffects? rule)
        {
            if(rule==null)return true;
            if(rule.HealPercentPerStack!=0||rule.AtMaximumBuff!=null||rule.AtMaximumAmount!=0)
                return rule.HealPercentPerStack>0&&rule.HealPercentPerStack<=100&&rule.RoundBuff==null&&rule.OverflowFrom==null&&
                    rule.OverflowTo==null&&rule.ProtectedBy==null&&
                    (rule.AtMaximumBuff==null?rule.AtMaximumAmount==0:ValidId(rule.AtMaximumBuff)&&rule.AtMaximumAmount>0&&rule.AtMaximumAmount<=100000);
            return (rule.RoundBuff!=null||rule.OverflowFrom!=null)&&
                (rule.RoundBuff==null||ValidId(rule.RoundBuff))&&
                (rule.ProtectedBy==null||ValidId(rule.ProtectedBy))&&
                (rule.OverflowFrom==null?rule.OverflowTo==null:ValidId(rule.OverflowFrom)&&ValidId(rule.OverflowTo)&&rule.OverflowTo!=rule.OverflowFrom);
        }
        private static string FieldSignature(string original,CareerFieldDefinition field)=>field.Effects==null?original:
            AtomicFileStore.Key(JsonConvert.SerializeObject(new object[]{original,field.Effects}));

        internal void ObserveFieldBody(StatusManager target)
        {
            if(target==null||target.fatherObject==null||FightManager.Instance==null||FightManager.Instance.IsFake||
                cards.Current is not ScopeRef scope||!scopes.IsLive(scope)||string.IsNullOrEmpty(target.InstanceId))return;
            var key=(scope,target.InstanceId);
            if(fieldBodies.TryGetValue(key,out var old)&&ReferenceEquals(old.Status,target))return;
            fieldBodies[key]=new FieldBody{Status=target,Birth=checked((old?.Birth??0)+1)};
            fieldBodiesDirty=true;adoptRoundBuffs=true;
        }
        internal int OriginalBodyBirth(ScopeRef scope,StatusManager target)
        {
            if(!cards.Current.Equals(scope)||FightManager.Instance?.statuses.TryGetValue(target.InstanceId,out var live)!=true||
                !ReferenceEquals(live,target))return 0;
            ObserveFieldBody(target);
            return fieldBodies.TryGetValue((scope,target.InstanceId),out var body)&&ReferenceEquals(body.Status,target)?body.Birth:0;
        }
        private string? FieldOwner(StatusManager target)
        {
            var room=network.CurrentMembership;
            if(!room.Connected)
                return IsFieldAuthority&&NativeBuffBar.GetValue(target) is BuffBarUI bar&&!bar.isDisplay?scopes.LocalPlayer.Id:null;
            if(target.fatherObject is Enemy||companionOrigins?.OwnsSeat(target)==true)return room.HostMember;
            var id=target.InstanceId;
            if(target.fatherObject is FightPlayer||target.fatherObject is OtherPlayer)
                return room.Members.Contains(id)?id:null;
            if(target.fatherObject is not Partner)return null;
            var owners=TempDataManager.Instance?.RoleStatusMap?.Where(x=>x.Value!=null&&x.Value.Contains(id)&&room.Members.Contains(x.Key)).Select(x=>x.Key).Distinct().ToArray();
            return owners?.Length==1?owners[0]:null;
        }
        private bool IsLocalBuffOwner(IStatusManager? target)
        {
            return target is StatusManager native&&NativeBuffBar.GetValue(native) is BuffBarUI bar&&!bar.isDisplay&&
                !native.IsApplyingAuthoritativeStatus&&FieldOwner(native)==scopes.LocalPlayer.Id;
        }
        private static bool Living(FightManager fight,StatusManager target)=>target!=null&&target.CurHp>0&&
            target.state!=IStatusManager.State.Dead&&fight.statuses!=null&&fight.statuses.TryGetValue(target.InstanceId,out var actual)&&ReferenceEquals(target,actual);
        private static bool NativeBuffExists(string id)=>GameConfigManager.Instance?.GetOne(DataType.Buff,id)!=null;
        internal void WitnessPeerTurn(string owner,Fight.ActionCommand.EventTriggerSync packet)
        {
            var room=network.CurrentMembership;var fight=FightManager.Instance;
            if(!room.Connected||!room.IsHost||owner==room.HostMember||!room.Members.Contains(owner)||packet.From!=owner||
                packet.Value==null||packet.Value.Length>4096||fight==null||!fight.isServer||fight.IsFake||fight.fightType!=FightType.Player||
                NativeTurn.GetValue(fight) is not Fight_PlayerTurn turn||!nativeFieldTurns.TryGetValue(turn,out var armed)||
                !ReferenceEquals(armed.Fight,fight)||!scopes.IsLive(armed.Scope))return;
            try
            {
                var body=MemoryPack.MemoryPackSerializer.Deserialize<Fight.ActionCommand.EventTriggerSync.EventTriggerData>(packet.Value);
                if(body.EventName=="StartRound"+owner&&(body.ParamBytes==null||body.ParamBytes.Length==0))armed.RemoteStarts.Add(owner);
            }
            catch(Exception error){Diag.For(log, "field.peer-start-unreadable")?.Write(("reason", error.GetType().Name));}
        }
        private void ReadExistingRoundBuffs(FightManager fight)
        {
            if(!adoptRoundBuffs||fight.statuses==null)return;
            adoptRoundBuffs=false;
            foreach(var body in fight.statuses.Values.Where(b=>b!=null&&IsLocalBuffOwner(b)).Distinct().ToArray())
                foreach(string id in roundRules.Keys.ToArray())
                    if(body.GetBuff(id)?.scriptExecutor is ScriptExecutor script&&ReferenceEquals(script.Self,body))
                        ObserveRoundBuff(script,CareerMoment.BuffApplied);
        }
        private static void OnNativeFieldTurn(ModHookContext context)
        {
            var host=CareerScriptBridge.Current;
            if(host==null||context.Target is not Fight_PlayerTurn turn||FightManager.Instance is not FightManager fight||fight.IsFake||
                !ReferenceEquals(NativeTurn.GetValue(fight),turn)||host.cards.Current is not ScopeRef scope||
                !host.scopes.IsLive(scope)||host.nativeFieldTurns.TryGetValue(turn,out _))return;
            // The native reset branch only restores the existing button. It never opens a turn.
            if(FightUI.IsReset&&UIManager.Instance?.GetUI<FightUI>("FightUI")!=null)return;
            if(fight.isServer&&host.IsFieldAuthority)host.nativeFieldTurns.Add(turn,new FieldTurn{Fight=fight,Scope=scope});
            host.ArmOpening(scope,fight,turn);
        }
        internal Action? BeginFieldRoundSignal(string name,bool fromNetwork,bool preparing=false)
        {
            if(string.IsNullOrEmpty(name)||!name.StartsWith("StartRound",StringComparison.Ordinal)||name.StartsWith("StartRoundEnd",StringComparison.Ordinal))return null;
            var fight=FightManager.Instance;
            if(fight!=null&&!fight.IsFake&&fight.statuses!=null)ReadExistingRoundBuffs(fight);
            if(fight==null||fight.IsFake||!fight.isServer||!IsFieldAuthority||fight.fightType!=FightType.Player||
                NativeTurn.GetValue(fight) is not Fight_PlayerTurn turn||!nativeFieldTurns.TryGetValue(turn,out var armed)||
                !ReferenceEquals(armed.Fight,fight)||!scopes.IsLive(armed.Scope)||!cards.Current.Equals(armed.Scope)||fight.statuses==null)return null;
            string actor=name.Substring("StartRound".Length);
            if(!preparing)
            {
                if(!fight.statuses.TryGetValue(actor,out var player)||player==null||!Living(fight,player)||
                    (fromNetwork?player.fatherObject is not OtherPlayer:!ReferenceEquals(player,FightPlayer.Instance?.Status)))return null;
                if(!fromNetwork&&player.state!=IStatusManager.State.Default)return null;
                if(fromNetwork&&!armed.RemoteStarts.Contains(actor)||FieldOwner(player)==null)return null;
                if(armed.OpenedMembers.Add(actor))RecordMarkTurn(armed.Scope,actor);
            }
            if(armed.Settled)return null;
            // A skipped player never emits StartRound. The first actual player signal represents this team turn.
            armed.Settled=true;
            try
            {
                var slot=FieldSlot(armed.Scope);
                if(slot.State.Stacks<1||!fieldRules.TryGetValue(slot.State.Field,out var rule)||rule.Spec.Effects is not CareerFieldEffects effects||
                    effects.RoundBuff==null&&effects.HealPercentPerStack==0)return null;
                if(effects.RoundBuff is string buff&&!NativeBuffExists(buff)){Diag.For(log, "field.round-unavailable")?.Write(("field", slot.State.Field), ("reason", "missing-native-buff"));return null;}
                var originals=fight.statuses.Values.Where(u=>u!=null&&Living(fight,u)).Distinct().ToArray();
                var admitted=new List<FieldPermit>();
                foreach(var target in originals)
                {
                    if(!ReferenceEquals(fight,FightManager.Instance)||!scopes.IsLive(armed.Scope)||!Living(fight,target))continue;
                    var permit=HostPermit(armed.Scope,slot,target,rule);
                    if(permit==null){Diag.For(log, "field.round-unavailable")?.Write(("unit", target.InstanceId), ("reason", "unresolved-native-owner"));continue;}
                    admitted.Add(permit);
                }
                // Host listeners receive this opening before a new overflow can register for the same opening.
                return ()=>{
                    foreach(var permit in admitted)
                        if(ReferenceEquals(fight,FightManager.Instance)&&CurrentSeat(armed.Scope,permit))IssueFieldRound(armed.Scope,permit);
                    network.ProjectionsChanged();
                };
            }
            catch(Exception error){Diag.For(log, "field.round-incomplete")?.Write(("reason", error.GetBaseException()));return null;}
        }

        internal sealed class FieldOverflow
        {
            private readonly Action<StatusManager,int,int,int> finish;
            private readonly StatusManager target;
            private readonly string source;
            private readonly int before,amount,cap;
            private bool witnessed,completed;
            internal FieldOverflow(StatusManager target,string source,int before,int amount,int cap,Action<StatusManager,int,int,int> finish)
            {this.target=target;this.source=source;this.before=before;this.amount=amount;this.cap=cap;this.finish=finish;witnessed=before==cap;}
            // CreateNewBuff clamps the new config before it calls Init. Existing buffs publish their changed level before listeners run.
            internal void Witness(BuffItemConfig config,StatusManager owner)
            {if(ReferenceEquals(target,owner)&&config.BuffId==source&&config.Level==cap)witnessed=true;}
            internal void Witness(string signal)
            {if(signal==source+"OnLevelChange"+target.InstanceId&&target.GetBuff(source)?.buffConfig?.Level==cap)witnessed=true;}
            internal void Complete()
            {
                if(completed)return;completed=true;
                if(witnessed||target.GetBuff(source)?.buffConfig?.Level==cap)finish(target,before,amount,cap);
            }
        }
        internal FieldOverflow? CaptureFieldOverflow(StatusManager? target,string type,int amount,string? originalRound=null)
        {
            if(target==null||amount<1||!IsLocalBuffOwner(target)||FightManager.Instance is not FightManager fight||fight.IsFake||
                !Living(fight,target)||cards.Current is not ScopeRef scope||!scopes.IsLive(scope))return null;
            var permit=OriginalFieldPermit(scope,target);
            if(permit==null||permit.From!=type||permit.To.Length==0||Protected(target,permit))return null;
            var native=target.GetBuff(type)?.buffConfig;
            int before=Math.Max(0,native?.Level??0),cap=native?.UpperBound??0;
            if(cap<=0)
            {
                var row=GameConfigManager.Instance?.GetTable(DataType.Buff)?.GetOneById(type);
                if(row==null||!row.TryGetValue("UpperBound",out var declared)||!int.TryParse(declared,out cap)||cap<1)return null;
            }
            if((long)before+amount<=cap||before>cap)return null;
            return new FieldOverflow(target,type,before,amount,cap,(body,prior,input,limit)=>{
                if(!ReferenceEquals(fight,FightManager.Instance)||!Living(fight,body)||!MatchesFieldBody(scope,permit,body)||!IsLocalBuffOwner(body)||
                    !CurrentSeat(scope,permit))return;
                var receipt=NewFieldReceipt(permit,Guid.NewGuid().ToString("N"),false);
                receipt.Before=prior;receipt.Input=input;receipt.Cap=limit;
                receipt.Requested=(int)Math.Min(int.MaxValue,(long)prior+input-limit);
                var parent=executingRoundReceipt;
                if(parent!=null&&parent.Id==originalRound&&parent.Permit==permit.Id&&parent.ChildOverflow.Length==0&&permit.Buff==type&&input==parent.Requested)
                {parent.ChildOverflow=receipt.Id;receipt.ParentOrder=parent.Id;}
                RequestOverflow(scope,permit,body,receipt);
            });
        }
        private static bool Protected(StatusManager body,FieldPermit permit)=>permit.Ward.Length>0&&body.GetBuff(permit.Ward)?.buffConfig?.Level>0;
    }
}
