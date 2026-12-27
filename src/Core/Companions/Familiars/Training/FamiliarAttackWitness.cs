using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using HarmonyLib;
using Witch.Core;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    internal string FamiliarAttackPlayer(ScopeRef b,StatusManager player)=>IntentPlayerStamp(b,player);
}

internal sealed partial class FamiliarSelectionService
{
    private sealed class AttackTarget { public string Instance="",Birth="",Primary=""; }
    private sealed class AttackFact
    {
        public string Id="",Player="",Room="",Source="";
        public int Health;
        public long Seq,Members;
        public AttackTarget[] Targets=Array.Empty<AttackTarget>();
    }
    private sealed class LocalAttack
    {
        internal ScopeRef Scope;
        internal RoleTable Role=null!;internal StatusManager Caster=null!;
        internal ScriptExecutor Mirror=null!;internal FightObject Father=null!;internal FightManager Fight=null!;
        internal object Epoch=null!;internal AttackFact Fact=null!;
        internal StatusManager[] Targets=Array.Empty<StatusManager>();internal FightObject[] Parents=Array.Empty<FightObject>();
        internal int Attempt;internal NetworkTicket? Ticket;internal TimeSpan Retry;
    }
    private const string AttackPatches="Aura.Core.Familiars.OriginalAttacks";
    private readonly Dictionary<(ScopeRef Scope,string Member,bool Remote),long> attackSequences=new();
    private readonly Dictionary<(ScopeRef Scope,string Member,long Seq),LocalAttack> localAttacks=new();
    private Harmony? attackHarmony;
    [ThreadStatic] private static ScriptExecutor? activeAttack;
    private void AttachOriginalAttacks()
    {
        scopes.Changed+=FreezeAttacks;scopes.Released+=CloseOriginalAttacks;network.Ticked+=PumpAttacks;
        attackReadSubscription=network.RegisterMemberProjection("Companions.FamiliarAttackHealth.v1",ProjectAttackHealth,ReceiveAttackHealth);
        attackHarmony=new Harmony(AttackPatches);
        HarmonyMethod H(string name)=>new(typeof(FamiliarSelectionService),name);
        attackHarmony.Patch(AccessTools.Method(typeof(ScriptExecutor),nameof(ScriptExecutor.Damage),new[]{typeof(string),typeof(string)}),
            prefix:H(nameof(EnterAttack)),finalizer:H(nameof(LeaveAttack)),transpiler:H(nameof(RealAttackEvents)));
        attackHarmony.Patch(AccessTools.Method(typeof(EventCenter),nameof(EventCenter.EventTrigger),new[]{typeof(string),typeof(bool)}),prefix:H(nameof(ReceivedAttackDone)));
    }
    private void DetachOriginalAttacks()
    {
        scopes.Changed-=FreezeAttacks;scopes.Released-=CloseOriginalAttacks;network.Ticked-=PumpAttacks;
        attackHarmony?.UnpatchAll(AttackPatches);attackReadSubscription?.Dispose();attackHealthRequests.Clear();ownerAttackFacts.Clear();ownerAttackReads.Clear();
        attackSequences.Clear();attackSources.Clear();attackRules.Clear();localAttacks.Clear();attackBatches.Clear();attackProgress.Clear();
    }
    private void CloseOriginalAttacks(ScopeRef scope)
    {
        attackSources.Remove(scope);
        foreach(var k in attackHealthRequests.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())attackHealthRequests.Remove(k);
        foreach(var k in ownerAttackReads.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())ownerAttackReads.Remove(k);
        foreach(var k in ownerAttackFacts.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())ownerAttackFacts.Remove(k);
        foreach(var k in attackSequences.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())attackSequences.Remove(k);
        foreach(var k in localAttacks.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())localAttacks.Remove(k);
        foreach(var k in attackBatches.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())
        {if(!attackBatches[k].Done)Diag.For(log, "familiar.attack-unsettled")?.Write(("original", attackBatches[k].Fact.Id), ("scope", scope.InstanceId));attackBatches.Remove(k);}
        foreach(var k in attackProgress.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())attackProgress.Remove(k);
    }
    private static void EnterAttack(ScriptExecutor __instance,out ScriptExecutor? __state){__state=activeAttack;activeAttack=__instance;}
    private static void LeaveAttack(ScriptExecutor? __state)=>activeAttack=__state;
    private static IEnumerable<CodeInstruction> RealAttackEvents(IEnumerable<CodeInstruction> native)
    {
        var target=AccessTools.Method(typeof(EventCenter),nameof(EventCenter.EventTrigger),new[]{typeof(string),typeof(bool)});
        var replacement=AccessTools.Method(typeof(FamiliarSelectionService),nameof(OriginalAttackDispatch));int n=0;
        foreach(var i in native){if(i.Calls(target)){i.opcode=OpCodes.Call;i.operand=replacement;n++;}yield return i;}
        if(n!=2)throw new InvalidOperationException("原攻击与攻击结束的两个实名分派位置已变化。");
    }
    private static void OriginalAttackDispatch(EventCenter e,string name,bool fromNetwork)
    {
        var script=activeAttack;var source=script?.Self as StatusManager;LocalAttack? sample=null;
        if(!fromNetwork&&current is FamiliarSelectionService s&&source!=null&&name=="AttackDone"+source.InstanceId&&!FamiliarHitNative.Emitting&&s.generatedEchoDepth==0)
            try{sample=s.CaptureAttack(source);}catch(Exception failure){s.Report(source.InstanceId,failure.GetBaseException().Message);}
        e.EventTrigger(name,fromNetwork);
        if(sample!=null&&ReferenceEquals(sample.Caster,source)&&current is FamiliarSelectionService currentService)
        {
            currentService.localAttacks.TryAdd((sample.Scope,sample.Role.Id,sample.Fact.Seq),sample);
            currentService.ownerAttackFacts.TryAdd((sample.Scope,sample.Fact.Id),sample);
        }
    }
    private long NextAttack(ScopeRef scope,string player,bool remote)
    {
        var k=(scope,player,remote);attackSequences.TryGetValue(k,out long n);return attackSequences[k]=checked(n+1);
    }
    private static void ReceivedAttackDone(string __0,bool __1)
    {
        if(!__1||current is not FamiliarSelectionService s||!s.scopes.IsAuthority||!__0.StartsWith("AttackDone",StringComparison.Ordinal)||
            s.battleCards.Current is not ScopeRef b||!s.attackSources.ContainsKey(b)||FightManager.Instance?.IsFake!=false)return;
        string player=__0.Substring("AttackDone".Length);
        if(FightManager.Instance.statuses.TryGetValue(player,out var unit)&&unit.fatherObject is OtherPlayer)s.NextAttack(b,player,true);
    }
    private LocalAttack? CaptureAttack(StatusManager source)
    {
        if(battleCards.Current is not ScopeRef scope||!attackSources.TryGetValue(scope,out var rules)||rules.Length==0||!scopes.IsLive(scope)||FightUI.IsReset||
            FightManager.Instance is not FightManager fight||fight.IsFake||!host.HasLocalPlayer||RoleTable.Instance is not RoleTable role||role.Id!=host.LocalPlayer.Id||
            source.InstanceId!=role.Id||!ReferenceEquals(source,FightPlayer.Instance?.Status)||!NativeCompanions.IsRoleWriter(source)||
            source.MirrorSc is not ScriptExecutor mirror||!ReferenceEquals(mirror.Self,source))return null;
        var resolved=battleEffects.Bind(host).GetCombatSnapshot(scope);if(!resolved.IsSuccess)return null;
        var original=mirror.Object;var status=mirror.status;var previous=mirror.Target;StatusManager[] targets;
        try
        {
            mirror.Object=new List<IStatusManager>(original);mirror.SetStatus("AllTarget");
            targets=mirror.Object.OfType<StatusManager>().Where(t=>t.CurHp>0&&t.fatherObject is Enemy&&
                resolved.Value.Units.Any(u=>u.InstanceId==t.InstanceId&&!u.Dead&&controllers.RecordTargetSide(u.Unit,u.Team)==CombatTeam.Enemies)).ToArray();
        }
        finally{mirror.Object=original;mirror.status=status;mirror.Target=previous;}
        var room=network.CurrentMembership;
        var message=new AttackFact{Id=Guid.NewGuid().ToString("N"),Player=role.Id,Room=room.RoomId,Members=room.Generation,Seq=NextAttack(scope,role.Id,false),Health=Math.Max(0,source.CurHp),
            Targets=targets.Select(t=>new AttackTarget{Instance=t.InstanceId,Primary=Guid.NewGuid().ToString("N")}).ToArray()};
        return new LocalAttack{Scope=scope,Role=role,Caster=source,Mirror=mirror,Father=source.fatherObject,Fight=fight,Epoch=fight.TempVarsMap,
            Targets=targets,Parents=targets.Select(t=>t.fatherObject).ToArray(),Fact=message};
    }
    private string AttackActor(ScopeRef scope,StatusManager body)
    {
        if(network.CurrentMembership.Connected)return controllers.FamiliarAttackPlayer(scope,body);
        int birth=benefits.OriginalBodyBirth(scope,body);return birth>0?FamiliarTrainingStore.Key(scope.InstanceId,body.InstanceId,birth):"";
    }
    private bool CurrentAttack(LocalAttack w)=>scopes.IsLive(w.Scope)&&!FightUI.IsReset&&ReferenceEquals(w.Fight,FightManager.Instance)&&
        ReferenceEquals(w.Epoch,w.Fight.TempVarsMap)&&ReferenceEquals(w.Father,w.Caster.fatherObject)&&ReferenceEquals(w.Caster,FightPlayer.Instance?.Status)&&
        ReferenceEquals(w.Mirror,w.Caster.MirrorSc)&&ReferenceEquals(w.Mirror.Self,w.Caster)&&ReferenceEquals(w.Role,RoleTable.Instance)&&
        network.CurrentMembership.RoomId==w.Fact.Room&&network.CurrentMembership.Generation==w.Fact.Members;
    private void SendAttacks()
    {
        foreach(var pair in localAttacks.ToArray())
        {
            var w=pair.Value;var e=w.Fact;
            if(!CurrentAttack(w)){Diag.For(log, "familiar.original-attack-cancelled")?.Write(("original", e.Id), ("reason", "OriginalBodyEnded"));localAttacks.Remove(pair.Key);continue;}
            e.Source=AttackActor(w.Scope,w.Caster);if(e.Source=="")continue;
            bool ready=true;
            for(int i=0;i<e.Targets.Length;i++)
            {
                var t=e.Targets[i];if(t.Birth!="")continue;var body=w.Targets[i];
                if(!w.Fight.statuses.TryGetValue(t.Instance,out var actual)||!ReferenceEquals(actual,body)||!ReferenceEquals(w.Parents[i],body.fatherObject)||body.CurHp<=0)
                {t.Birth="OriginalTargetEnded";continue;}
                var birth=controllers.FamiliarHitTarget(w.Scope,body);
                if(birth==""){ready=false;continue;}
                t.Birth=birth;
                if(!scopes.IsAuthority)sentPrimary[t.Primary]=new RemoteHit{Scope=w.Scope,Fight=w.Fight,Epoch=w.Epoch,Source=w.Caster,Enemy=body,OriginalParent=w.Father,
                    OriginalScript=w.Mirror,Id=t.Primary,Room=e.Room,Members=e.Members,Target=birth,TargetProven=true};
            }
            if(!ready)continue;
            if(scopes.IsAuthority){RecordAttack(w.Scope,e,w);localAttacks.Remove(pair.Key);continue;}
            if(w.Ticket!=null)
            {
                var seen=commands.GetNetworkResult(w.Ticket);if(!seen.IsSuccess||seen.Value.Status==OperationStatus.Accepted)continue;
                if(seen.Value.Status==OperationStatus.Committed){localAttacks.Remove(pair.Key);continue;}w.Ticket=null;w.Attempt++;
            }
            if(RuntimeClock.Elapsed<w.Retry)continue;w.Retry=RuntimeClock.AfterSeconds(1);
            var sent=commands.SubmitNetworkAction(new NetworkActionRequest<AttackFact>("Core/FamiliarOriginalAttack",1,w.Scope,"familiar/attack/"+e.Id+"/"+w.Attempt,e));
            if(sent.IsSuccess)w.Ticket=sent.Value;
        }
    }
    private void RegisterAttackReceiver(OperationCoordinator op)
    {
        RegisterAttackHealth(op);
        Result<Unit> Valid(NetworkActionContext<AttackFact> c)
        {
            var e=c.Payload;var m=network.CurrentMembership;
            if(e==null||c.Player.Id!=e.Player||m.RoomId!=e.Room||m.Generation!=e.Members||!Guid.TryParseExact(e.Id,"N",out _)||e.Seq<1||e.Health<0||
                !attackSources.ContainsKey(c.Scope)||!familiarFights.TryGetValue(c.Scope,out var f)||!CurrentBattle(f)||!f.Original.statuses.TryGetValue(e.Player,out var caster)||
                !Signed(e.Source)||AttackActor(c.Scope,caster)!=e.Source||!attackSequences.TryGetValue((c.Scope,e.Player,true),out long seen)||seen<e.Seq||
                e.Targets==null||e.Targets.Any(t=>t==null||!Key(t.Instance)||!Key(t.Birth)||!Guid.TryParseExact(t.Primary,"N",out _))||
                e.Targets.Select(t=>t.Primary).Distinct(StringComparer.Ordinal).Count()!=e.Targets.Length||e.Targets.Select(t=>t.Instance).Distinct(StringComparer.Ordinal).Count()!=e.Targets.Length)
                return TrainingFail<Unit>(CoreErrorCode.SourceUnavailable,"等待原玩家、原生 AttackDone、原身体及敌方出生。");
            if(attackBatches.TryGetValue((c.Scope,e.Player,e.Seq),out var existing)&&FamiliarTrainingStore.Key(existing.Fact)!=FamiliarTrainingStore.Key(e))
                return TrainingFail<Unit>(CoreErrorCode.Conflict,"同一原攻击已有不同凭据。");
            return Trained();
        }
        var r=commands.RegisterNetworkAction<AttackFact>(new NetworkActionSpec("FamiliarOriginalAttack",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
            "Familiar.AttackEvent.v1","Familiar.AttackBatch.v1","Familiar.AttackReceipt.v1"),Valid,(stage,c)=>
        {var result=op.StageNativeStep(host,stage,"familiar/attack/"+c.Payload.Id,()=>Valid(c),()=>RecordAttack(c.Scope,c.Payload,null));
            return result.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Id):Result<string>.Failure(result.Error);});
        if(!r.IsSuccess)throw new InvalidOperationException(r.Error.Message);
    }
}
