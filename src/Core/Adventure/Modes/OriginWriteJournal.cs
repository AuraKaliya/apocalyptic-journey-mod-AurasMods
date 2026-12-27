using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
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
        public int[]? Limits;
        public string[]? Children;
        public string? Selected;
        public int[]? Origins;
    }

    private readonly string path;
    private readonly Evidence entry;
    private static FieldInfo? callbackRole, callbackDefinition;
    private static readonly PropertyInfo? MarkerItems = AccessTools.Property(typeof(Collection<string>), "Items");
    private static readonly PropertyInfo? BlessingItems = AccessTools.Property(typeof(Collection<DataConfig>), "Items");
    private static readonly ConditionalWeakTable<object,NativeModes.ExpeditionOpening> delayed = new();
    internal static bool Available { get; private set; }
    [ThreadStatic] private static OriginWriteJournal? active;
    [ThreadStatic] private static RoleTable? writing;
    [ThreadStatic] private static OpeningOrder? producing;
    internal string Site => entry.Site;
    internal bool HasCompletedScript=>entry.Phase=="Returned"&&entry.Returned is {Issued:true} returned&&
        !OpeningNativeRole.AwaitingChild(returned);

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
            patches.Patch(AccessTools.DeclaredMethod(typeof(RoleTable),"$Rougamo_TryAddBless",new[]{typeof(string)}),
                transpiler:new HarmonyMethod(typeof(OriginWriteJournal),nameof(TrackGrantDelay)));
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
        Enter(role,state,name);
        var parent = (active, writing, producing); active = this; writing = role; producing = order;
        try
        {
            role.UseVarsChanges(name, delta);
            if (entry.Phase != "Notified") throw new InvalidDataException("原本源没有产生可归属的 VarsMap 通知。");
        }
        finally { (active, writing, producing) = parent; }
    }
    internal void Enter(RoleTable role,OpeningNativeRole.Steps state,string name)
    {
        if(entry.Phase!="Armed")throw new InvalidOperationException("原通知已经开始。");
        entry.Before=Copy(state);entry.Attribute=name;entry.OriginalMarkers=role.ExtraordinaryBlessings.ToArray();
        entry.Phase="Entered";Save();
    }
    internal void EnterBlessing(RoleTable role,OpeningNativeRole.Steps state,string instance)
    {
        entry.Selected=instance;
        Enter(role,state,"");
    }
    private static void BeforeNotification(RoleTable __instance, string __0)
    {
        var journal = active;
        if (__0 != "VarsMap" || !ReferenceEquals(writing, __instance) || journal?.entry.Phase != "Entered") return;
        journal.ObserveNotification(__instance,producing!);
    }
    internal void ObserveNotification(RoleTable role,OpeningOrder order)
    {
        if(entry.Phase!="Entered"||entry.Order!=order.Signature||entry.Player!=role.Id)throw new InvalidDataException("本源通知与原单不符。");
        entry.Value=role.VarsMap[entry.Attribute];entry.SpecialCount=role.SpecialCount;
        if(entry.Attribute=="Wisdom")entry.Limits=new[]{role.CardTopCount,role.CardBottomCount,role.MaxAlCardCount};
        entry.Primary=OpeningNativeRole.Actual(role,order);
        entry.Phase="Notified";Save(); // Persist before the original listener can commit its own asset.
    }
    internal void Returned(RoleTable role, OpeningNativeRole.Steps state)
    {
        entry.Returned = Copy(state); entry.ReturnedMarkers = role.ExtraordinaryBlessings.ToArray();
        if(entry.Selected!=null)
        {
            entry.Origins=OpeningBaseline.Names.Select(name=>role.VarsMap[name]).ToArray();
            entry.Limits=new[]{role.CardTopCount,role.CardBottomCount,role.MaxAlCardCount};
            entry.SpecialCount=role.SpecialCount;
        }
        if(state.Children.Count>0||entry.Selected!=null)
            entry.Children=role.blessingConfigs.Where(item=>item.InstanceID==entry.Selected||state.Children.Values.Contains(item.InstanceID))
                .Select(item=>JsonConvert.SerializeObject(item,Formatting.None)).ToArray();
        entry.Phase = "Returned"; Save();
    }
    internal void RecordChild(RoleTable role, OpeningNativeRole.Steps state)
    {
        if(entry.Before?.Step!=state.Step||!state.Issued||
            entry.Phase!="Returned"&&!(entry.Phase=="Entered"&&entry.Selected!=null))return;
        Returned(role, state);
    }
    internal bool StartChild(string definition)
    {
        if (entry.Phase != "Returned" || entry.Returned == null || !entry.Returned.Waiting.Contains(definition)) return false;
        if (!entry.Deliveries.Add(definition)) return false;
        Save(); return true;
    }
    private static IEnumerable<CodeInstruction> TrackGrantDelay(IEnumerable<CodeInstruction> instructions)
    {
        var code=instructions.ToList();
        var callback=code.Single(i=>i.opcode==OpCodes.Ldftn&&i.operand is MethodInfo m&&m.Name=="<TryAddBless>b__0");
        code.InsertRange(code.IndexOf(callback),new[]{new CodeInstruction(OpCodes.Dup),
            new CodeInstruction(OpCodes.Call,AccessTools.DeclaredMethod(typeof(OriginWriteJournal),nameof(CaptureDelay)))});
        return code;
    }
    private static void CaptureDelay(object closure)
    {
        if(callbackRole?.GetValue(closure) is RoleTable role&&NativeModes.CurrentGrant(role) is {} grant)
            Track(closure,grant);
    }
    internal static void Track(object closure,NativeModes.ExpeditionOpening grant)=>delayed.Add(closure,grant);
    internal static bool AllowDelay(object closure,NativeModes.ExpeditionOpening? current,RoleTable role,string definition)
    {
        if(!delayed.TryGetValue(closure,out var issued))return NativeModes.MayDeliverOriginalThreshold(role,definition);
        // The original closure may outlive the scope or be called again after the cursor advanced.
        return ReferenceEquals(current,issued)&&ReferenceEquals(issued.Role,role)&&issued.MayDeliver(definition);
    }
    private static bool BeforeDelayedDelivery(object __instance) => callbackRole?.GetValue(__instance) is not RoleTable role ||
        callbackDefinition?.GetValue(__instance) is not string definition || AllowDelay(__instance,NativeModes.CurrentGrant(role),role,definition);

    internal Result<Unit> Restore(RoleTable role, OpeningOrder order)
    {
        if (entry.Phase == "Armed") return AdventureModeService.Ok();
        var prior = entry.Before ?? throw new InvalidDataException("原通知缺少施加前见证。");
        var current = OpeningNativeRole.Read(role, order);
        if (current != null && current.Step > prior.Step) return AdventureModeService.Ok();
        string Actual()
        {
            string digest = OpeningNativeRole.Actual(role, order, expected:entry.Returned?.Witness);
            if (digest == entry.Returned?.Witness || digest == prior.Last || digest == entry.Primary) return digest;
            if (entry.Primary.Length!=0 && OpeningNativeRole.Actual(role,order,expected:entry.Primary)==entry.Primary) return entry.Primary;
            return OpeningNativeRole.Actual(role,order,expected:prior.Last);
        }
        string actual = Actual();
        if (entry.Primary.Length != 0 && actual == prior.Last && role.VarsMap[entry.Attribute] == prior.OriginStart)
        {
            // Only the plain game data is repaired. Dispatching VarsCheck or CollectionChanged again would repeat third-party effects.
            int oldCount = role.SpecialCount;
            var limits=(role.CardTopCount,role.CardBottomCount,role.MaxAlCardCount);
            if(entry.Attribute=="Wisdom"&&entry.Limits is {Length:3} saved)
                (role.CardTopCount,role.CardBottomCount,role.MaxAlCardCount)=(saved[0],saved[1],saved[2]);
            role.VarsMap[entry.Attribute] = entry.Value; role.SpecialCount = entry.SpecialCount;
            actual = Actual();
            if (actual != entry.Primary && actual != entry.Returned?.Witness)
            {
                role.VarsMap[entry.Attribute] = prior.OriginStart; role.SpecialCount = oldCount;
                (role.CardTopCount,role.CardBottomCount,role.MaxAlCardCount)=limits;
                return Gap("当前身体不能安全还原原通知前已发生的其他副作用。");
            }
            OpeningNativeRole.Write(role, prior);
        }
        if (entry.Returned != null && actual != entry.Returned.Witness &&
            (actual==entry.Primary||entry.Selected!=null&&actual==prior.Last||role.ExtraordinaryBlessings.SequenceEqual(entry.ReturnedMarkers)) &&
            entry.ReturnedMarkers.Take(role.ExtraordinaryBlessings.Count).SequenceEqual(role.ExtraordinaryBlessings) &&
            MarkerItems?.GetValue(role.ExtraordinaryBlessings) is IList<string> physical &&
            BlessingItems?.GetValue(role.blessingConfigs) is IList<DataConfig> blessings)
        {
            int original=physical.Count,held=blessings.Count;
            var origins=OpeningBaseline.Names.Select(n=>role.VarsMap[n]).ToArray();
            var originalLimits=(role.CardTopCount,role.CardBottomCount,role.MaxAlCardCount,role.SpecialCount);
            bool restored=false;
            try
            {
                if(entry.Selected!=null&&actual==prior.Last&&entry.Origins is {Length:4} values&&entry.Limits is {Length:3} limits)
                {
                    for(int i=0;i<values.Length;i++)role.VarsMap[OpeningBaseline.Names[i]]=values[i];
                    (role.CardTopCount,role.CardBottomCount,role.MaxAlCardCount,role.SpecialCount)=(limits[0],limits[1],limits[2],entry.SpecialCount);
                }
                foreach (string marker in entry.ReturnedMarkers.Skip(original)) physical.Add(marker);
                // Restore only completed physical children. Inserting through Items avoids a
                // second CollectionChanged and OwnScript. Require the entire returned role digest.
                foreach(string text in entry.Children??Array.Empty<string>())
                {
                    var item=JsonConvert.DeserializeObject<DataConfig>(text);
                    if(item?.data==null||!(entry.Returned.Children.TryGetValue(item.data["Id"],out var id)&&id==item.InstanceID||
                        entry.Selected==item.InstanceID&&order.Blessings.Any(b=>b.Instance==item.InstanceID&&b.Definition==item.data["Id"])))
                        return Gap("原阈值祝福的身份无法恢复。");
                    if(!blessings.Any(b=>b.InstanceID==item.InstanceID))blessings.Add(item);
                }
                actual=Actual();
                if(actual!=entry.Returned.Witness)return Gap("阈值原件或监听结果与已返回的本源回执不符。");
                restored=true;
            }
            finally
            {
                if(!restored)
                {
                    if(entry.Selected!=null)
                    {
                        for(int i=0;i<origins.Length;i++)role.VarsMap[OpeningBaseline.Names[i]]=origins[i];
                        (role.CardTopCount,role.CardBottomCount,role.MaxAlCardCount,role.SpecialCount)=originalLimits;
                    }
                    while(physical.Count>original)physical.RemoveAt(physical.Count-1);
                    while(blessings.Count>held)blessings.RemoveAt(blessings.Count-1);
                }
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
