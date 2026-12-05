using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Settings;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Hosting.Modules;

internal sealed partial class RuntimeDiagnostics
{
    private enum Severity { Debug, Info, Warning, Error }
    private sealed class JournalOptions
    {
        internal bool Enabled = true, Performance, Unity, Commands;
        internal Severity Minimum = Severity.Info;
        internal string Name = "AuraTools-{date}.log", Stack = "ErrorsOnly", Owner = "", PrivateFile = "";
        internal int Capacity = 1024, Interval = 1000, Retained = 10;
        internal readonly HashSet<string> Types = new(StringComparer.OrdinalIgnoreCase);
        internal readonly HashSet<string> Include = new(StringComparer.OrdinalIgnoreCase), Exclude = new(StringComparer.OrdinalIgnoreCase);
    }
    private JournalOptions options = new JournalOptions();
    private SessionAccess? diagnosticOwner;
    private ISettingsApi? diagnosticSettings;
    private IDisposable? preferenceWatch;
    private readonly Dictionary<string,string> preferenceKeys = new(StringComparer.Ordinal);
    internal void ConfigurePreferences(SessionAccess access, ISettingsApi settings)
    {
        diagnosticOwner = access; diagnosticSettings = settings;
        void Add(string id, string title, SettingValueKind kind, object value, int? min = null, int? max = null, string[]? choices = null)
        {
            var r = settings.RegisterSetting(new SettingSpec("Diagnostics." + id, title, kind, JsonConvert.SerializeObject(value),
                minimum:min, maximum:max, choices:choices));
            if (!r.IsSuccess) throw new InvalidOperationException(r.Error.Message);
            preferenceKeys[id] = r.Value;
        }
        void Toggle(string key, string label, bool value) => Add(key, label, SettingValueKind.Boolean, value);
        Add("Minimum", "文件日志最低级别", SettingValueKind.Text, "Info", choices: Enum.GetNames(typeof(Severity)));
        Toggle("Enabled", "写入本机日志文件", true);
        Toggle("Performance", "记录日志写盘耗时", false);
        Toggle("Unity", "记录游戏引擎日志", false); Toggle("Commands", "记录游戏指令日志", false);
        foreach (string type in new[] { "Log", "Warning", "Error", "Exception", "Assert" })
            Toggle("Unity" + type, "引擎日志类型 " + type, type != "Log");
        Add("Stack", "文件日志调用栈", SettingValueKind.Text, "ErrorsOnly", choices: new[] { "Off", "ErrorsOnly", "All" });
        Add("IncludeCommands", "只记录这些指令标签（逗号分隔）", SettingValueKind.Text, "");
        Add("ExcludeCommands", "排除这些指令标签（逗号分隔）", SettingValueKind.Text, "");
        Add("FileName", "本机日志文件名", SettingValueKind.Text, "AuraTools-{date}.log");
        Add("Capacity", "文件日志队列容量", SettingValueKind.Integer, 1024, 128, 65536);
        Add("Interval", "写盘间隔（毫秒）", SettingValueKind.Integer, 1000, 100, 10000);
        Add("Retained", "保留本人日志文件数", SettingValueKind.Integer, 10, 1, 50);
        ObservePreferences();
    }
    private string observedPlayer = "";
    internal void ReleasePreviousPlayer()
    {
        string current = diagnosticOwner?.HasLocalPlayer == true ? diagnosticOwner.LocalPlayer.Id : "";
        if (observedPlayer == current) return;
        preferenceWatch?.Dispose(); preferenceWatch = null;
        observedPlayer = current;
        lock (gate) { options = new JournalOptions(); due = DateTime.MinValue; }
    }
    internal void ObservePreferences()
    {
        ReleasePreviousPlayer();
        if (preferenceWatch != null || diagnosticOwner == null || diagnosticSettings == null || !diagnosticOwner.HasLocalPlayer) return;
        var result = diagnosticSettings.ObserveSettings(diagnosticOwner.Runtime, AdoptPreferences);
        if (result.IsSuccess) preferenceWatch = result.Value;
    }
    private void AdoptPreferences(IReadOnlyList<SettingSnapshot> settings)
    {
        var map = settings.ToDictionary(s => s.Key, StringComparer.Ordinal);
        T Read<T>(string key, T fallback)
        {
            if (!map.TryGetValue(preferenceKeys[key], out var s) || s.EffectiveJson == null) return fallback;
            try { return JToken.Parse(s.EffectiveJson).ToObject<T>()!; }
            catch (JsonException) { return fallback; }
        }
        var next = new JournalOptions
        {
            Enabled = Read("Enabled", true), Performance = Read("Performance", false), Unity = Read("Unity", false), Commands = Read("Commands", false),
            Minimum = Enum.TryParse(Read("Minimum", "Info"), true, out Severity level) ? level : Severity.Info,
            Stack = Read("Stack", "ErrorsOnly"), Capacity = Read("Capacity", 1024), Interval = Read("Interval", 1000),
            Retained = Read("Retained", 10), Name = Read("FileName", "AuraTools-{date}.log"),
            Owner = diagnosticOwner?.HasLocalPlayer == true ? diagnosticOwner.LocalPlayer.Id : ""
        };
        foreach (string type in new[] { "Log", "Warning", "Error", "Exception", "Assert" }) if (Read("Unity" + type, type != "Log")) next.Types.Add(type);
        static IEnumerable<string> Tags(string raw) => raw.Split(new[] { ',', '，', '|' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0);
        next.Include.UnionWith(Tags(Read("IncludeCommands", ""))); next.Exclude.UnionWith(Tags(Read("ExcludeCommands", "")));
        string error = "";
        if (next.Owner.Length != 0)
        {
            try { next.PrivateFile = DetailFile(next); }
            catch (Exception ex) when (ex is System.IO.InvalidDataException or System.IO.IOException or ArgumentException or UnauthorizedAccessException)
            {
                error = ex.GetBaseException().Message;
                next.Name = "AuraTools-{date}.log";
                try { next.PrivateFile = DetailFile(next); }
                catch (Exception fallback) when (fallback is System.IO.InvalidDataException or System.IO.IOException or ArgumentException or UnauthorizedAccessException)
                { error += " " + fallback.GetBaseException().Message; }
            }
        }
        lock (gate) { options = next; due = DateTime.MinValue; TrimQueue(); preferenceIssue = error; }
    }
    private static Severity EventLevel(string name, string level, bool reason)
    {
        if (Enum.TryParse(level, true, out Severity typed) && Enum.IsDefined(typeof(Severity), typed)) return typed;
        if (name.IndexOf("failed", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("exception", StringComparison.OrdinalIgnoreCase) >= 0) return Severity.Error;
        if (reason || new[] { "denied", "rejected", "unavailable", "conflict", "gap" }.Any(p => name.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0)) return Severity.Warning;
        return name.StartsWith("trace.", StringComparison.Ordinal) || name.StartsWith("debug.", StringComparison.Ordinal) ? Severity.Debug : Severity.Info;
    }
}
