#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Networking.Consistency;
using Aura.Core.Api.Presentation;
using Aura.Core.Networking.Consistency;
using static Aura.Core.Networking.Consistency.ConsistencyService;

namespace Aura.Core.Presentation
{
    /// <summary>Read-only rows for one comparison. The planner owns differences and the installer owns package identity.</summary>
    internal sealed class RoomPackageDetails
    {
        internal sealed class PackageEntry
        {
            internal readonly string Key;
            internal readonly IReadOnlyList<RoomPackage> HostItems, LocalItems;
            internal readonly RoomPackage? HostTarget;
            internal readonly IReadOnlyList<PackageDifference> Differences;
            internal string? IdentityIssue;
            internal readonly string? ManualReason;
            internal readonly bool CanSelect;

            internal bool Has(PackageDifferenceKind kind) => Differences.Any(d => d.Kind == kind);

            internal PackageEntry(RoomPackageDetails index, string key, PackageDifference[] differences)
            {
                Key = key;
                HostItems = index.Items(index.room.Host, key);
                LocalItems = index.Items(index.room.Local, key);
                HostTarget = HostItems.Count == 1 ? ConsistencyService.HostTarget(HostItems[0]) : null;
                Differences = differences;

                // A comparison can fall back to a name. The installer must be able to address
                // the same unique pair by its own key, even when a legacy name equals another ID.
                if (string.IsNullOrWhiteSpace(key)) IdentityIssue = "缺少包 ID 和名称";
                else if (HostItems.Count > 1) IdentityIssue = "房主有多个相同标识的包";
                else if (LocalItems.Count > 1) IdentityIssue = "本机有多个相同标识的包";
                else if (Has(PackageDifferenceKind.Missing) && LocalItems.Count != 0)
                    IdentityIssue = "同一安装标识对应了不同的包";
                else if (differences.Any(d => d.Kind == PackageDifferenceKind.Unknown && d.Host != null && d.Local == null))
                    IdentityIssue = "无法唯一确定对应的包";
                else if (differences.Any(d => d.Host != null && d.Local != null && PackageKey(d.Host) != PackageKey(d.Local)))
                    IdentityIssue = "名称匹配，但安装标识不同";

                if (!index.hostReady || !index.localReady || index.room.Host == index.room.Local ||
                    IdentityIssue != null || HostTarget?.Enabled != true ||
                    !differences.Any(d => d.Host != null && d.Kind is PackageDifferenceKind.Missing
                        or PackageDifferenceKind.Version or PackageDifferenceKind.Content or PackageDifferenceKind.Unknown))
                    return;

                // Only offer a download when the manifest can identify a verifiable workshop release.
                // The installer still rechecks the room, the offered release and the destination.
                if (string.IsNullOrWhiteSpace(HostTarget.Id)) ManualReason = "房主缺少包 ID";
                else if (string.IsNullOrWhiteSpace(HostTarget.Version)) ManualReason = "房主目标版本未知";
                else if (HostTarget.Evidence != "release-v1" || !ReleaseEvidence.IsDigest(HostTarget.ReleaseDigest))
                    ManualReason = "房主缺少可比的发布指纹";
                else if (string.IsNullOrWhiteSpace(HostTarget.WorkshopId)) ManualReason = "房主未提供工坊来源";
                CanSelect = ManualReason == null;
            }
        }

        private readonly ConsistencyPlan plan;
        private readonly RoomConfiguration room;
        private readonly bool hostReady, localReady;
        private readonly Dictionary<string, MemberReleaseManifest> received;
        private readonly Dictionary<(string Member, string Key), RoomPackage[]> byMember;
        private readonly PackageEntry[] entries;
        private readonly HashSet<string> selectable;

