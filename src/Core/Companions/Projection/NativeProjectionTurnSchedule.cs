using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class NativeCompanions
{
    private sealed class NativeRoleBatch
    {
        internal readonly FightManager Fight;
        private readonly NativeCompanions host;
        private readonly long generation;
        internal readonly object Epoch;
        internal readonly HashSet<FightObject> Roster;
        internal readonly HashSet<Partner> Supplemented = new();
        internal NativeRoleBatch(NativeCompanions host, FightManager fight, IEnumerable<FightObject> roster)
        {
            this.host = host; generation = host.rolePhase;
            Fight = fight;
            Epoch = fight.TempVarsMap;
            Roster = new HashSet<FightObject>(roster);
        }
        internal bool Live => !FightUI.IsReset && ReferenceEquals(Fight, FightManager.Instance)
            && ReferenceEquals(host, active) && generation == host.rolePhase && !Terminal(Fight.fightType)
            && !Fight.IsFake && ReferenceEquals(Epoch, Fight.TempVarsMap);
        internal bool TakingPartnerTurn => Live && Fight.fightType == FightType.Partner;
    }

    private sealed class RoleSeat
    {
        internal readonly NativeRoleBatch Batch;
        internal readonly Partner Body;
        internal RoleSeat(NativeRoleBatch batch, Partner body) { Batch = batch; Body = body; }
    }

    // Iterator factories return before any of their gameplay executes. Capture their concrete
    // state machines inside the factory, before other Harmony patches wrap the returned enumerator.
    private sealed class FactoryCapture
    {
        internal readonly RoleSeat Seat;
        internal readonly bool Body;
        internal IEnumerator? Machine;
        internal int Matches;
        internal FactoryCapture(RoleSeat seat, bool body) { Seat = seat; Body = body; }
    }
    [ThreadStatic] private static FactoryCapture? capturingRole;
    private readonly ConditionalWeakTable<object, NativeRoleBatch> roleBatches = new();
    private readonly ConditionalWeakTable<object, RoleSeat> roleSlots = new(), roleBodies = new();
    private FieldInfo scheduledRoster = null!;
    private long rolePhase;
    private static bool Terminal(FightType type) => type is FightType.None or FightType.Win or FightType.Loss or FightType.Escape;
    private static void ClosingRolePhase(FightManager __instance, FightType __0)
    {
        if (active != null && ReferenceEquals(FightManager.Instance, __instance) && Terminal(__0))
            active.rolePhase++;
    }

    private static readonly MethodInfo BatchFactory = AccessTools.Method(typeof(FightManager), nameof(FightManager.DOAllAction));
    private static readonly MethodInfo SlotFactory = AccessTools.Method(typeof(FightManager), nameof(FightManager.DoAction), new[] { typeof(FightObject) });
    private static readonly MethodInfo BodyFactory = AccessTools.Method(typeof(OtherObj), nameof(OtherObj.DoAction));
    private static readonly MethodInfo ActorFactory = AccessTools.Method(typeof(FightObject), nameof(FightObject.DoAction));
    private static readonly MethodInfo EmitEvent = AccessTools.Method(typeof(EventCenter), nameof(EventCenter.EventTrigger), new[] { typeof(string), typeof(bool) });
    private static readonly MethodInfo SelectAction = AccessTools.Method(typeof(OtherObj), "SetActionObj");

    private void AttachRoleSchedule()
    {
        MethodInfo Step(MethodInfo factory) => AccessTools.EnumeratorMoveNext(factory)
            ?? throw new MissingMethodException(factory.DeclaringType?.FullName, factory.Name + ".MoveNext");
        void Patch(MethodInfo method, string transpiler) =>
            hooks.Patch(method, transpiler: new HarmonyMethod(typeof(NativeCompanions), transpiler));
        Hook(typeof(FightManager), nameof(FightManager.ChangeUnit), pre: nameof(ClosingRolePhase), args: new[] { typeof(FightType) });
        var batch = Step(BatchFactory);
        // This is the immutable list built by DOAllAction, including the original player slots.
        scheduledRoster = AccessTools.GetDeclaredFields(batch.DeclaringType).Single(field =>
            field.Name.StartsWith("<tempList>", StringComparison.Ordinal) && typeof(IEnumerable<FightObject>).IsAssignableFrom(field.FieldType));
        Patch(SlotFactory, nameof(TrackRoleFactory));
        Patch(BodyFactory, nameof(TrackRoleFactory));
        Patch(batch, nameof(BindRoleScheduleEdge));
        Patch(Step(SlotFactory), nameof(BindRoleScheduleEdge));
        Patch(Step(BodyFactory), nameof(BindRoleScheduleEdge));
    }

    private static IEnumerable<CodeInstruction> TrackRoleFactory(IEnumerable<CodeInstruction> code, MethodBase __originalMethod)
    {
        bool slot = __originalMethod.Equals(SlotFactory);
        var record = AccessTools.Method(typeof(NativeCompanions), slot ? nameof(CapturedSlot) : nameof(CapturedBody));
        foreach (var line in code)
        {
            if (line.opcode == OpCodes.Ret)
            {
                yield return new CodeInstruction(OpCodes.Dup).MoveLabelsFrom(line).MoveBlocksFrom(line);
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                if (slot) yield return new CodeInstruction(OpCodes.Ldarg_1);
                yield return new CodeInstruction(OpCodes.Call, record);
            }
            yield return line;
        }
    }

    private static void CapturedSlot(IEnumerator machine, FightManager fight, FightObject actor)
    {
        var capture = capturingRole;
        if (capture != null && !capture.Body && ReferenceEquals(capture.Seat.Batch.Fight, fight) && ReferenceEquals(capture.Seat.Body, actor))
        { capture.Machine = machine; capture.Matches++; }
    }

    private static void CapturedBody(IEnumerator machine, OtherObj body)
    {
        var capture = capturingRole;
        if (capture != null && capture.Body && ReferenceEquals(capture.Seat.Body, body))
        { capture.Machine = machine; capture.Matches++; }
    }

    private static IEnumerable<CodeInstruction> BindRoleScheduleEdge(IEnumerable<CodeInstruction> code, MethodBase __originalMethod)
    {
        int edges = 0, events = 0, selections = 0;
        foreach (var line in code)
        {
            string replacement;
            if (line.Calls(SlotFactory)) { replacement = nameof(ScheduledActor); edges++; }
            else if (line.Calls(ActorFactory)) { replacement = nameof(ScheduledBody); edges++; }
            else if (line.Calls(EmitEvent)) { replacement = nameof(ScheduledEvent); events++; }
            else if (line.Calls(SelectAction))
            {
                yield return new CodeInstruction(OpCodes.Dup).MoveLabelsFrom(line).MoveBlocksFrom(line);
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return CodeInstruction.Call(typeof(NativeCompanions), nameof(PlayScheduledRole));
                yield return line;
                selections++;
                continue;
            }
            else { yield return line; continue; }
            yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(line).MoveBlocksFrom(line);
            yield return CodeInstruction.Call(typeof(NativeCompanions), replacement);
        }
        bool body = __originalMethod.DeclaringType?.DeclaringType == typeof(OtherObj);
        if (body ? selections != 1 || events != 2 || edges != 0 : edges != 1 || events != 0 || selections != 0)
            throw new InvalidOperationException("原生行动协程的排程、回合开始或选招接点与当前游戏版本不符。");
    }

    private static IEnumerator ScheduledActor(FightManager fight, FightObject actor, object nativeBatch)
    {
        var host = active;
        if (host == null || fight.IsFake || FightUI.IsReset || !ReferenceEquals(fight, FightManager.Instance))
            return fight.DoAction(actor);
        var batch = host.roleBatches.GetValue(nativeBatch, frame =>
            new NativeRoleBatch(host, fight, (IEnumerable<FightObject>)host.scheduledRoster.GetValue(frame)));
        if (!batch.Live || actor is FightPlayer) return fight.DoAction(actor);
        return host.BeforeRoleSlot(batch, actor);
    }

    private IEnumerator BeforeRoleSlot(NativeRoleBatch batch, FightObject actor)
    {
        foreach (var extra in world.FreshRoleBodies().Where(p => !batch.Roster.Contains(p) && !ReferenceEquals(p, actor)).ToArray())
            if (batch.Live && world.LiveNativeRole(extra) && batch.Supplemented.Add(extra))
                yield return OpenSlot(batch, extra);
        yield return batch.Live ? OpenSlot(batch, actor) : batch.Fight.DoAction(actor);
    }

    private IEnumerator OpenSlot(NativeRoleBatch batch, FightObject actor) =>
        actor is Partner role && world.LiveNativeRole(role)
            ? CaptureMachine(new RoleSeat(batch, role), false)
            : batch.Fight.DoAction(actor);

    private IEnumerator CaptureMachine(RoleSeat seat, bool body)
    {
        var previous = capturingRole;
        var capture = new FactoryCapture(seat, body);
        IEnumerator result;
        try
        {
            capturingRole = capture;
            result = body ? seat.Body.DoAction() : seat.Batch.Fight.DoAction(seat.Body);
        }
        finally { capturingRole = previous; }
        if (capture.Matches != 1 || capture.Machine == null) return result;
        (body ? roleBodies : roleSlots).Add(capture.Machine, seat);
        return body ? WithOriginalRole(seat, result) : result;
    }

    private static IEnumerator ScheduledBody(FightObject actor, object nativeSlot)
    {
        var host = active;
        if (host != null && host.roleSlots.TryGetValue(nativeSlot, out var seat) && seat.Batch.Live
            && ReferenceEquals(seat.Body, actor) && host.world.LiveNativeRole(seat.Body))
            return host.CaptureMachine(seat, true);
        return actor.DoAction();
    }

    private IEnumerator WithOriginalRole(RoleSeat seat, IEnumerator original)
    {
        var receipt = world.ObserveRoleSeat(seat.Body);
        try
        {
            while (original.MoveNext()) yield return original.Current;
            if (receipt == null || !seat.Batch.Live) yield break;
            world.FinishHostSeat(receipt);
            while (seat.Batch.Live && world.WaitForHostSeat(receipt)) yield return null;
        }
        finally { (original as IDisposable)?.Dispose(); }
    }

    private static void ScheduledEvent(EventCenter center, string name, bool global, object nativeBody)
    {
        var host = active;
        if (!global && host != null && host.roleBodies.TryGetValue(nativeBody, out var seat)
            && seat.Batch.TakingPartnerTurn && name == "StartRound" + seat.Body.InstanceId)
            host.world.TickProjectionClock(seat.Body, seat.Batch);
        center.EventTrigger(name, global);
    }

    private static void PlayScheduledRole(OtherObj actor, object nativeBody)
    {
        var host = active;
        if (host != null && host.roleBodies.TryGetValue(nativeBody, out var seat) && seat.Batch.TakingPartnerTurn && ReferenceEquals(seat.Body, actor))
            host.world.PlayNativeRole(seat.Body, seat.Batch, () => seat.Batch.TakingPartnerTurn);
    }
}
