using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Networking.Consistency;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch.Mod;

namespace Aura.Core.Networking.Consistency;

internal sealed partial class ConsistencyService
{
    private string? nativeRoot;
    // Track the state before the first local switch separately from an installed package update.
    private readonly Dictionary<string,RoomPackage> beforeSelection=new(StringComparer.OrdinalIgnoreCase);
    private RoomPackage WithSelection(string path,RoomPackage package)
    {
        if(!beforeSelection.TryGetValue(path,out var start))return package;
        if(start.Enabled==package.Enabled)
        {
            beforeSelection.Remove(path);
            return package;
        }
        bool loaded=start.Enabled||start.RequiresRestart;
        return new RoomPackage(package.Id,package.Name,package.Author,package.WorkshopId,package.Enabled,
            package.Version,package.BundledCore,package.ReleaseDigest,package.Evidence,true,
            !loaded?"":start.RequiresRestart?start.RunningProductVersion:start.Version,
            !loaded?"":start.RequiresRestart?start.RunningReleaseDigest:start.ReleaseDigest);
    }
    private readonly Dictionary<string,ModConfig> nativeConfigs=new(StringComparer.OrdinalIgnoreCase);
    internal static bool IsLocalSwitch(PackageDifference d)=>d.Local!=null&&
        (d.Kind==PackageDifferenceKind.EnableLocally||d.Kind==PackageDifferenceKind.DisableLocally);
    // This capability belongs exclusively to the local confirmation view. A peer cannot supply a path or invoke it.
    internal Result<int> ApplyLocalSelection(ConsistencyPlan preview,bool confirmed)
    {
        if(!confirmed||host==local)return Result<int>.Failure(CoreErrorCode.NotAuthorized,"请在客机核对变更并确认。");
        if(preview.Token!=planVersion||preview.Room.MemberGeneration!=generation||preview.Room.RoomId!=room||
            !manifests.ContainsKey(host)||!manifests.ContainsKey(local)||nativeRoot==null)
            return Result<int>.Failure(CoreErrorCode.StaleRevision,"房间或本地清单已变更，请重新核对。");
        var changes=Plan().Packages.Where(IsLocalSwitch).ToArray();
        var writes=new List<(string Path,byte[]? Before,byte[] After)>();
        var updates=new List<(string Path,ModConfig Mod,bool Enabled)>();
        string? statePath=null;byte[]? beforeStates=null;JObject? states=null;
        try
        {
            foreach(var d in changes)
            {
                var localItem=d.Local!;
                var matches=installed.Where(p=>PackageKey(p.Value)==PackageKey(localItem)).ToArray();
                if(matches.Length!=1||!nativeConfigs.TryGetValue(matches[0].Key,out var mod)||
                    matches[0].Value.Enabled!=localItem.Enabled||mod.Enabled!=localItem.Enabled||
                    updates.Any(u=>u.Path==matches[0].Key))
                    return Result<int>.Failure(CoreErrorCode.Conflict,"本机存在重名、未识别或已改变的模组，请先检查。");
                string folder=DirectInstallation(nativeRoot,mod.DirectoryName);
                if(!string.Equals(folder,matches[0].Key,StringComparison.OrdinalIgnoreCase))
                    return Result<int>.Failure(CoreErrorCode.StaleRevision,"模组安装位置已改变。");
                string path=AtomicFileStore.Resolve(folder,"ModConfig.json");
                var original=File.ReadAllBytes(path);
                var doc=JObject.Parse(System.Text.Encoding.UTF8.GetString(original).TrimStart('\uFEFF'));
                var flag=doc.Property("Enabled",StringComparison.OrdinalIgnoreCase);
                if(flag?.Value.Type!=JTokenType.Boolean||(bool)flag.Value!=localItem.Enabled||
                   (string?)doc.GetValue("ModName",StringComparison.OrdinalIgnoreCase)!=mod.ModName||
                   (string?)doc.GetValue("ModVersion",StringComparison.OrdinalIgnoreCase)!=mod.ModVersion)
                    return Result<int>.Failure(CoreErrorCode.StaleRevision,"本机配置已改变，请重新核对。");
                bool enabled=d.Kind==PackageDifferenceKind.EnableLocally;
                flag.Value=enabled;
                writes.Add((path,original,AtomicFileStore.Utf8(doc.ToString(Formatting.Indented))));
                updates.Add((folder,mod,enabled));
                if(mod.WorkshopPublishedFileId==0)continue;
                if(states==null)
                {
                    statePath=AtomicFileStore.Resolve(nativeRoot,"WorkshopModStates.json");
                    if(File.Exists(statePath))beforeStates=File.ReadAllBytes(statePath);
                    states=beforeStates==null?new JObject():JObject.Parse(System.Text.Encoding.UTF8.GetString(beforeStates).TrimStart('\uFEFF'));
                    if(states["EnabledByPublishedFileId"]==null)states["EnabledByPublishedFileId"]=new JObject();
                }
                if(states["EnabledByPublishedFileId"] is not JObject flags)
                    return Result<int>.Failure(CoreErrorCode.InvalidInput,"创意工坊状态文件损坏，已保留原件。");
                flags[mod.WorkshopPublishedFileId.ToString(System.Globalization.CultureInfo.InvariantCulture)]=enabled;
            }
            if(states!=null)writes.Add((statePath!,beforeStates,AtomicFileStore.Utf8(states.ToString(Formatting.Indented))));
            int written=0;
            try
            {
                foreach(var change in writes)
                {
                    if(change.Before!=null?!File.ReadAllBytes(change.Path).SequenceEqual(change.Before):File.Exists(change.Path))
                        throw new IOException("应用前检测到本机配置发生变化。");
                    AtomicFileStore.Write(change.Path,change.After);written++;
                }
            }
            catch
            {
                bool restored=true;
                foreach(var change in writes.Take(written).Reverse())
                    try
                    {
                        if(change.Before==null||!File.ReadAllBytes(change.Path).SequenceEqual(change.After)){restored=false;continue;}
                        AtomicFileStore.Write(change.Path,change.Before);
                    }
                    catch(Exception rollback){restored=false;log("sync.rollback "+rollback.Message);}
                if(!restored)throw new IOException("部分配置未恢复，请在模组管理中核对启用状态。");
                throw;
            }
            foreach(var update in updates)
            {
                var item=installed[update.Path];
                update.Mod.Enabled=update.Enabled;
                if(!beforeSelection.ContainsKey(update.Path))beforeSelection.Add(update.Path,item);
                StoreInstalled(update.Path,new RoomPackage(item.Id,item.Name,item.Author,item.WorkshopId,update.Enabled,
                    item.Version,item.BundledCore,item.ReleaseDigest,item.Evidence));
            }
            RefreshLocal();
            return Result<int>.Success(updates.Count);
        }
        catch(Exception e) when(RoomArchive.Recoverable(e)||e is JsonException)
        {
            Diag.For(log,"sync.apply-failed")?.Write(("reason",e.GetBaseException().Message));
            return Result<int>.Failure(CoreErrorCode.Conflict,"未能完成同步，请检查本机模组配置。");
        }
    }
}
