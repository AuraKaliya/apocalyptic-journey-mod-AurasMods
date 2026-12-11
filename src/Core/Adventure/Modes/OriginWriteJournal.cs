using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes;

// A player's copy keeps proof across a crash between the native setter, its observers and the host's .sav.
internal sealed class OriginWriteJournal
{
    private sealed class Evidence
    {
        public string Save = "", Player = "", Intent = "", Order = "", Site = "", Phase = "Armed";
        public int Revision, SpecialCount;
        public string Attribute = "", Primary = "";
        public int Value;
        public OpeningNativeRole.Steps? Before, Returned;
        public string[] OriginalMarkers = Array.Empty<string>(), ReturnedMarkers = Array.Empty<string>();
        public HashSet<string> Deliveries = new(StringComparer.Ordinal);
    }

    private readonly string path;
    private readonly Evidence entry;
    private static FieldInfo? callbackRole, callbackDefinition;
    private static readonly PropertyInfo? MarkerItems = AccessTools.Property(typeof(Collection<string>), "Items");
    internal static bool Available { get; private set; }
    [ThreadStatic] private static OriginWriteJournal? active;
    [ThreadStatic] private static RoleTable? writing;
    [ThreadStatic] private static OpeningOrder? producing;
    internal string Site => entry.Site;

