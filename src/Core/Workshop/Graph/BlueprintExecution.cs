using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;
using Aura.Core.Combat.Cards;
using Aura.Core.Combat.Careers;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Workshop.Graph;

/// <summary>Used by compiler-owned native card scripts. Every deferred call retains the issuing card, role, physical battle and room.</summary>
public sealed partial class BlueprintExecution
{
    private readonly BlueprintRuntime runtime;
    private readonly ScopeRef scope;
    private readonly FightManager fight;
    private readonly FightUnit phase;
    private readonly bool ownerTurnEnded;
    private readonly StatusManager actor;
    private readonly RoleTable role;
    private readonly ScriptExecutor script;
    private readonly IDataConfig data;
    private readonly object parent;
    private readonly string room;
    internal readonly WorkTrigger Trigger;
    internal readonly string Play,OriginalStep;
    internal readonly string PhaseName,ActionRole;
    internal readonly int NativeBatch;
    internal string Card => publication.Release.NativeCardId!;
    internal ScopeRef Bound => scope;
    internal StatusManager Source => actor;
    private readonly long members;
    private readonly Dictionary<StatusManager,object> bodies = new();
    private readonly WorkPublication publication;
    private readonly List<Action> cleanup=new();
    private bool closed;
    internal readonly string Id = Guid.NewGuid().ToString("N");
    internal BlueprintExecution(BlueprintRuntime runtime, ScopeRef scope, FightManager fight, StatusManager actor,
        RoleTable role, ScriptExecutor script, WorkPublication publication, FightUnit phase,WorkTrigger trigger)
    {
        this.runtime = runtime; this.scope = scope; this.fight = fight; this.actor = actor; this.role = role; this.script = script;
        this.publication = publication; this.phase = phase; ownerTurnEnded = FightPlayer.Instance.isEnd;
        PhaseName=fight.fightType.ToString(); ActionRole=fight.NowActionRole??""; NativeBatch=BlueprintRuntime.PhaseBatch(fight);
        Trigger=trigger;Play=trigger==WorkTrigger.Use?CombatCardService.CurrentPlayId??"":"";OriginalStep=trigger==WorkTrigger.Use?CombatCardService.CurrentEffectStep??"":"";
        data = script.dataConfig; parent = actor.fatherObject;
        var membership = runtime.Network.CurrentMembership;
        room = membership.RoomId; members = membership.Generation;
    }
    public static BlueprintExecution? Begin(ScriptExecutor executor,string trigger) => BlueprintRuntime.Current?.Start(executor,trigger);
    public bool Active
    {
        get
        {
            var member = runtime.Network.CurrentMembership;
            return !closed && ReferenceEquals(BlueprintRuntime.Current,runtime) && runtime.Scopes.IsLive(scope) && ReferenceEquals(FightManager.Instance,fight) &&
                !fight.IsFake && !FightUI.IsReset && fight.fightType is not (FightType.None or FightType.Win or FightType.Loss or FightType.Escape) &&
                ReferenceEquals(BlueprintRuntime.OriginalPhase(fight),phase) && BlueprintRuntime.PhaseBatch(fight)==NativeBatch &&
                (fight.NowActionRole??"")==ActionRole && FightPlayer.Instance != null && FightPlayer.Instance.isEnd == ownerTurnEnded &&
                member.RoomId == room && member.Generation == members && ReferenceEquals(role,RoleTable.Instance) &&
                ReferenceEquals(FightPlayer.Instance?.Status,actor) && ReferenceEquals(actor.fatherObject,parent) && ReferenceEquals(script.Self,actor) &&
                ReferenceEquals(script.dataConfig,data) && actor.CurHp > 0 && actor.state != IStatusManager.State.Dead;
        }
    }
    public bool Contains(IStatusManager? value)
    {
        if (!Active || value is not StatusManager body || body==null || body.fatherObject==null || body.CurHp<=0 ||
            body.state==IStatusManager.State.Dead || !fight.statuses.TryGetValue(body.InstanceId,out var now) || !ReferenceEquals(body,now)) return false;
        if (bodies.TryGetValue(body,out var first)) return ReferenceEquals(body.fatherObject,first);
        bodies.Add(body,body.fatherObject);
        return true;
    }
    public bool SameStatus(IStatusManager value,string id) => Contains(value) && value is StatusManager body &&
        publication.Program.Blueprint!.BuffReferences.TryGetValue(id,out var version) && runtime.Careers.OpeningBuffMatches(body,id,version);
    public void OnEnd(Action release)
    {
        if(closed)release();else cleanup.Add(release);
    }
    public void Finish()
    {
        if (closed) return;
        closed = true; CancelChoice(); bodies.Clear(); runtime.Forget(this);
        foreach(var release in cleanup.ToArray())try{release();}catch(Exception e){Diag.For(runtime.Log, "work.blueprint-cleanup")?.Write(("reason", e.GetBaseException()));}
        cleanup.Clear();
    }
}

