using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Records;
using Aura.Core.Api.Settings;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    private ISettingsApi? personalSettings;
    private IDisposable? recordPreferences;
    private string enabledKey = "", detailKey = "", maxAdventuresKey = "", maxReplaysKey = "", preferencePlayer = "";
    private RecordDetailLevel preference = RecordDetailLevel.Detailed, detail = RecordDetailLevel.Detailed;
    private bool captureEnabled, preferenceKnown, captureChangeDue, captureApplied;
    private int retentionMaxAdventures = 200, retentionMaxReplays = 20;
    private bool retentionDirty = true;
    private string retentionPlayer = "";

    internal bool CaptureEnabled => captureEnabled;
    internal bool CaptureApplied => captureApplied;
    private bool Detailed => detail != RecordDetailLevel.Basic;
    private bool Complete => detail == RecordDetailLevel.Complete;
    internal RecordDetailLevel PreferredDetail => preference;
    internal RecordDetailLevel EffectiveDetail => detail;
    internal int RetentionMaxAdventures => retentionMaxAdventures;
    internal int RetentionMaxReplays => retentionMaxReplays;

    /// <summary>Declares the four personal capture controls. 冒险历程 follows Records.Detail; there is no separate journal switch.</summary>
    internal void ConfigurePersonalRecords(ISettingsApi settings)
    {
        string Register(string localId, string title, SettingValueKind kind, string defaultJson, decimal? minimum = null,
            decimal? maximum = null, IEnumerable<string>? choices = null)
        {
            var registered = settings.RegisterSetting(new SettingSpec(localId, title, kind, defaultJson, minimum: minimum,
                maximum: maximum, choices: choices));
            if (!registered.IsSuccess) throw new InvalidOperationException(registered.Error.Message);
            return registered.Value;
        }
        enabledKey = Register("Records.Enabled", "启用冒险记录", SettingValueKind.Boolean, "false");
        detailKey = Register("Records.Detail", "战斗记录级别（下一场生效）", SettingValueKind.Text, "\"详细\"",
            choices: new[] { "基础", "详细", "完整" });
        maxAdventuresKey = Register("Records.MaxAdventures", "保留冒险记录数", SettingValueKind.Integer, "200",
            minimum: 10, maximum: 2000);
        maxReplaysKey = Register("Records.MaxReplays", "保留完整战斗回放数", SettingValueKind.Integer, "20",
            minimum: 1, maximum: 500);
        personalSettings = settings;
    }

    private static RecordDetailLevel ParseDetail(string? value) => (value ?? "").Trim('"') switch
    {
        "基础" => RecordDetailLevel.Basic,
        "详细" => RecordDetailLevel.Detailed,
        "完整" => RecordDetailLevel.Complete,
        _ => RecordDetailLevel.Detailed
    };

    private void ObservePreferences()
    {
        if (personalSettings == null || !core.HasLocalPlayer) return;
        string current = core.LocalPlayer.Id;
        if (current == preferencePlayer && recordPreferences != null) return;
        recordPreferences?.Dispose(); recordPreferences = null;
        preferencePlayer = current; preference = RecordDetailLevel.Detailed; captureEnabled = false; preferenceKnown = false;
        retentionMaxAdventures = 200; retentionMaxReplays = 20;
        var observed = personalSettings.ObserveSettings(core.Runtime, ApplyPreferences);
        if (observed.IsSuccess) recordPreferences = observed.Value;
    }

    private void ApplyPreferences(IReadOnlyList<SettingSnapshot> rows)
    {
        try
        {
            if (!core.HasLocalPlayer || core.LocalPlayer.Id != preferencePlayer) return;
            bool enabled = false;
            var level = RecordDetailLevel.Detailed;
            int maxAdventures = 200, maxReplays = 20;
            foreach (var row in rows)
            {
                if (row.Key == enabledKey) enabled = row.EffectiveJson == "true";
                else if (row.Key == detailKey) level = ParseDetail(row.EffectiveJson);
                else if (row.Key == maxAdventuresKey &&
                    int.TryParse(row.EffectiveJson, NumberStyles.None, CultureInfo.InvariantCulture, out int adventures))
                    maxAdventures = Math.Max(10, Math.Min(2000, adventures));
                else if (row.Key == maxReplaysKey &&
                    int.TryParse(row.EffectiveJson, NumberStyles.None, CultureInfo.InvariantCulture, out int replays))
                    maxReplays = Math.Max(1, Math.Min(500, replays));
            }
            bool first = !preferenceKnown;
            preferenceKnown = true;
            preference = level;
            if (enabled != captureEnabled || first)
            {
                captureEnabled = enabled; captureChangeDue = true;
            }
            if (maxAdventures != retentionMaxAdventures || maxReplays != retentionMaxReplays || first)
            {
                retentionMaxAdventures = maxAdventures; retentionMaxReplays = maxReplays; retentionDirty = true;
            }
        }
        catch (Exception ex)
        {
            Diag.For(log, "records.preferences-unavailable")?.Write(("reason", ex.GetBaseException()));
        }
    }

    private RecordDetailLevel CurrentDetail()
    {
        ObservePreferences();
        return preference;
    }

    /// <summary>Applies the live capture switch and retention limits. Called once per host frame before capture work.</summary>
    private void SyncPreferences()
    {
        ObservePreferences();
        if (!preferenceKnown) return;
        if (captureChangeDue || captureEnabled != captureApplied)
        {
            captureChangeDue = false;
            bool next = captureEnabled;
            bool previous = captureApplied;
            captureApplied = next;
            if (next != previous) ApplyCaptureSwitch(next);
        }
        if (retentionDirty && core.HasLocalPlayer)
        {
            retentionPlayer = core.LocalPlayer.Id;
            retentionDirty = false;
            Safe(() => { var result = ApplyRetention(false); if (!result.IsSuccess) Diag.For(log, "records.retention-skipped")?.Write(("reason", result.Error.Message)); });
        }
    }
}