    internal static void Attach(Harmony patches, Action<string> log)
    {
        Available = false;
        try
        {
            var callback = typeof(RoleTable).GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public)
                .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
                .Single(m => m.Name == "<TryAddBless>b__0" && m.GetParameters().Length == 0);
            var fields = callback.DeclaringType!.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            callbackRole = fields.Single(f => f.FieldType == typeof(RoleTable));
            callbackDefinition = fields.Single(f => f.FieldType == typeof(string));
            patches.Patch(AccessTools.Method(typeof(RoleTable), "OnPropertyChanged"),
                prefix: new HarmonyMethod(typeof(OriginWriteJournal), nameof(BeforeNotification)) { priority = Priority.First });
            patches.Patch(callback, prefix: new HarmonyMethod(typeof(OriginWriteJournal), nameof(BeforeDelayedDelivery)) { priority = Priority.First });
            Available = true;
        }
        catch (Exception ex) { Diag.For(log, "adventure.origin-observer-unavailable")?.Write(("reason", ex.GetBaseException())); }
    }

    internal static OriginWriteJournal Open(string root, OpeningOrder order, string assigned)
    {
        string identity = OpeningOrder.Hash(new[] {order.Save, order.Player, order.Intent, order.Signature});
        string target = AtomicFileStore.Resolve(root, "Origins/" + identity.Substring(0, 32) + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var gate = new FileStream(target + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        Evidence record;
        if (File.Exists(target)) record = Decode(target);
        else
        {
            if (assigned.Length != 0) throw new InvalidDataException("这笔原操作已绑定本人另一份执行凭据，等待原件。");
            record = new Evidence { Save = order.Save, Player = order.Player, Intent = order.Intent, Order = order.Signature,
                Site = AtomicFileStore.Key(Guid.NewGuid().ToString("N")) };
            Store(target, record);
        }
        if (record.Save != order.Save || record.Player != order.Player || record.Intent != order.Intent || record.Order != order.Signature ||
            record.Site.Length != 64 || assigned.Length != 0 && record.Site != assigned)
            throw new InvalidDataException("原生本源执行凭据的身份与主机原单不同。");
        return new OriginWriteJournal(target, record);
    }
    private OriginWriteJournal(string path, Evidence entry) { this.path = path; this.entry = entry; }
    private static Evidence Decode(string path)
    {
        var json = JObject.Parse(AtomicFileStore.ReadUtf8(File.ReadAllBytes(path)));
        if ((int?)json["version"] != 1 || json["evidence"] is not JObject data || (string?)json["digest"] != OpeningOrder.Hash(data))
            throw new InvalidDataException("本源原生执行见证损坏。");
        return data.ToObject<Evidence>() ?? throw new InvalidDataException("缺少本源执行见证。");
    }
    private static void Store(string path, Evidence entry)
    {
        var data = JObject.FromObject(entry);
        var envelope = new JObject { ["version"] = 1, ["evidence"] = data, ["digest"] = OpeningOrder.Hash(data) };
        AtomicFileStore.Write(path, AtomicFileStore.Utf8(envelope.ToString(Formatting.None)));
    }
    private void Save()
    {
        using var gate = new FileStream(path + ".lock", FileMode.Open, FileAccess.Write, FileShare.None);
        var previous = Decode(path);
        if (previous.Site != entry.Site || previous.Revision != entry.Revision)
            throw new IOException("本源执行凭据已被另一进程推进。");
        entry.Revision = checked(previous.Revision + 1);
        Store(path, entry);
    }
    private static OpeningNativeRole.Steps Copy(OpeningNativeRole.Steps state) => JObject.FromObject(state).ToObject<OpeningNativeRole.Steps>()!;
    internal void Apply(RoleTable role, OpeningOrder order, OpeningNativeRole.Steps state, string name, int delta)
    {
        if (!Available || entry.Phase != "Armed") throw new InvalidOperationException("原通知观察器未就绪，或原通知已经开始。");
        entry.Before = Copy(state); entry.Attribute = name; entry.OriginalMarkers = role.ExtraordinaryBlessings.ToArray();
        entry.Phase = "Entered"; Save();
        var parent = (active, writing, producing); active = this; writing = role; producing = order;
        try
        {
            role.UseVarsChanges(name, delta);
            if (entry.Phase != "Notified") throw new InvalidDataException("原本源没有产生可归属的 VarsMap 通知。");
        }
        finally { (active, writing, producing) = parent; }
    }
    private static void BeforeNotification(RoleTable __instance, string __0)
    {
        var journal = active;
        if (__0 != "VarsMap" || !ReferenceEquals(writing, __instance) || journal?.entry.Phase != "Entered") return;
        var record = journal.entry;
        record.Value = __instance.VarsMap[record.Attribute]; record.SpecialCount = __instance.SpecialCount;
        record.Primary = OpeningNativeRole.Actual(__instance, producing!);
        record.Phase = "Notified"; journal.Save(); // Persist before the original listener can commit its own asset.
    }
    internal void Returned(RoleTable role, OpeningNativeRole.Steps state)
    {
        entry.Returned = Copy(state); entry.ReturnedMarkers = role.ExtraordinaryBlessings.ToArray();
        entry.Phase = "Returned"; Save();
    }
    internal void RecordChild(RoleTable role, OpeningNativeRole.Steps state)
    {
        if (entry.Phase != "Returned" || entry.Before?.Step != state.Step) return;
        Returned(role, state);
    }
    internal bool StartChild(string definition)
    {
        if (entry.Phase != "Returned" || entry.Returned == null || !entry.Returned.Waiting.Contains(definition)) return false;
        if (!entry.Deliveries.Add(definition)) return false;
        Save(); return true;
    }
    private static bool BeforeDelayedDelivery(object __instance) => callbackRole?.GetValue(__instance) is not RoleTable role ||
        callbackDefinition?.GetValue(__instance) is not string definition || NativeModes.MayDeliverOriginalThreshold(role, definition);

    internal Result<Unit> Restore(RoleTable role, OpeningOrder order)
    {
        if (entry.Phase == "Armed") return AdventureModeService.Ok();
        var prior = entry.Before ?? throw new InvalidDataException("原通知缺少施加前见证。");
        var current = OpeningNativeRole.Read(role, order);
        if (current != null && current.Step > prior.Step) return AdventureModeService.Ok();
        string actual = OpeningNativeRole.Actual(role, order);
        if (entry.Primary.Length != 0 && actual == prior.Last && role.VarsMap[entry.Attribute] == prior.OriginStart)
        {
            // Only the plain game data is repaired. Dispatching VarsCheck or CollectionChanged again would repeat third-party effects.
            int oldCount = role.SpecialCount;
            role.VarsMap[entry.Attribute] = entry.Value; role.SpecialCount = entry.SpecialCount;
            actual = OpeningNativeRole.Actual(role, order);
            if (actual != entry.Primary && actual != entry.Returned?.Witness)
            {
                role.VarsMap[entry.Attribute] = prior.OriginStart; role.SpecialCount = oldCount;
                return Gap("当前身体不能安全还原原通知前已发生的其他副作用。");
            }
            OpeningNativeRole.Write(role, prior);
        }
        if (entry.Returned != null && actual == entry.Primary && actual != entry.Returned.Witness &&
            role.ExtraordinaryBlessings.SequenceEqual(entry.OriginalMarkers) &&
            entry.ReturnedMarkers.Take(entry.OriginalMarkers.Length).SequenceEqual(entry.OriginalMarkers) &&
            MarkerItems?.GetValue(role.ExtraordinaryBlessings) is IList<string> physical)
        {
            int original = physical.Count;
            foreach (string marker in entry.ReturnedMarkers.Skip(original)) physical.Add(marker);
            actual = OpeningNativeRole.Actual(role, order);
            if (actual != entry.Returned.Witness)
            {
                while (physical.Count > original) physical.RemoveAt(physical.Count - 1);
                return Gap("阈值原件或监听结果与已返回的本源回执不符。");
            }
        }
        if (entry.Returned != null && actual == entry.Returned.Witness)
        {
            OpeningNativeRole.Write(role, entry.Returned); return AdventureModeService.Ok();
        }
        return Gap("原本源通知已经开始，等待本人返回见证及与其一致的身体；保留本次实值。");
    }
    private static Result<Unit> Gap(string message) => AdventureModeService.No(CoreErrorCode.NeedsReconciliation, message);
}
