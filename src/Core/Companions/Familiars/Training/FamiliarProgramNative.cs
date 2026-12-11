using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using HarmonyLib;
using Witch.Core;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class ProcEvent
    {
        public string Id="",Member="",Room="",Caster="",Blessing="",Source="",Target="",TargetStamp="",BaseTarget="",BaseStatus="";
        public string Release="",Trait="";
        public int Entry;
        public long Members,Sequence;
    }
    private sealed class LocalProc
    {
        internal ScopeRef Scope;
        internal FightManager Fight=null!;internal object Epoch=null!;
        internal RoleTable Role=null!;internal StatusManager Caster=null!;
        internal object Father=null!;internal ScriptExecutor Executor=null!;internal DataConfig Data=null!;
        internal StatusManager? Target;internal object? TargetFather;
        internal ProgramRule[] Rules=Array.Empty<ProgramRule>();
        internal readonly HashSet<string> Created=new(StringComparer.Ordinal);
        internal (StatusManager Body,object Father)[] OriginalPool=Array.Empty<(StatusManager,object)>();
        internal ProcEvent Event=null!;internal NetworkTicket? Ticket;
        internal DateTime Retry;internal int Attempt;
    }
    private readonly Dictionary<string,LocalProc> localProcs=new(StringComparer.Ordinal);
    private readonly Dictionary<(string Original,string Release),LocalProc> waitingProcGroups=new();
    private readonly Dictionary<(ScopeRef,string),string> acceptedProcs=new();
    private readonly Dictionary<(ScopeRef Scope,string Series,bool Authority),long> procSequence=new();
    private readonly Dictionary<(ScopeRef Scope,string Series,long Sequence),string> usedNativeProc=new();
    private Harmony? programHarmony;
    [ThreadStatic] private static ScriptExecutor? programCaster;
    private const string ProgramPatches="Aura.Core.Companions.FamiliarStatusPrograms";
    private void AttachStatusPrograms()
    {
        scopes.Changed+=FreezePrograms;scopes.Released+=ClearProgramScope;network.Ticked+=PumpPrograms;
        benefits.OriginalPlayerRoundStarted+=CaptureProgramRound;
        programHarmony=new Harmony(ProgramPatches);
        programHarmony.Patch(AccessTools.Method(typeof(ScriptExecutor),"$Rougamo_AddBuff",new[]{typeof(string),typeof(string)}),
            prefix:new HarmonyMethod(typeof(FamiliarSelectionService),nameof(BeginProgramCaster)),
            finalizer:new HarmonyMethod(typeof(FamiliarSelectionService),nameof(EndProgramCaster)),
            transpiler:new HarmonyMethod(typeof(FamiliarSelectionService),nameof(LocateProcEvent)));
        programHarmony.Patch(AccessTools.Method(typeof(EventCenter),nameof(EventCenter.EventTriggerFromNetwork)),
            prefix:new HarmonyMethod(typeof(FamiliarSelectionService),nameof(ReceivedNativeProc)));
    }
    private void DetachStatusPrograms()
    {
        scopes.Changed-=FreezePrograms;scopes.Released-=ClearProgramScope;network.Ticked-=PumpPrograms;
        benefits.OriginalPlayerRoundStarted-=CaptureProgramRound;programHarmony?.UnpatchAll(ProgramPatches);
        frozenPrograms.Clear();localProcs.Clear();waitingProcGroups.Clear();acceptedProcs.Clear();programWork.Clear();programRules.Clear();usedNativeProc.Clear();procSequence.Clear();
    }
    private void ClearProgramScope(ScopeRef scope)
    {
        frozenPrograms.Remove(scope);
        foreach(var entry in waitingProcGroups.Where(pair=>pair.Value.Scope.Equals(scope)).ToArray())
        {Diag.For(log, "familiar.native-proc-expired")?.Write(
            ("original", entry.Key.Original), ("release", entry.Key.Release), ("result", "OriginalDepartureUnavailable"));waitingProcGroups.Remove(entry.Key);}
        foreach(var w in localProcs.Values.Where(v=>v.Scope.Equals(scope)).ToArray())
        {Diag.For(log, "familiar.native-proc-expired")?.Write(("original", w.Event.Id));localProcs.Remove(w.Event.Id);}
        foreach(var k in acceptedProcs.Keys.Where(k=>k.Item1.Equals(scope)).ToArray())acceptedProcs.Remove(k);
        foreach(var k in procSequence.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())procSequence.Remove(k);
        foreach(var k in usedNativeProc.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())usedNativeProc.Remove(k);
        foreach(var w in programWork.Where(w=>w.Fight.Scope.Equals(scope)).ToArray())EndProgram(w,"OriginalBattleEnded");
    }
    private static IEnumerable<CodeInstruction> LocateProcEvent(IEnumerable<CodeInstruction> instructions)
    {
        var target=typeof(EventCenter).GetMethods().Single(m=>m.Name==nameof(EventCenter.EventTrigger)&&m.IsGenericMethodDefinition&&
            m.GetParameters().Length==3&&m.GetParameters()[0].ParameterType==typeof(string)&&m.GetParameters()[2].ParameterType==typeof(bool)).MakeGenericMethod(typeof(AddBuffData));
        var wrapper=AccessTools.Method(typeof(FamiliarSelectionService),nameof(ObserveOriginalAddBuff));int count=0;
        foreach(var i in instructions)
        {
            if(i.Calls(target))
            {
                i.opcode=OpCodes.Call;i.operand=wrapper;count++;
            }
            yield return i;
        }
        if(count!=1)throw new InvalidOperationException("找不到原 AddBuffData 的唯一直接分派。");
    }
    private static void BeginProgramCaster(ScriptExecutor __instance,out ScriptExecutor? __state){__state=programCaster;programCaster=__instance;}
    private static void EndProgramCaster(ScriptExecutor? __state)=>programCaster=__state;
    private static string NativeProcSeries(string member,string source,string originalTarget,string status)=>
        FamiliarTrainingStore.Key("native-blessing-add",member,source,originalTarget,status);
    private long NoteNativeProc(ScopeRef scope,string series,bool authority)
    {
        var k=(scope,series,authority);procSequence.TryGetValue(k,out long count);return procSequence[k]=checked(count+1);
    }
    private static void ReceivedNativeProc(string __0,ISourceData __1)
    {
        if(current is not FamiliarSelectionService s||!s.scopes.IsAuthority||__1 is not AddBuffData d||__0!="AddBuff"+d.fromId||
            s.battleCards.Current is not ScopeRef b||!s.frozenPrograms.TryGetValue(b,out var rules)||!rules.Any(r=>r.Spec.OriginalBlessing==d.dataFromid)||
            d.dataType!=DataType.Buff||FightManager.Instance?.statuses.TryGetValue(d.fromId,out var actor)!=true||actor.fatherObject is not OtherPlayer)return;
        s.NoteNativeProc(b,NativeProcSeries(d.fromId,d.dataFromid,d.toId,d.dataId),true);
    }
    private static void ObserveOriginalAddBuff(EventCenter events,string name,AddBuffData value,bool fromNetwork)
    {
        LocalProc? original=null;
        if(current is FamiliarSelectionService s&&!fromNetwork&&programCaster is ScriptExecutor caster)
            try{original=s.TakeProc(caster,name,value);}catch(Exception e){Diag.For(s.log, "familiar.native-proc-source")?.Write(("reason", e.GetBaseException()));}
        events.EventTrigger(name,value,fromNetwork);
        if(original!=null&&current is FamiliarSelectionService same)
        {
            foreach(var rule in original.Rules)same.waitingProcGroups.TryAdd((original.Event.Id,rule.Release),original);
            same.ExpandOriginalProcs();
        }
    }
    private bool ExactBlessing(RoleTable role,DataConfig data,ScriptExecutor executor,string blessing,string release)
    {
        if(!role.blessingConfigs.Any(x=>ReferenceEquals(x,data))||!ReferenceEquals(data.scriptExecutor,executor)||data.Type!=DataType.Bless||
            benefits.OriginalBenefitSource(DataType.Bless,blessing)!=release)return false;
        var game=GameConfigManager.Instance;var row=game?.GetTable(DataType.Bless)?.GetOneById(blessing);
        return row!=null&&game!.DataConfigCache.TryGetValue(blessing,out var cache)&&cache.Type==DataType.Bless&&!cache.isCompiling&&
            row.Count==data.data.Count&&row.Count==cache.data.Count&&row.All(p=>data.data.TryGetValue(p.Key,out var a)&&a==p.Value&&cache.data.TryGetValue(p.Key,out var b)&&b==p.Value)&&
            executor.ScriptDict.TryGetValue("FightScript",out var actual)&&cache.scriptExecutor.ScriptDict.TryGetValue("FightScript",out var expected)&&Equals(actual,expected);
    }
    private (StatusManager Body,CombatUnitRef Ref)[] OpposingBodies(ScopeRef scope,FightManager fight)
    {
        var read=battleEffects.Bind(host).GetCombatSnapshot(scope);if(!read.IsSuccess)throw new InvalidOperationException(read.Error.Message);
        return read.Value.Units.Where(u=>!u.Dead&&u.CurHp>0&&controllers.RecordTargetSide(u.Unit,u.Team)==CombatTeam.Enemies&&
            fight.statuses.TryGetValue(u.InstanceId,out var target)&&target.fatherObject is Enemy)
            .OrderBy(u=>u.InstanceId,StringComparer.Ordinal).Select(u=>(fight.statuses[u.InstanceId],u.Unit)).ToArray();
    }
    private string OriginalProcCaster(ScopeRef scope,StatusManager body)
    {
        if(network.CurrentMembership.Connected)return controllers.OriginalPlayerBodyStamp(scope,body);
        if(!scopes.IsAuthority||!ReferenceEquals(body,FightPlayer.Instance?.Status))return "";
        int birth=benefits.OriginalBodyBirth(scope,body);
        return birth>0?FamiliarTrainingStore.Key(scope.InstanceId,body.InstanceId,birth):"";
    }
    private (StatusManager,object)[] OriginalProcTargets(ScopeRef scope,FightManager fight,StatusManager caster)
    {
        if(caster.MirrorSc is not ScriptExecutor executor||!ReferenceEquals(caster,executor.Self))return Array.Empty<(StatusManager,object)>();
        var old=executor.Object.ToArray();var previous=executor.status;
        try
        {
            executor.SetStatus("AllTarget");
            var legitimate=new HashSet<StatusManager>(OpposingBodies(scope,fight).Select(x=>x.Body));
            return executor.Object.OfType<StatusManager>().Where(legitimate.Contains).Select(t=>(t,(object)t.fatherObject)).ToArray();
        }
        finally{executor.Object.Clear();foreach(var original in old)executor.Object.Add(original);executor.status=previous;}
    }
    private bool OriginalProcOpen(LocalProc w)
    {
        var room=network.CurrentMembership;
        return scopes.IsLive(w.Scope)&&ReferenceEquals(w.Fight,FightManager.Instance)&&ReferenceEquals(w.Epoch,w.Fight.TempVarsMap)&&
            ReferenceEquals(w.Caster,FightPlayer.Instance?.Status)&&ReferenceEquals(w.Father,w.Caster.fatherObject)&&ReferenceEquals(w.Role,RoleTable.Instance)&&
            ReferenceEquals(w.Executor,w.Data.scriptExecutor)&&ReferenceEquals(w.Caster,w.Executor.Self)&&
            room.RoomId==w.Event.Room&&room.Generation==w.Event.Members;
    }
    private void ExpandOriginalProcs()
    {
        foreach(var group in waitingProcGroups.ToArray())
        {
            var template=group.Value;var source=template.Event;
            if(!OriginalProcOpen(template))
            {waitingProcGroups.Remove(group.Key);Diag.For(log, "familiar.native-proc")?.Write(("original", source.Id), ("release", group.Key.Release), ("result", "OriginalBodyEnded"));continue;}
            var rule=template.Rules.Single(r=>r.Release==group.Key.Release);
            try
            {
                var selected=new TrainingApi(this,host).GetRunEffects(template.Scope,rule.Spec.Plan);
                if(!selected.IsSuccess)continue;
                foreach(var row in selected.Value.Where(r=>r.Kind==rule.Spec.EffectKind))
                {
                    string id=FamiliarTrainingStore.Key(source.Id,rule.Release,row.Blessing,row.Index).Substring(0,32);
                    if(template.Created.Contains(id))continue;
                    var branch=new ProcEvent{Id=id,Member=source.Member,Room=source.Room,Members=source.Members,Sequence=source.Sequence,Blessing=source.Blessing,
                        BaseTarget=source.BaseTarget,BaseStatus=source.BaseStatus,Source=source.Source,Release=rule.Release,Trait=row.Blessing,Entry=row.Index};
                    var work=new LocalProc{Scope=template.Scope,Fight=template.Fight,Epoch=template.Epoch,Role=template.Role,Caster=template.Caster,
                        Father=template.Father,Executor=template.Executor,Data=template.Data,Event=branch};
                    if(rule.Spec.Program==FamiliarStatusProgram.OriginalBlessingAddsEnemyBundle&&template.OriginalPool.Length>0)
                    {
                        var pick=template.OriginalPool[UnityEngine.Random.Range(0,template.OriginalPool.Length)];
                        work.Target=pick.Body;work.TargetFather=pick.Father;branch.Target=pick.Body.InstanceId;
                    }
                    localProcs.Add(id,work);template.Created.Add(id);
                }
                waitingProcGroups.Remove(group.Key);
            }
            catch(Exception ex){Report(source.Member,"original proc "+source.Id+" "+rule.Release+" "+ex.GetBaseException().Message);}
        }
    }
    private LocalProc? TakeProc(ScriptExecutor executor,string name,AddBuffData e)
    {
        if(battleCards.Current is not ScopeRef scope||!frozenPrograms.TryGetValue(scope,out var list)||FightUI.IsReset||
            FightManager.Instance is not FightManager fight||fight.IsFake||!host.HasLocalPlayer||RoleTable.Instance is not RoleTable role||
            role.Id!=host.LocalPlayer.Id||FightPlayer.Instance?.Status is not StatusManager me||!ReferenceEquals(executor.Self,me)||
            !NativeCompanions.IsRoleWriter(me)||name!="AddBuff"+me.InstanceId||e.fromId!=me.InstanceId||
            executor.dataConfig is not DataConfig data||data.data.GetValueOrDefault("Id","")!=e.dataFromid||
            !list.Any(r=>r.Spec.Program!=FamiliarStatusProgram.OwnerRoundCountsEnemyDebuffs&&r.Spec.OriginalBlessing==e.dataFromid))return null;
        string release=benefits.OriginalBenefitSource(DataType.Bless,e.dataFromid);
        if(!ExactBlessing(role,data,executor,e.dataFromid,release))return null;
        var relevant=list.Where(r=>r.Spec.Program!=FamiliarStatusProgram.OwnerRoundCountsEnemyDebuffs&&r.Spec.OriginalBlessing==e.dataFromid).ToArray();
        var m=network.CurrentMembership;
        var nativeSeries=NativeProcSeries(e.fromId,e.dataFromid,e.toId,e.dataId);
        var original=new ProcEvent{Id=Guid.NewGuid().ToString("N"),Room=m.RoomId,Members=m.Generation,Member=role.Id,Blessing=e.dataFromid,
            BaseTarget=e.toId,BaseStatus=e.dataId,Sequence=NoteNativeProc(scope,nativeSeries,false),
            Source=release};
        var work=new LocalProc{Event=original,Scope=scope,Fight=fight,Epoch=fight.TempVarsMap,Role=role,Caster=me,Father=me.fatherObject,Data=data,Executor=executor,
            Rules=relevant,OriginalPool=OriginalProcTargets(scope,fight,me)};
        return work;
    }
    private static string ProcBranchSeries(ProcEvent e)=>FamiliarTrainingStore.Key(NativeProcSeries(e.Member,e.Blessing,e.BaseTarget,e.BaseStatus),e.Release,e.Trait,e.Entry);
    private void RegisterProgramReceiver(OperationCoordinator ops)
    {
        Result<Unit> Validate(NetworkActionContext<ProcEvent> c)
        {
            var e=c.Payload;var room=network.CurrentMembership;
            if(e==null||!Guid.TryParseExact(e.Id,"N",out _)||e.Member!=c.Player.Id||room.RoomId!=e.Room||room.Generation!=e.Members||
                c.Scope.Kind!=ScopeKind.Battle||!familiarFights.TryGetValue(c.Scope,out var f)||!CurrentBattle(f)||!Signed(e.Source)||
                !Signed(e.Release)||!Key(e.Trait)||e.Entry<0||!frozenPrograms.TryGetValue(c.Scope,out var list)||
                !list.Any(r=>r.Release==e.Release&&r.Spec.OriginalBlessing==e.Blessing&&r.Spec.Program!=FamiliarStatusProgram.OwnerRoundCountsEnemyDebuffs&&
                    (e.Target.Length==0||r.Spec.Program==FamiliarStatusProgram.OriginalBlessingAddsEnemyBundle))||
                !f.Original.statuses.TryGetValue(e.Member,out var body)||OriginalProcCaster(c.Scope,body)!=e.Caster||!Key(e.Caster)||
                !f.Save.roleTable.TryGetValue(e.Member,out var role)||role.Id!=e.Member||!role.blessingConfigs.Any(b=>b.data.GetValueOrDefault("Id","")==e.Blessing)||
                benefits.OriginalBenefitSource(DataType.Bless,e.Blessing)!=e.Source||e.Target.Length>0&&!Key(e.TargetStamp))
                return TrainingFail<Unit>(CoreErrorCode.SourceUnavailable,"原祝福、真实玩家、原身体或房间代次不可核实。");
            if(acceptedProcs.TryGetValue((c.Scope,e.Id),out var old)&&old!=FamiliarTrainingStore.Key(e))
                return TrainingFail<Unit>(CoreErrorCode.Conflict,"同一原施加已记录其他内容。");
            string series=NativeProcSeries(e.Member,e.Blessing,e.BaseTarget,e.BaseStatus);
            if(!procSequence.TryGetValue((c.Scope,series,c.Player.Id!=host.LocalPlayer.Id),out long observed)||e.Sequence<=0||e.Sequence>observed)
                return TrainingFail<Unit>(CoreErrorCode.SourceUnavailable,"等待房主收到原生同步的同一施加事件。");
            if(usedNativeProc.TryGetValue((c.Scope,ProcBranchSeries(e),e.Sequence),out var previous)&&previous!=e.Id)
                return TrainingFail<Unit>(CoreErrorCode.Conflict,"该原生施加事件已经由原操作受理。");
            return Trained();
        }
        var registered=commands.RegisterNetworkAction<ProcEvent>(new NetworkActionSpec("FamiliarOriginalBuffEvent",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
            "Familiar.ProcAuthority.v1","Familiar.ProcOriginal.v1","Familiar.ProcReceipt.v1"),Validate,(stage,c)=>
        {
            var w=ops.StageNativeStep(host,stage,"familiar/original-proc/"+c.Payload.Id,()=>Validate(c),()=>AdmitProc(c.Scope,c.Payload));
            return w.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Id):Result<string>.Failure(w.Error);
        });
        if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
    }
    private void SendProcs()
    {
        ExpandOriginalProcs();
        foreach(var w in localProcs.Values.ToArray())
        {
            var e=w.Event;
            if(!OriginalProcOpen(w)){Diag.For(log, "familiar.native-proc")?.Write(("original", e.Id), ("result", "OriginalBodyEnded"));localProcs.Remove(e.Id);continue;}
            if(e.Caster==""){e.Caster=OriginalProcCaster(w.Scope,w.Caster);if(e.Caster.Length==0)continue;}
            if(e.Target!=""&&e.TargetStamp=="")
            {
                if(w.Fight.statuses.TryGetValue(e.Target,out var actual)&&ReferenceEquals(w.Target,actual)&&ReferenceEquals(w.TargetFather,actual.fatherObject))
                {e.TargetStamp=controllers.FamiliarHitTarget(w.Scope,actual);if(e.TargetStamp.Length==0)continue;}
                else e.TargetStamp="OriginalTargetEnded";
            }
            if(scopes.IsAuthority){AdmitProc(w.Scope,e);localProcs.Remove(e.Id);continue;}
            if(w.Ticket!=null)
            {
                var seen=commands.GetNetworkResult(w.Ticket);if(!seen.IsSuccess||seen.Value.Status==OperationStatus.Accepted)continue;
                if(seen.Value.Status==OperationStatus.Committed){localProcs.Remove(e.Id);continue;}
                w.Ticket=null;w.Attempt++;
            }
            if(DateTime.UtcNow<w.Retry)continue;w.Retry=DateTime.UtcNow.AddSeconds(1);
            var sent=commands.SubmitNetworkAction(new NetworkActionRequest<ProcEvent>("Core/FamiliarOriginalBuffEvent",1,w.Scope,"familiar/proc/"+e.Id+"/"+w.Attempt,e));
            if(sent.IsSuccess)w.Ticket=sent.Value;
        }
    }
}
