using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using AuraToolsExp.Dll.Features.DamageMeter.Storage;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.Dll.Features.AdventureArchive;

internal sealed partial class AdventureArchiveDatabase
{
    internal string FindForSave(string saveKey, string playerId)
    {
        if (string.IsNullOrWhiteSpace(saveKey)) return "";
        lock (gate)
        {
            EnsureInitialized();
            using var connection = Open();
            using var query = connection.Prepare("SELECT adventure_id FROM adventure_archives WHERE save_key=? AND perspective_player_id=? ORDER BY started_utc LIMIT 1;");
            query.Bind(1, saveKey);
            query.Bind(2, playerId);
            return query.Read() ? query.Text(0) : "";
        }
    }

    internal IReadOnlyList<string> FindForDeletedSave(string saveKey, string networkId)
    {
        lock (gate)
        {
            EnsureInitialized();
            using var connection = Open();
            using var query = connection.Prepare("SELECT adventure_id FROM adventure_archives WHERE status<>'complete' AND ((?<>'' AND save_key=?) OR (?<>'' AND (network_adventure_id=? OR (association_state='Legacy' AND adventure_id=?))));");
            query.Bind(1, saveKey); query.Bind(2, saveKey);
            query.Bind(3, networkId); query.Bind(4, networkId); query.Bind(5, networkId);
            var ids = new List<string>();
            while (query.Read()) ids.Add(query.Text(0));
            return ids;
        }
    }

    internal void Resume(string adventureId, string utc, bool resumed, bool partial)
    {
        WriteTransition(adventureId, connection =>
        {
            using var update = connection.Prepare("UPDATE adventure_archives SET status='in-progress', last_observed_utc=?, duration_state=CASE WHEN duration_state='unknown' OR ?=1 THEN 'partial' ELSE duration_state END WHERE adventure_id=?;");
            update.Bind(1, utc); update.Bind(2, partial ? 1 : 0); update.Bind(3, adventureId); update.Execute();
            if (resumed) InsertLifecycleEvent(connection, adventureId, utc, "adventure-resume", TextCatalog.Text("继续冒险"), TextCatalog.Text("继续累计游玩时间"), "", "");
        });
    }

    internal void Checkpoint(string adventureId, long elapsed, string utc)
    {
        lock (gate)
        {
            EnsureInitialized();
            using var connection = Open();
            using var update = connection.Prepare("UPDATE adventure_archives SET elapsed_ms=MAX(elapsed_ms,?), last_observed_utc=? WHERE adventure_id=? AND status='in-progress';");
            update.Bind(1, Math.Max(0, elapsed)); update.Bind(2, utc); update.Bind(3, adventureId); update.Execute();
        }
    }

    internal void Suspend(string adventureId, long elapsed, string utc, string reason)
    {
        WriteTransition(adventureId, connection =>
        {
            using var update = connection.Prepare("UPDATE adventure_archives SET status='paused', elapsed_ms=MAX(elapsed_ms,?), last_observed_utc=? WHERE adventure_id=? AND status='in-progress';");
            update.Bind(1, Math.Max(0, elapsed)); update.Bind(2, utc); update.Bind(3, adventureId); update.Execute();
            if (connection.Changes > 0)
                InsertLifecycleEvent(connection, adventureId, utc, "adventure-pause", TextCatalog.Text("冒险暂存"), reason, "", "");
        });
    }

    internal void Complete(string adventureId, string result, string? endedUtc = null, long elapsed = 0, string source = "settlement")
    {
        if (string.IsNullOrWhiteSpace(adventureId)) return;
        var utc = endedUtc ?? DateTime.UtcNow.ToString("O");
        result = string.IsNullOrWhiteSpace(result) ? "Ended" : result.Trim();
        WriteTransition(adventureId, connection =>
        {
            using var update = connection.Prepare("UPDATE adventure_archives SET ended_utc=?, status='complete', result=?, elapsed_ms=MAX(elapsed_ms,?), last_observed_utc=? WHERE adventure_id=?;");
            update.Bind(1, utc); update.Bind(2, result); update.Bind(3, Math.Max(0, elapsed)); update.Bind(4, utc); update.Bind(5, adventureId); update.Execute();
            InsertLifecycleEvent(connection, adventureId, utc, "adventure-end", TextCatalog.Text("冒险结束"), AdventureArchiveDisplay.Result(result), result, source);
        });
    }

    // Only durable intervals survive a process restart. Never infer play time from
    // UTC gaps, nor infer abandonment without a matching save-deletion witness.
    internal void RecoverOpenSessions()
    {
        lock (gate)
        {
            EnsureInitialized();
            using var connection = Open();
            connection.Execute("UPDATE adventure_archives SET status='paused', duration_state=CASE WHEN duration_state='recorded' THEN 'partial' ELSE duration_state END WHERE status='in-progress';");
        }
    }

    private void WriteTransition(string adventureId, Action<WinSqliteConnection> write)
    {
        lock (gate)
        {
            EnsureInitialized();
            using var connection = Open();
            connection.Execute("BEGIN IMMEDIATE;");
            try
            {
                if (!IsComplete(connection, adventureId)) write(connection);
                connection.Execute("COMMIT;");
            }
            catch { TryRollback(connection); throw; }
        }
    }

    private static bool IsComplete(WinSqliteConnection connection, string adventureId)
    {
        using var query = connection.Prepare("SELECT status FROM adventure_archives WHERE adventure_id=?;");
        query.Bind(1, adventureId);
        return !query.Read() || query.Text(0) == "complete";
    }

    private static void InsertLifecycleEvent(WinSqliteConnection connection, string adventureId, string utc,
        string kind, string title, string detail, string result, string source)
    {
        using var insert = connection.Prepare("INSERT INTO adventure_archive_events(adventure_id,sequence,occurred_utc,kind,title,detail,payload_json,dedupe_key) VALUES(?,?,?,?,?,?,?,?);");
        insert.Bind(1, adventureId); insert.Bind(2, NextSequence(connection, "adventure_archive_events", adventureId));
        insert.Bind(3, utc); insert.Bind(4, kind); insert.Bind(5, title); insert.Bind(6, detail);
        insert.Bind(7, new JObject { ["schemaVersion"] = AdventureArchiveSchema.CurrentVersion, ["result"] = result, ["source"] = source }.ToString(Newtonsoft.Json.Formatting.None));
        insert.Bind(8, kind == "adventure-end" ? kind : ""); insert.Execute();
        UpdateCounts(connection, adventureId);
    }

    private static void MigrateLifecycleRows(WinSqliteConnection connection)
    {
        connection.Execute("BEGIN IMMEDIATE;");
        try
        {
            connection.Execute("UPDATE adventure_archives SET status=CASE WHEN status='in-progress' THEN 'interrupted' ELSE status END, duration_state='unknown', last_observed_utc=MAX(started_utc,ended_utc,COALESCE((SELECT MAX(occurred_utc) FROM adventure_archive_events e WHERE e.adventure_id=adventure_archives.adventure_id),''),COALESCE((SELECT MAX(occurred_utc) FROM adventure_archive_snapshots s WHERE s.adventure_id=adventure_archives.adventure_id),'')), schema_version=4 WHERE schema_version<4;");
            connection.Execute("COMMIT;");
        }
        catch { TryRollback(connection); throw; }
    }
}