        internal RoomPackageDetails(ConsistencyPlan plan)
        {
            this.plan = plan;
            room = plan.Room;
            received = room.Received.ToDictionary(m => m.Member, StringComparer.Ordinal);
            hostReady = received.ContainsKey(room.Host);
            localReady = received.ContainsKey(room.Local);
            byMember = room.Received.SelectMany(m => m.Packages.Select(p => (m.Member, Package: p)))
                .GroupBy(x => (x.Member, Key: PackageKey(x.Package)), x => x.Package)
                .ToDictionary(group => group.Key, group => group.ToArray());
            var differences = plan.Packages.SelectMany(d => DifferenceKeys(d).Select(key => (key, d)))
                .ToLookup(x => x.key, x => x.d, StringComparer.Ordinal);
            entries = byMember.Keys.Select(k => k.Key).Distinct(StringComparer.Ordinal)
                .OrderBy(key => key, StringComparer.Ordinal)
                .Select(key => new PackageEntry(this, key, differences[key].ToArray())).ToArray();
            FlagNameFallbackIdentity();
            selectable = new HashSet<string>(entries.Where(e => e.CanSelect).Select(e => e.Key), StringComparer.Ordinal);
        }

        // A name-fallback pair can span two install keys without producing a Host+Local difference;
        // mirror the planner's peer selection so those rows are still shown as needing manual verification.
        private void FlagNameFallbackIdentity()
        {
            if (!hostReady || !localReady || room.Host == room.Local) return;
            var localPackages = received[room.Local].Packages;
            foreach (var hostItem in received[room.Host].Packages)
            {
                var target = ConsistencyService.HostTarget(hostItem);
                var peers = localPackages.Where(p => p.Id.Length != 0 && p.Id == target.Id).ToArray();
                if (peers.Length != 0) continue;
                peers = localPackages.Where(p => NameFallbackMatch(target, p)).ToArray();
                if (peers.Length == 0) continue;
                if (peers.Length == 1 && string.Equals(PackageKey(peers[0]), PackageKey(target), StringComparison.Ordinal)) continue;
                MarkNameFallbackIdentity(PackageKey(target));
                foreach (var peer in peers) MarkNameFallbackIdentity(PackageKey(peer));
            }
        }

        private void MarkNameFallbackIdentity(string key)
        {
            foreach (var entry in entries)
            {
                if (!string.Equals(entry.Key, key, StringComparison.Ordinal)) continue;
                // Keep the existing selection rules: only entries that were already non-selectable gain the warning.
                if (entry.IdentityIssue == null && !entry.CanSelect) entry.IdentityIssue = "名称匹配，但安装标识不同";
                return;
            }
        }

        private static bool NameFallbackMatch(RoomPackage host, RoomPackage local) =>
            (host.Id.Length == 0 || local.Id.Length == 0) &&
            host.Name == local.Name &&
            (local.WorkshopId.Length == 0 || host.WorkshopId.Length == 0 || local.WorkshopId == host.WorkshopId) &&
            (local.Author.Length == 0 || host.Author.Length == 0 || local.Author == host.Author);

        internal bool CanSelect(string key) => selectable.Contains(key);
        internal bool HostReady => hostReady;
        internal bool LocalReady => localReady;
        internal RoomConfiguration Room => room;
        internal IReadOnlyList<PackageEntry> Entries => entries;
        internal bool HasSelectable => selectable.Count != 0;
        internal IReadOnlyList<RoomPackage> Records(string member, PackageEntry entry) => Items(member, entry.Key);
        internal bool HasManifest(string member) => received.ContainsKey(member);

        internal string PackageDisplayName(PackageEntry entry)
        {
            string name = FirstName(entry.HostItems) ?? FirstName(entry.LocalItems) ?? AnyMemberName(entry.Key) ?? DisplayKey(entry.Key);
            return entry.IdentityIssue == null ? name : name + "（未核实）";
        }

        internal string PackageName(string key)
        {
            foreach (var entry in entries)
                if (string.Equals(entry.Key, key, StringComparison.Ordinal)) return PackageDisplayName(entry);
            return AnyMemberName(key) ?? DisplayKey(key);
        }