internal sealed partial class BlueprintRuntime : IDisposable
{
    internal static BlueprintRuntime? Current { get; private set; }
    internal readonly ScopeCatalog Scopes;
    internal readonly CombatCardService Cards;
    internal readonly CareerRuleService Careers;
    internal readonly NetworkActionService Network;
    internal readonly Aura.Core.Companions.CompanionProjectionService Companions;
    internal readonly IChoiceApi Choices;
    internal readonly Action<string> Log;
    internal readonly Dictionary<string,WorkPublication> Published;
    private readonly Func<string,WorkPublication?> deliverySource;
    private readonly HashSet<BlueprintExecution> pending = new();
    private readonly Queue<Action> ready = new();
    private readonly Harmony hooks = new("Aura.Core.Workshop.OriginalCard");
    private static CardItem? currentCard;
    private static string currentTrigger="";
    private sealed class Placement
    {
        internal CardItem Card=null!;
        internal WorkTrigger Event;
        internal bool Seen;
    }
    [ThreadStatic] private static Placement? placement;
    private static readonly System.Reflection.FieldInfo nativePhase=AccessTools.Field(typeof(FightManager),"fightUnit") ??
        throw new MissingFieldException(typeof(FightManager).FullName,"fightUnit");
    internal static FightUnit? OriginalPhase(FightManager fight)=>nativePhase.GetValue(fight) as FightUnit;
    private static readonly System.Reflection.FieldInfo consumedBatch=AccessTools.Field(typeof(FightManager),"lastConsumedActionIntentBatchRevision") ??
        throw new MissingFieldException(typeof(FightManager).FullName,"lastConsumedActionIntentBatchRevision");
    internal static int PhaseBatch(FightManager fight)=>(int)consumedBatch.GetValue(fight);
    internal BlueprintRuntime(ScopeCatalog scopes,CombatCardService cards,CareerRuleService careers,NetworkActionService network,IChoiceApi choices,
        Dictionary<string,WorkPublication> published,Func<string,WorkPublication?> deliverySource,
        Aura.Core.Companions.CompanionProjectionService companions,Action<string> log)
    {
        Scopes=scopes; Cards=cards; Careers=careers; Network=network; Choices=choices; Published=published; Companions=companions;Log=log;
        this.deliverySource=deliverySource;
        var exact=AccessTools.Method(typeof(CardItem),"$Rougamo_RunScript",new[]{typeof(string)}) ?? throw new InvalidOperationException("找不到原卡脚本入口。");
        hooks.Patch(exact,new HarmonyMethod(typeof(BlueprintRuntime),nameof(Enter)),finalizer:new HarmonyMethod(typeof(BlueprintRuntime),nameof(Leave)));
        var draw=AccessTools.Method(typeof(CommonCardItem),"$Rougamo_DrawEffect",Type.EmptyTypes)??throw new MissingMethodException("CommonCardItem.DrawEffect");
        var drop=AccessTools.Method(typeof(CardItem),"$Rougamo_InternalThrow",new[]{typeof(bool)})??throw new MissingMethodException("CardItem.InternalThrow");
        hooks.Patch(draw,new HarmonyMethod(typeof(BlueprintRuntime),nameof(EnterDraw)),finalizer:new HarmonyMethod(typeof(BlueprintRuntime),nameof(LeavePlacement)));
        hooks.Patch(drop,new HarmonyMethod(typeof(BlueprintRuntime),nameof(EnterDrop)),finalizer:new HarmonyMethod(typeof(BlueprintRuntime),nameof(LeavePlacement)));
        ConfigureDelivery();Current=this;Network.Ticked+=Tick;scopes.Released+=OnClose;
    }
    private static void Enter(CardItem __instance,string __0,out (CardItem?,string) __state)
    { __state=(currentCard,currentTrigger);currentCard=__instance;currentTrigger=__0; }
    private static Exception? Leave(Exception? __exception,(CardItem?,string) __state)
    { (currentCard,currentTrigger)=__state;return __exception; }
    private static void EnterDraw(CardItem __instance,out Placement? __state)
    {__state=placement;placement=new Placement{Card=__instance,Event=WorkTrigger.Draw};}
    private static void EnterDrop(CardItem __instance,out Placement? __state)
    {__state=placement;placement=new Placement{Card=__instance,Event=WorkTrigger.Discard};}
    private static Exception? LeavePlacement(Exception? __exception,Placement? __state){placement=__state;return __exception;}
    internal BlueprintExecution? Start(ScriptExecutor executor,string trigger)
    {
        if (!Enum.TryParse<WorkTrigger>(trigger,out var timing)||timing.ToString()!=trigger||Cards.Current is not ScopeRef battle||
            FightManager.Instance is not FightManager f||f.IsFake||executor?.dataConfig is not DataConfig original||
            !original.data.TryGetValue("Id",out string id)||!Published.TryGetValue(id,out var published)||!published.Program.Has(timing)||
            executor.Self is not StatusManager actor||!ReferenceEquals(FightPlayer.Instance?.Status,actor)||actor.fatherObject==null||
            RoleTable.Instance is not RoleTable role||role.Id!=Cards.Player.Id||role.Id!=actor.InstanceId||OriginalPhase(f) is not FightUnit phase) return null;
        string expected=timing==WorkTrigger.Draw?"DrawScript":timing==WorkTrigger.Discard?"DropScript":"UseScript";
        bool atCard=currentCard!=null&&currentTrigger==expected&&ReferenceEquals(currentCard.dataConfig,original)&&ReferenceEquals(currentCard.scriptExecutor,executor);
        // The native Instant continuation invokes the original paid executor from buff_timelock after the hand control has gone away.
        if (timing==WorkTrigger.Use)
        {
            if (Cards.Source is not NativeCombatCards board || !board.IsBlueprintUse(atCard?currentCard:null,executor))return null;
        }
        else
        {
            if(!atCard||placement==null||placement.Seen||!ReferenceEquals(placement.Card,currentCard)||placement.Event!=timing)return null;
            placement.Seen=true;
        }
        var invocation=new BlueprintExecution(this,battle,f,actor,role,executor,published,phase,timing);
        if(!invocation.Active)return null;
        pending.Add(invocation);return invocation;
    }
    internal void Later(Action action)=>ready.Enqueue(action);
    internal void Forget(BlueprintExecution one)=>pending.Remove(one);
    private void OnClose(ScopeRef _){foreach(var e in pending.Where(p=>!p.Active).ToArray())e.Finish();}
    private void Tick()
    {
        PollDelivery();
        foreach(var e in pending.Where(p=>!p.Active).ToArray())e.Finish();
        for(int count=ready.Count;count>0;count--)
        {
            try{ready.Dequeue()();}catch(Exception e){Diag.For(Log, "work.blueprint-interrupted")?.Write(("reason", e.GetBaseException()));}
        }
    }
    public void Dispose()
    {
        Network.Ticked-=Tick;Scopes.Released-=OnClose;CloseDelivery();
        foreach(var e in pending.ToArray())e.Finish();
        if(ReferenceEquals(Current,this)){Current=null;hooks.UnpatchAll("Aura.Core.Workshop.OriginalCard");currentCard=null;currentTrigger="";}
        ready.Clear();Published.Clear();
    }
}
