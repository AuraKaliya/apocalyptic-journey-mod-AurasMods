using System;
using System.IO;
using System.Linq;
using Aura.Core.Api.Networking.Consistency;
using Aura.Core.Hosting.Bootstrap;
using Steamworks;
using UnityEngine;
using Witch.Mod;

namespace Aura.Core.Networking.Consistency
{
    // This job sees one consented workshop item. The consistency service verifies the exact host fingerprint before installation.
    internal sealed class RoomWorkshopDownload : MonoBehaviour
    {
        private PublishedFileId_t id;
        private string product="",target="";
        private bool resident;
        private float timeout,next;
        private uint remoteUpdated;
        private Action<PackageSource>? complete;
        private UGCQueryHandle_t query=UGCQueryHandle_t.Invalid;
        private CallResult<SteamUGCQueryCompleted_t>? callback;
        internal static void Acquire(RoomPackage host,RoomPackage? local,Action<PackageSource> result)
        {
            if(!ulong.TryParse(host.WorkshopId,out ulong item)||item==0||!SteamManager.Initialized||!SteamUser.BLoggedOn())
            {result(new PackageSource(null,null,false,"没有可核实的 Steam 工坊连接或条目。"));return;}
            var go=new GameObject("Aura.Core.WorkshopDownload");DontDestroyOnLoad(go);
            var job=go.AddComponent<RoomWorkshopDownload>();
            job.complete=result;
            try{job.Begin(host,local,item);}
            catch(Exception ex){job.End(null,ex.GetBaseException().Message);}
        }
        private void Begin(RoomPackage host,RoomPackage? local,ulong item)
        {
            product=host.Id;
            if(string.IsNullOrWhiteSpace(product)||product!=Path.GetFileName(product)||product.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
                product=="."||product==".."||product.EndsWith(".",StringComparison.Ordinal))throw new InvalidDataException("无效的安装身份。");
            string root=Path.GetFullPath(Globals.ModsPath);
            var native=Singleton<GameConfigManager>.Instance.modConfigs;
            var matches=native.Where(x=>string.Equals(x.ModName,local?.Name??host.Name,StringComparison.Ordinal) || x.WorkshopPublishedFileId==item).ToArray();
            if(matches.Length>1)throw new InvalidDataException("本机出现多个可能的安装位置。");
            target=Path.GetFullPath(Path.Combine(root,matches.Length==0?product:matches[0].DirectoryName));
            if(!string.Equals(Directory.GetParent(target)?.FullName,root.TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase) ||
                (Directory.Exists(target)&&(File.GetAttributes(target)&FileAttributes.ReparsePoint)!=0))
                throw new InvalidDataException("本机安装位于核实的 MOD 根目录之外。");
            resident=matches.Length>0 && (matches[0].Enabled||Singleton<GameConfigManager>.Instance.IsModLoadedInCurrentRuntime(target));
            id=new PublishedFileId_t(item);timeout=Time.realtimeSinceStartup+25;
            query=SteamUGC.CreateQueryUGCDetailsRequest(new[]{id},1);
            if(query==UGCQueryHandle_t.Invalid)throw new IOException("无法查询工坊条目。");
            callback=CallResult<SteamUGCQueryCompleted_t>.Create(Checked);
            var call=SteamUGC.SendQueryUGCRequest(query);
            if(call==SteamAPICall_t.Invalid)throw new IOException("工坊未受理查询。");
            callback.Set(call);
        }
        private void Checked(SteamUGCQueryCompleted_t outcome,bool failure)
        {
            try
            {
                if(failure||outcome.m_eResult!=EResult.k_EResultOK||outcome.m_handle!=query||
                    outcome.m_unNumResultsReturned!=1||!SteamUGC.GetQueryUGCResult(query,0,out var item)||
                    item.m_eResult!=EResult.k_EResultOK||item.m_nPublishedFileId!=id||item.m_nConsumerAppID!=SteamUtils.GetAppID())
                    throw new IOException("该工坊条目未能核实为当前游戏的发布。");
                remoteUpdated=item.m_rtimeUpdated;timeout=Time.realtimeSinceStartup+150;
                if(!SteamUGC.DownloadItem(id,true))throw new IOException("Steam 未受理下载。");
            }
            catch(Exception ex){End(null,ex.GetBaseException().Message);}
        }
        private void Update()
        {
            if(complete==null||Time.realtimeSinceStartup<next)return;
            next=Time.realtimeSinceStartup+.35f;
            try
            {
                if(Time.realtimeSinceStartup>timeout)throw new TimeoutException("工坊作业超时，可以重试。");
                if(remoteUpdated==0)return;
                var flags=(EItemState)SteamUGC.GetItemState(id);
                if((flags&(EItemState.k_EItemStateNeedsUpdate|EItemState.k_EItemStateDownloading|EItemState.k_EItemStateDownloadPending))!=0)return;
                if(!SteamUGC.GetItemInstallInfo(id,out _,out var folder,4096,out uint stamp)||stamp<remoteUpdated)return;
                var release=VerifiedPackageUpdate.FindRelease(folder,product)??throw new InvalidDataException("工坊缓存中没有目标包。");
                End(release.Root,"");
            }
            catch(Exception ex){End(null,ex.GetBaseException().Message);}
        }
        private void End(string? source,string reason)
        {
            var done=complete;complete=null;
            if(done==null)return;
            done(new PackageSource(source,target,resident,reason));Destroy(gameObject);
        }
        private void OnDestroy()
        {
            callback?.Dispose();
            if(query!=UGCQueryHandle_t.Invalid)SteamUGC.ReleaseQueryUGCRequest(query);
            var done=complete;complete=null;done?.Invoke(new PackageSource(null,null,false,"工坊下载已结束。"));
        }
    }
}