        private static string? FirstName(IReadOnlyList<RoomPackage> items) =>
            items.Select(item => item.Name).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name));

        private string? AnyMemberName(string key)
        {
            foreach (var manifest in room.Received)
            {
                if (!byMember.TryGetValue((manifest.Member, key), out var items)) continue;
                string? name = FirstName(items);
                if (name != null) return name;
            }
            return null;
        }

        private IReadOnlyList<RoomPackage> Items(string member, string key) =>
            byMember.TryGetValue((member, key), out var items) ? items : Array.Empty<RoomPackage>();

        private static IEnumerable<string> DifferenceKeys(PackageDifference difference)
        {
            // Keep both records visible when the planner matched a legacy name across two IDs.
            string? host = difference.Host == null ? null : PackageKey(difference.Host);
            if (host != null) yield return host;
            if (difference.Local != null && PackageKey(difference.Local) != host)
                yield return PackageKey(difference.Local);
        }

        internal void AppendEnvironmentEvidence(
            List<ViewComponent> lines,
            IReadOnlyList<string> people,
            Func<string, string> memberDisplay)
        {
            lines.Add(Label("Environment/Head", "【成员与运行中 Core】"));
            foreach (var member in people)
            {
                if (!received.TryGetValue(member, out var manifest))
                {
                    lines.Add(Label("Environment/Member/" + member, memberDisplay(member) + " · 成员标识 " + member + " · 清单待接收 · 运行中 Core 未核实"));
                    continue;
                }
                string core = string.IsNullOrWhiteSpace(manifest.RunningCore) ? "未知" : manifest.RunningCore;
                lines.Add(Label("Environment/Member/" + member,
                    memberDisplay(member) + " · 成员标识 " + member + " · 清单 R" + manifest.Revision + " · 运行中 Core " + core));
            }
            int differenceIndex = 0;
            foreach (var systemDifference in plan.Packages.Where(d => d.Host == null && d.Local == null))
                lines.Add(Label("Environment/Diff/" + differenceIndex++, DifferenceKindText(systemDifference.Kind) + " · " + systemDifference.Reason));
            int unverifiedIndex = 0;
            foreach (var reason in plan.Unverified)
                lines.Add(Label("Environment/Unknown/" + unverifiedIndex++, "待核实 · " + FormatUnverified(reason, memberDisplay)));
        }

        internal static void AppendPackageJob(
            List<ViewComponent> lines,
            PackageSyncJob? job,
            string? error,
            Func<string, string>? packageName = null)
        {
            if (job == null && string.IsNullOrWhiteSpace(error)) return;
            lines.Add(Label("PkgJob/Head", "【最近一次提交的发布包】完成后请重新核对清单"));
            if (!string.IsNullOrWhiteSpace(error))
            {
                lines.Add(Label("PkgJob/Error", error!));
                return;
            }
            lines.Add(Label("PkgJob/State", "同步进度 " + JobStateText(job!.State)));
            for (int index = 0; index < job.Items.Count; index++)
            {
                var item = job.Items[index];
                string name = packageName == null ? DisplayKey(item.Id) : packageName(item.Id);
                var parts = new List<string> { name, ItemStateText(item.State) };
                if (!string.IsNullOrWhiteSpace(item.Reason)) parts.Add(item.Reason);
                if (item.DesiredNativeEnabled == true)
                    parts.Add("确认已安装目标版本后，请在游戏的 MOD 管理中启用");
                else if (item.DesiredNativeEnabled == false)
                    parts.Add("如仍需停用，请在游戏的 MOD 管理中操作。安装文件和 ModsData/AuraCore 保留");
                lines.Add(Label("PkgJob/Item/" + index, string.Join(" · ", parts)));
            }
        }

        internal void AppendDetail(
            List<ViewComponent> lines,
            PackageEntry entry,
            IReadOnlyList<string> people,
            Func<string, string> memberDisplay)
        {
            string prefix = "PkgDetail/" + KeyToken(entry.Key);
            lines.Add(Label(prefix + "/Head", "── " + DisplayKey(entry.Key) + " 逐端发布依据 ──"));
            string name = PackageDisplayName(entry);
            if (!string.Equals(name, DisplayKey(entry.Key), StringComparison.Ordinal))
                lines.Add(Label(prefix + "/Name", "名称 " + name));
            lines.Add(Label(prefix + "/HostSummary", "房主摘要 " + memberDisplay(room.Host) + "：" + FormatHostSummary(entry)));
            lines.Add(Label(prefix + "/LocalSummary", "本机摘要 " + memberDisplay(room.Local) + "：" + FormatLocalSummary(entry)));

            if (hostReady && entry.HostItems.Count == 1 && entry.HostItems[0].RequiresRestart)
            {
                var target = entry.HostTarget!;
                lines.Add(Label(prefix + "/HostTarget",
                    "房主同步目标（待重启） " + EnabledText(target.Enabled) +
                    " · 运行版本 " + OrText(target.Version, "运行版本未知（需等房主重启后再核对）")));
                lines.Add(Label(prefix + "/HostTargetSha",
                    "目标运行指纹 " + FormatDigest(target.ReleaseDigest, "运行指纹缺失（暂无法自动校验）")));
                lines.Add(Label(prefix + "/HostTargetEv",
                    "目标指纹依据 " + EvidenceScopeText(target.Evidence, target.ReleaseDigest)));
            }

            for (int peer = 0; peer < people.Count; peer++)
            {
                string member = people[peer];
                string peerPrefix = prefix + "/Peer/" + member;
                string who = memberDisplay(member);
                if (member == room.Host && entry.HostItems.Count == 1 && !entry.HostItems[0].RequiresRestart)
                    who += "（按磁盘清单核对）";
                if (!received.ContainsKey(member))
                {
                    lines.Add(Label(peerPrefix + "/Missing", who + " 清单待接收"));
                    continue;
                }
                var items = Items(member, entry.Key);
                if (items.Count == 0)
                {
                    lines.Add(Label(peerPrefix + "/None", who + " 无同标识记录（如有缺 ID 旧包请对照同名条目）"));
                    continue;
                }
                if (items.Count > 1)
                    lines.Add(Label(peerPrefix + "/Dup", who + " 存在 " + items.Count + " 份重复记录"));
                for (int index = 0; index < items.Count; index++)
                {
                    var pkg = items[index];
                    string itemPrefix = peerPrefix + "/Item/" + index;
                    string tag = items.Count > 1 ? who + " 第" + (index + 1) + "项" : who;
                    lines.Add(Label(itemPrefix + "/Id",
                        tag + " " + EnabledText(pkg.Enabled) +
                        " · 名称 " + OrText(pkg.Name, "未知") +
                        " · ID " + OrText(pkg.Id, "缺失") +
                        " · 作者 " + OrText(pkg.Author, "未知") +
                        " · 工坊号 " + OrText(pkg.WorkshopId, "无")));
                    lines.Add(Label(itemPrefix + "/Disk",
                        tag + " 磁盘版本 " + OrText(pkg.Version, "未知") +
                        " · 随包 Core " + OrText(pkg.BundledCore, "未知")));
                    lines.Add(Label(itemPrefix + "/Sha",
                        tag + " 磁盘指纹 " + FormatDigest(pkg.ReleaseDigest, "缺失")));
                    lines.Add(Label(itemPrefix + "/Ev",
                        tag + " 指纹依据 " + EvidenceScopeText(pkg.Evidence, pkg.ReleaseDigest)));
                    if (pkg.RequiresRestart && !(member == room.Host && entry.HostItems.Count == 1))
                    {
                        lines.Add(Label(itemPrefix + "/Run",
                            tag + " 重启前运行版本 " + OrText(pkg.RunningProductVersion, "运行版本未知")));
                        lines.Add(Label(itemPrefix + "/RunSha",
                            tag + " 重启前运行指纹 " + FormatDigest(pkg.RunningReleaseDigest, "运行指纹未知")));
                    }
                }
            }

            for (int index = 0; index < entry.Differences.Count; index++)
            {
                var difference = entry.Differences[index];
                lines.Add(Label(prefix + "/Diff/" + index, DifferenceKindText(difference.Kind) + " · " + difference.Reason));
            }

            string? guidance = LocalGuidanceText(entry);
            if (!string.IsNullOrWhiteSpace(guidance))
                lines.Add(Label(prefix + "/Guide", guidance!));
        }

        private string FormatHostSummary(PackageEntry entry)
        {
            if (!hostReady) return "房主清单待接收";
            if (entry.HostItems.Count == 0)
            {
                var paired = entry.Differences.FirstOrDefault(d => d.Host != null && PackageKey(d.Host) != entry.Key);
                if (paired != null)
                    return "按名称与房主「" + DisplayKey(PackageKey(paired.Host!)) + "」配对";
                return entry.Differences.Any(d => d.Kind == PackageDifferenceKind.DisableLocally && d.Host == null)
                    ? "房主未启用或未安装"
                    : "无同标识房主记录（如有缺 ID 旧包请按名称核对）";
            }
            if (entry.HostItems.Count > 1) return "房主存在重复包(×" + entry.HostItems.Count + ")";
            var disk = entry.HostItems[0];
            var target = entry.HostTarget!;
            string state = EnabledText(target.Enabled);
            if (disk.RequiresRestart)
            {
                return "房主运行目标 " + OrText(target.Version, "运行版未知") +
                    "（待重启，磁盘 " + OrText(disk.Version, "未知") + "）" + state;
            }
            return "房主磁盘 " + OrText(target.Version, "未知") + " " + state;
        }

        private string FormatLocalSummary(PackageEntry entry)
        {
            if (!localReady) return "本机清单待接收";
            if (!hostReady) return "等待房主清单后核实";
            if (entry.IdentityIssue != null) return entry.IdentityIssue + "，请手动核对";
            if (room.Host == room.Local)
                return entry.HostItems.Count == 0 ? "仅其他成员上报" :
                    entry.HostItems[0].RequiresRestart ? "本机待重启生效" : "房主本机";

            bool hasDisableDiff = entry.Has(PackageDifferenceKind.DisableLocally);
            bool hasMissingDiff = entry.Has(PackageDifferenceKind.Missing);
            var local = entry.LocalItems.FirstOrDefault();
            if (entry.HostTarget == null || !entry.HostTarget.Enabled)
            {
                if (hasDisableDiff) return "请在原生 MOD 管理停用（保留安装文件）";
                return local != null && local.Enabled ? "请按名称核对配对项（暂不建议停用）" : "无需同步";
            }

            if (entry.ManualReason != null)
                return (hasMissingDiff ? "本机未安装，" : "") + entry.ManualReason + "，请手动核对";
            if (local == null)
            {
                if (hasMissingDiff) return "本机未安装";
                return "无本机同 ID 记录（可能已按名称配对，请展开核对）";
            }

            bool hasVersion = entry.Has(PackageDifferenceKind.Version);
            bool hasContent = entry.Has(PackageDifferenceKind.Content);
            bool hasUnknown = entry.Has(PackageDifferenceKind.Unknown);
            if (hasVersion && hasContent) return "版本与指纹均不同（本机 " + OrText(local.Version, "未知") + "）";
            if (hasVersion) return "版本不同（本机 " + OrText(local.Version, "未知") + (hasUnknown ? "，证据不全" : "") + "）";
            if (hasContent) return "发布指纹不同（本机 " + OrText(local.Version, "未知") + "）";
            if (hasUnknown) return "版本、身份或指纹证据不全（无法确认一致）";
            if (local.RequiresRestart) return "本机待重启生效";
            if (!local.Enabled) return "发布范围已核实，请在原生 MOD 管理启用";
            return entry.HostItems[0].RequiresRestart
                ? "本机磁盘版本和指纹符合房主运行目标"
                : "双方磁盘版本和发布指纹一致";
        }

        private string? LocalGuidanceText(PackageEntry entry)
        {
            if (!hostReady || !localReady) return "请等待房主与本机清单收齐后点击重新核对";
            if (entry.IdentityIssue != null)
                return "请按名称、ID、作者和工坊号核对这些记录。身份不明确时不能勾选同步。";
            if (entry.HostTarget == null || !entry.HostTarget.Enabled)
            {
                if (entry.Has(PackageDifferenceKind.DisableLocally))
                    return "本机待办 请在游戏原生 MOD 管理中停用此包（安装文件与 ModsData/AuraCore 保留，不提供下载）";
                return null;
            }
            if (room.Host == room.Local)
                return entry.HostItems[0].RequiresRestart ? "本机待办 房主磁盘已更新，请重启游戏使新版成为房间运行目标" : null;

            var local = entry.LocalItems.FirstOrDefault();
            if (entry.ManualReason != null)
                return entry.ManualReason + "，无法自动同步。请核对来源和目标版本，必要时手动安装后重新核对。";
            if (entry.CanSelect)
                return local == null || !local.Enabled ? "安装完成后请在游戏的 MOD 管理中启用。" : null;
            if (local == null && !entry.Has(PackageDifferenceKind.Missing))
                return "旧包可能按名称配对。请对照同名条目的作者、版本与指纹。";
            if (local != null && local.RequiresRestart)
                return "本机待办 请重启游戏使磁盘版本生效" + (!local.Enabled ? "，并在游戏原生 MOD 管理中启用" : "");
            if (local != null && !local.Enabled)
                return "本机待办 请在游戏原生 MOD 管理中启用（Core 不自动改写原生启停）";
            return null;
        }

        internal static string FormatUnverified(string raw, Func<string, string> memberDisplay)
        {
            int split = raw.IndexOf(": ", StringComparison.Ordinal);
            if (split <= 0) return raw;
            string who = memberDisplay(raw.Substring(0, split));
            string rest = raw.Substring(split + 2);
            return rest == "manifest not received" ? who + " 尚未收到清单"
                : rest == "published manifest unavailable" ? who + " 未提供已发布资源清单"
                : who + " " + rest;
        }

        private static string FormatDigest(string digest, string missingText)
        {
            if (string.IsNullOrWhiteSpace(digest)) return missingText;
            if (digest.Length != 64) return digest;
            return digest.Substring(0, 16) + " " + digest.Substring(16, 16) + " " +
                digest.Substring(32, 16) + " " + digest.Substring(48, 16);
        }

        private static string EvidenceScopeText(string evidence, string digest)
        {
            if (string.IsNullOrWhiteSpace(digest))
                return evidence == "unverified" || string.IsNullOrWhiteSpace(evidence)
                    ? "unverified（无发布清单指纹，不可证明整包一致）"
                    : "无有效指纹（" + evidence + "）";
            if (evidence == "release-v1")
                return "release-v1（覆盖 CorePackage.json 声明程序集、发布资源与包元数据，不含原生启停、工坊标记与 ModsData/AuraCore）";
            if (evidence == "unverified")
                return "unverified（不可作为整包比对指纹）";
            return "未知依据 " + evidence + "（不可与 release-v1 直接比较）";
        }

        internal static string DifferenceKindText(PackageDifferenceKind kind) => kind switch
        {
            PackageDifferenceKind.Missing => "缺包",
            PackageDifferenceKind.EnableLocally => "需本机启用",
            PackageDifferenceKind.DisableLocally => "需本机停用",
            PackageDifferenceKind.Version => "版本不同",
            PackageDifferenceKind.Content => "指纹内容不同",
            PackageDifferenceKind.RunningCore => "运行中 Core 不同",
            PackageDifferenceKind.RestartRequired => "待重启生效",
            _ => "待核实"
        };

        private static string JobStateText(PackageSyncState state) => state switch
        {
            PackageSyncState.Running => "进行中",
            PackageSyncState.Completed => "已完成",
            PackageSyncState.NeedsAttention => "需手动或本机处理",
            PackageSyncState.RoomChanged => "房间已变更",
            _ => state.ToString()
        };

        private static string ItemStateText(PackageItemState state) => state switch
        {
            PackageItemState.Queued => "排队中",
            PackageItemState.CheckingWorkshop => "核实工坊中",
            PackageItemState.Installing => "安装发布文件中",
            PackageItemState.Verified => "已核实",
            PackageItemState.EnableLocally => "需本机启用",
            PackageItemState.DisableLocally => "需本机停用",
            PackageItemState.ManualInstallation => "需手动处理",
            PackageItemState.RestartRequired => "待重启生效",
            PackageItemState.Failed => "失败",
            PackageItemState.RoomChanged => "房间已变更",
            _ => state.ToString()
        };

        private static ViewComponent Label(string key, string text) => new ViewComponent(key, ComponentKind.Text, text);
        private static string EnabledText(bool enabled) => enabled ? "已启用" : "已停用";
        internal static string DisplayKey(string key) => string.IsNullOrWhiteSpace(key) ? "（空身份包）" : key;
        // Composite keys pair the length-tokenised package key with member data so "/" in either value stays unambiguous.
        internal static string KeyToken(string value) => value.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + value;
        private static string OrText(string value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;
    }
}
