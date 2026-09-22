using AuraToolsExp.Dll.Features.AdventureArchive;
using AuraToolsExp.Dll.Features.DamageMeter.Storage;

internal static partial class AuraToolsTestSuite
{
    public static void TestAdventureArchiveLifecycle()
    {
        var root = Path.Combine(Path.GetTempPath(), "AuraArchiveLifecycle-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "records.sqlite3");
            var db = new AdventureArchiveDatabase(path);
            long clock = 0;
            var utc = new DateTime(2026, 9, 22, 0, 0, 0, DateTimeKind.Utc);
            var session = new AdventureArchiveSession(db, () => clock, () => utc);
            AdventureArchiveRecord New(string save, string mode = "Normal") => new()
            {
                SaveKey = save, ModeId = mode, PerspectivePlayerId = "local",
                AssociationState = "Pending", RoleName = "测试角色"
            };
            Assert(db.List(10).Count == 0, "preparation without a committed session creates no archive");
            Assert(session.Start(New("save-a")), "committed adventure starts recording");
            var first = session.AdventureId;
            var generation = session.Generation;
            Assert(!session.Start(New("save-a")) && db.List(10).Count == 1,
                "repeated role commits reuse the same archive and timer");
            clock += 120000;
            utc = utc.AddDays(16);
            session.Checkpoint();
            Assert(db.Load(first)!.Record.ElapsedMilliseconds == 120000
                   && AdventureArchiveDisplay.Duration(db.Load(first)!.Record) == "2分钟",
                "elapsed recording includes menu/thinking time and ignores wall-clock jumps");
            session.Suspend("返回主菜单");
            Assert(!session.Matches(generation, first) && db.Load(first)!.Record.Status == "paused",
                "leaving the adventure invalidates queued callbacks and freezes a resumable archive");
            clock += 86400000;
            utc = utc.AddDays(1);
            Assert(session.Start(New("save-a")) && session.AdventureId == first,
                "continuing a save reuses its durable archive");
            clock += 60000;
            session.Suspend("切换模式");
            Assert(db.Load(first)!.Record.ElapsedMilliseconds == 180000,
                "offline and main-menu intervals do not contribute to elapsed play time");

            session.Start(New("save-b", "Sublimation"));
            var second = session.AdventureId;
            var selected = db.FindForDeletedSave("save-a", "");
            Assert(selected.SequenceEqual(new[] { first }), "save replacement targets only the overwritten save");
            foreach (var id in selected) db.Complete(id, "Abandoned", utc.ToString("O"), source: "save-deleted");
            Assert(AdventureArchiveDisplay.Status(db.Load(first)!.Record) == "丢弃"
                   && db.Load(first)!.Record.ElapsedMilliseconds == 180000
                   && session.AdventureId == second && db.Load(second)!.Record.Status == "in-progress",
                "abandonment preserves recorded time and does not terminate another mode");
            var ended = db.Load(first)!.Record.EndedUtc;
            db.Complete(first, "Win", utc.AddDays(1).ToString("O"), 999999);
            db.Begin(new AdventureArchiveRecord { AdventureId = first, RoleName = "错误角色" });
            db.AppendEvent(first, new AdventureArchiveEvent { Kind = "late" });
            db.AppendSnapshot(first, new AdventureArchiveSnapshot());
            Assert(db.Load(first)!.Record.Result == "Abandoned" && db.Load(first)!.Record.EndedUtc == ended
                   && db.Load(first)!.Record.RoleName == "测试角色"
                   && db.Load(first)!.Events.Count(e => e.Kind == "adventure-end") == 1
                   && !db.Load(first)!.Events.Any(e => e.Kind == "late") && db.Load(first)!.Snapshots.Count == 0,
                "terminal archives resist duplicate completion, metadata rewrites and delayed captures");

            clock += 15000;
            session.Checkpoint();
            clock += 3000; // A crash loses only the uncommitted tail.
            var restarted = new AdventureArchiveSession(new AdventureArchiveDatabase(path), () => clock, () => utc);
            Assert(db.Load(second)!.Record.Status == "paused" && db.Load(second)!.Record.ElapsedMilliseconds == 15000
                   && db.Load(second)!.Record.DurationState == AdventureArchiveSchema.PartialDuration,
                "startup recovery retains the durable clock and marks the unobserved crash tail");
            clock += 86400000;
            restarted.Start(New("save-b", "Sublimation"));
            clock += 45000;
            restarted.Complete("Loss", "settlement");
            Assert(db.Load(second)!.Record.ElapsedMilliseconds == 60000
                   && AdventureArchiveDisplay.Status(db.Load(second)!.Record) == "失败"
                   && AdventureArchiveDisplay.Duration(db.Load(second)!.Record) == "已记录 1分钟",
                "resumed crash recovery preserves partial duration quality through final settlement");
            Assert(!restarted.Start(New("save-b", "Sublimation")) && !restarted.Active,
                "a finalized saved adventure cannot be reopened by a late role callback");

            restarted.Start(New("save-c"));
            var third = restarted.AdventureId;
            var networkId = Guid.NewGuid().ToString("N");
            restarted.BindNetwork(networkId, "local");
            restarted.Suspend("暂停记录");
            var lateResume = New("save-c");
            lateResume.DurationState = AdventureArchiveSchema.PartialDuration;
            restarted.Start(lateResume);
            Assert(restarted.AdventureId == third && restarted.NetworkAdventureId == networkId
                   && db.Load(third)!.Record.AssociationState == "Ready"
                   && db.Load(third)!.Record.DurationState == AdventureArchiveSchema.PartialDuration,
                "resuming before network synchronization retains known identity and marks disabled capture gaps");
            restarted.Suspend("测试结束");

            var reconnectNetwork = Guid.NewGuid().ToString("N");
            db.Begin(new AdventureArchiveRecord
            {
                AdventureId = "previous-unkeyed", NetworkAdventureId = reconnectNetwork,
                AssociationState = "Ready", PerspectivePlayerId = "local"
            });
            db.Suspend("previous-unkeyed", 70000, utc.ToString("O"), "离开房间");
            restarted.Start(New("reconnected-save"));
            var pendingId = restarted.AdventureId;
            clock += 20000;
            restarted.BindNetwork(reconnectNetwork, "local");
            clock += 10000;
            restarted.Checkpoint(force: true);
            Assert(restarted.AdventureId == "previous-unkeyed" && db.Load(pendingId) == null
                   && db.FindForSave("reconnected-save", "local") == "previous-unkeyed"
                   && db.Load("previous-unkeyed")!.Record.Status == "in-progress"
                   && db.Load("previous-unkeyed")!.Record.ElapsedMilliseconds == 100000,
                "late identity binding resumes the merged clock, preserves both intervals and keeps the new save key");
            restarted.Suspend("测试结束");

            var legacyPath = Path.Combine(root, "legacy.sqlite3");
            CreateLegacyDatabase(legacyPath);
            var legacy = new AdventureArchiveDatabase(legacyPath);
            var old = legacy.Load("legacy-adventure")!;
            Assert(old.Record.Status == "interrupted" && old.Record.EndedUtc == ""
                   && old.Record.DurationState == AdventureArchiveSchema.UnknownDuration
                   && AdventureArchiveDisplay.Duration(old.Record) == "时长未知"
                   && old.Events.Count == 1 && old.Snapshots.Count == 1,
                "legacy migration stops infinite clocks without inventing abandonment or destroying evidence");
            var secondRead = new AdventureArchiveDatabase(legacyPath).Load("legacy-adventure")!;
            Assert(secondRead.Record.LastObservedUtc == old.Record.LastObservedUtc && secondRead.Events.Count == 1,
                "lifecycle migration is one-way and idempotent");
            Assert(AdventureArchiveDisplay.Status(new AdventureArchiveRecord { Status = "complete", Result = "Win" }) == "胜利",
                "adventure settlement has its own explicit result vocabulary");
        }
        finally { Directory.Delete(root, true); }
    }
}
