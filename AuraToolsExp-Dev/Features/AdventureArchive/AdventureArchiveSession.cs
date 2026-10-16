using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Diagnostics;

namespace AuraToolsExp.Dll.Features.AdventureArchive;

// One local perspective owns one running interval. UTC is only for the timeline;
// elapsed time uses a monotonic clock, including pause menus and Time.timeScale=0.
internal sealed class AdventureArchiveSession
{
    private readonly AdventureArchiveDatabase database;
    private readonly Func<long> milliseconds;
    private readonly Func<DateTime> utcNow;
    private long startedAt;
    private long accumulated;
    private long nextCheckpoint;
    private bool ticking;

    internal AdventureArchiveSession(AdventureArchiveDatabase database,
        Func<long>? milliseconds = null, Func<DateTime>? utcNow = null)
    {
        this.database = database;
        this.milliseconds = milliseconds ?? (() => (long)(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency));
        this.utcNow = utcNow ?? (() => DateTime.UtcNow);
        database.RecoverOpenSessions();
    }

    internal string AdventureId { get; private set; } = "";
    internal string SaveKey { get; private set; } = "";
    internal string NetworkAdventureId { get; private set; } = "";
    internal long Generation { get; private set; }
    internal bool Active => AdventureId.Length > 0;
    internal long ElapsedMilliseconds => accumulated + (ticking ? Math.Max(0, milliseconds() - startedAt) : 0);

    internal bool Start(AdventureArchiveRecord record)
    {
        var existing = record.NetworkAdventureId.Length == 0 ? ""
            : database.FindForNetworkAdventure(record.NetworkAdventureId, record.PerspectivePlayerId);
        if (existing.Length == 0 && record.SaveKey.Length > 0)
            existing = database.FindForSave(record.SaveKey, record.PerspectivePlayerId);
        record.AdventureId = existing.Length > 0 ? existing : Guid.NewGuid().ToString("N");
        if (record.AdventureId == AdventureId) return false;
        Suspend(TextCatalog.Text("切换冒险"));
        var previous = existing.Length == 0 ? null : database.Load(existing)?.Record;
        if (previous?.Status == "complete") return false;
        if (record.NetworkAdventureId.Length == 0 && previous?.NetworkAdventureId.Length > 0)
        {
            record.NetworkAdventureId = previous.NetworkAdventureId;
            record.AssociationState = "Ready";
        }
        record.StartedUtc = utcNow().ToString("O");
        database.Begin(record);
        database.Resume(record.AdventureId, utcNow().ToString("O"), previous != null,
            record.DurationState == AdventureArchiveSchema.PartialDuration);
        AdventureId = record.AdventureId;
        SaveKey = record.SaveKey;
        NetworkAdventureId = record.NetworkAdventureId;
        accumulated = previous?.ElapsedMilliseconds ?? 0;
        startedAt = milliseconds();
        nextCheckpoint = startedAt + 10000;
        ticking = true;
        Generation++;
        return true;
    }

    internal void Checkpoint(bool force = false)
    {
        if (!Active || !force && milliseconds() < nextCheckpoint) return;
        database.Checkpoint(AdventureId, ElapsedMilliseconds, utcNow().ToString("O"));
        nextCheckpoint = milliseconds() + 10000;
    }

    internal void Suspend(string reason)
    {
        if (!Active) return;
        Freeze();
        database.Suspend(AdventureId, accumulated, utcNow().ToString("O"), reason);
        Clear();
    }

    internal void Complete(string result, string source)
    {
        if (!Active) return;
        Freeze();
        database.Complete(AdventureId, result, utcNow().ToString("O"), accumulated, source);
        Clear();
    }

    internal void BindNetwork(string networkId, string playerId)
    {
        if (!Active) return;
        Checkpoint(force: true);
        var bound = database.BindPendingAdventure(AdventureId, networkId, playerId);
        NetworkAdventureId = networkId;
        if (bound == AdventureId) return;
        AdventureId = bound;
        accumulated = database.Load(bound)!.Record.ElapsedMilliseconds;
        startedAt = milliseconds();
        Generation++;
    }

    internal bool Matches(long generation, string adventureId)
        => Active && Generation == generation && AdventureId == adventureId;

    private void Freeze()
    {
        accumulated = ElapsedMilliseconds;
        ticking = false;
    }

    private void Clear()
    {
        AdventureId = "";
        SaveKey = "";
        NetworkAdventureId = "";
        ticking = false;
        Generation++;
    }
}

internal static class AdventureArchiveDisplay
{
    internal static string Result(string result)
    {
        switch (result.ToLowerInvariant())
        {
            case "win": case "victory": return TextCatalog.Text("胜利");
            case "loss": case "lose": case "defeat": return TextCatalog.Text("失败");
            case "abandoned": return TextCatalog.Text("丢弃");
            default: return TextCatalog.Text("已结束");
        }
    }

    internal static string Status(AdventureArchiveRecord record)
    {
        switch (record.Status)
        {
            case "complete": return Result(record.Result);
            case "paused": return TextCatalog.Text("暂存");
            case "interrupted": return TextCatalog.Text("历史记录未完整结束");
            case "in-progress": return TextCatalog.Text("进行中");
            default: return TextCatalog.Text("状态未知");
        }
    }

    internal static string Duration(AdventureArchiveRecord record, long? liveMilliseconds = null)
    {
        if (record.DurationState == AdventureArchiveSchema.UnknownDuration) return TextCatalog.Text("时长未知");
        var minutes = Math.Max(0, liveMilliseconds ?? record.ElapsedMilliseconds) / 60000;
        var value = minutes >= 60 ? TextCatalog.Text("{0}小时{1}分钟", minutes / 60, minutes % 60) : TextCatalog.Text("{0}分钟", minutes);
        return record.DurationState == AdventureArchiveSchema.PartialDuration ? TextCatalog.Text("已记录 {0}", value) : value;
    }
}
