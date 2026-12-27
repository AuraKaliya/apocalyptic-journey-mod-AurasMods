#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Presentation
{
    /// <summary>Player-facing package matrix for one comparison; it only projects records owned by the planner and RoomPackageDetails.</summary>
    internal sealed class RoomComparison
    {
        internal sealed class Cell
        {
            internal readonly string Member;
            internal readonly string State;

            internal readonly string Version;
            internal string Caption => string.IsNullOrWhiteSpace(Version) ? State : State + "\n" + Version;

            internal Cell(string member, string state, string version)
            {
                Member = member;
                State = state;
                Version = version;
            }
        }

        internal sealed class Row
        {
            internal readonly string Key;
            internal readonly string Name;
            internal readonly RoomPackageDetails.PackageEntry Entry;
            internal readonly IReadOnlyList<Cell> Cells;

            internal Row(RoomPackageDetails.PackageEntry entry, string name, IReadOnlyList<Cell> cells)
            {
                Entry = entry;
                Key = entry.Key;
                Name = name;
                Cells = cells;
            }
        }

        internal static bool HasDifference(Row row)=>row.Entry.Differences.Count!=0||
            row.Cells.Any(c=>c.State is "不同" or "待重启" or "缺失" or "未核实");

        internal readonly IReadOnlyList<string> Members;
        internal readonly IReadOnlyList<Row> Rows;

        private RoomComparison(IReadOnlyList<string> members, IReadOnlyList<Row> rows)
        {
            Members = members;
            Rows = rows;
        }

        internal static RoomComparison Build(RoomPackageDetails details, IReadOnlyList<string> members)
        {
            var rows = new List<Row>(details.Entries.Count);
            foreach (var entry in details.Entries)
            {
                var cells = new List<Cell>(members.Count);
                foreach (var member in members)
                {
                    var items = details.Records(member, entry);
                    string version = items.Count == 1 && entry.IdentityIssue == null ? items[0].Version : "";
                    cells.Add(new Cell(member, CellState(details, entry, member), version));
                }
                rows.Add(new Row(entry, details.PackageDisplayName(entry), cells));
            }
            // Sort with all members before taking a page. Paging cannot recategorize a package.
            return new RoomComparison(members, rows.OrderByDescending(HasDifference).ToArray());
        }

        /// <summary>Short first-screen status. Comparison rules and differences remain in RoomPackageDetails and the planner.</summary>
        internal static string CellState(RoomPackageDetails details, RoomPackageDetails.PackageEntry entry, string member)
        {
            if (!details.HostReady) return "未核实";
            if (!details.HasManifest(member)) return "未核实";
            if (entry.IdentityIssue != null) return "未核实";

            var items = details.Records(member, entry);
            if (items.Count == 0) return "缺失";
            if (items.Count > 1) return "未核实";

            if (member == details.Room.Host)
            {
                var hostTarget = entry.HostTarget;
                if (hostTarget == null) return "未核实";
                if (!hostTarget.Enabled) return "停用";
                if (items[0].RequiresRestart) return "待重启";
                return "已启用";
            }

            if (entry.HostItems.Count == 0) return items[0].Enabled ? "已启用" : "停用";
            var target = entry.HostTarget;
            if (target == null) return "未核实";

            var item = items[0];
            if (!target.Enabled) return item.Enabled ? "不同" : "停用";
            if (!item.Enabled) return "不同";
            if (string.IsNullOrWhiteSpace(target.Version) || string.IsNullOrWhiteSpace(item.Version)) return "未核实";
            if (!string.Equals(target.Version, item.Version, StringComparison.Ordinal)) return "不同";
            if (string.IsNullOrWhiteSpace(target.ReleaseDigest) || string.IsNullOrWhiteSpace(item.ReleaseDigest) ||
                !string.Equals(target.Evidence, item.Evidence, StringComparison.Ordinal)) return "未核实";
            if (!string.Equals(target.ReleaseDigest, item.ReleaseDigest, StringComparison.Ordinal)) return "不同";
            if (item.RequiresRestart) return "待重启";
            return "一致";
        }
    }
}
