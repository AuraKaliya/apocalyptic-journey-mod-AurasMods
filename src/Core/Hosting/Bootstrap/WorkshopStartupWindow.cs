using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Steamworks;
using UnityEngine;

namespace Aura.Core.Hosting.Bootstrap
{
    internal sealed class WorkshopStartupWindow : MonoBehaviour
    {
        internal sealed class Install
        {
            internal readonly BootstrapPackage Package;
            internal readonly ulong WorkshopId;
            internal uint Remote;
            internal bool Update;
            internal bool Finished;
            internal bool VerifiedCurrent;
            internal bool InstalledNow;
            internal string Detail="";
            internal Install(BootstrapPackage package,ulong id){Package=package;WorkshopId=id;}
        }
        private Install[] installs=Array.Empty<Install>();
        private Action useInstalled=null!;
        private Func<string[],bool>? useVerified;
        private Action<string> log=null!;
        private Func<bool> valid=null!;
        private UGCQueryHandle_t query=UGCQueryHandle_t.Invalid;
        private CallResult<SteamUGCQueryCompleted_t>? callback;
        private float deadline,next;
        private readonly WorkshopStartupDecision decision=new WorkshopStartupDecision();
        private bool checking=>decision.State==WorkshopDecisionState.Checking;
        private bool updating=>decision.State==WorkshopDecisionState.Updating;
        private bool restart=>decision.State==WorkshopDecisionState.RestartRequired;
        private bool installedAny;
        private string notice="";
        private Rect area;
        private Vector2 scroll;
        private GUIStyle? labelStyle,buttonStyle;
        private Font? localFont;
        private readonly List<UnityEngine.EventSystems.BaseInputModule> suspended=new List<UnityEngine.EventSystems.BaseInputModule>();
        internal static WorkshopStartupWindow Show(IEnumerable<Install> installs,Func<bool> valid,Action useInstalled,Action<string> log,Func<string[],bool>? useVerified=null)
        {
            var go=new GameObject("Aura.Core.StartupVersions");
            DontDestroyOnLoad(go);
            var dialog=go.AddComponent<WorkshopStartupWindow>();
            dialog.installs=installs.ToArray();dialog.valid=valid;dialog.useInstalled=useInstalled;dialog.useVerified=useVerified;dialog.log=log;
            dialog.CheckWorkshop();return dialog;
        }
        private void CheckWorkshop()
        {
            int round=decision.BeginCheck();if(round==0)return;
            ReleaseQuery();notice="";
            foreach(var item in installs){item.Update=false;item.Remote=0;item.Finished=false;item.VerifiedCurrent=false;item.Detail=item.WorkshopId==0?"未登记工坊条目":"等待工坊核实";}
            var ids=installs.Where(i=>i.WorkshopId!=0).Select(i=>new PublishedFileId_t(i.WorkshopId)).Distinct().ToArray();
            if(ids.Length==0){decision.FinishCheck(round,false,false);notice="当前安装没有可核实的工坊条目。";log("event=workshop.check outcome=no-workshop-sources");return;}
            try
            {
                if(!SteamManager.Initialized || !SteamUser.BLoggedOn()){Unavailable("Steam 未连接");return;}
                query=SteamUGC.CreateQueryUGCDetailsRequest(ids,(uint)ids.Length);
                if(query==UGCQueryHandle_t.Invalid){Unavailable("无法建立工坊查询");return;}
                callback=CallResult<SteamUGCQueryCompleted_t>.Create((reply,error)=>Checked(round,reply,error));
                var api=SteamUGC.SendQueryUGCRequest(query);
                if(api==SteamAPICall_t.Invalid){Unavailable("Steam 未受理工坊查询");return;}
                deadline=Time.realtimeSinceStartup+20;callback.Set(api);
            }
            catch(Exception ex){Unavailable(ex.GetBaseException().Message);}
        }
        private void Unavailable(string why)
        {
            decision.FinishCheck(decision.QueryRound,false,false);notice="未能核实工坊更新，可重新检查。";
            foreach(var item in installs.Where(i=>i.WorkshopId!=0&&!i.Finished))item.Detail=why;
            log("event=workshop.check outcome=unavailable reason="+why);ReleaseQuery();
        }
        private void Checked(int round,SteamUGCQueryCompleted_t reply,bool ioError)
        {
            if(!valid()||!checking||round!=decision.QueryRound||reply.m_handle!=query)return;
            if(ioError||reply.m_eResult!=EResult.k_EResultOK){Unavailable("Steam 查询失败 "+reply.m_eResult);return;}
            try
            {
                var app=SteamUtils.GetAppID();
                foreach(var item in installs.Where(i=>i.WorkshopId!=0))item.Detail="未收到该条目的可核实发布记录";
                for(uint index=0;index<reply.m_unNumResultsReturned;index++)
                {
                    if(!SteamUGC.GetQueryUGCResult(query,index,out var details) || details.m_eResult!=EResult.k_EResultOK || details.m_nConsumerAppID!=app)continue;
                    foreach(var item in installs.Where(i=>i.WorkshopId==details.m_nPublishedFileId.m_PublishedFileId))
                    {
                        item.Remote=details.m_rtimeUpdated;
                        bool hasLocal=SteamUGC.GetItemInstallInfo(details.m_nPublishedFileId,out _,out var folder,4096,out uint stamp);
                        var state=(EItemState)SteamUGC.GetItemState(details.m_nPublishedFileId);
                        bool updatePending=(state&EItemState.k_EItemStateNeedsUpdate)!=0;
                        var cached=hasLocal && !updatePending && item.Remote<=stamp?VerifiedPackageUpdate.FindRelease(folder,item.Package.Product):null;
                        if(cached!=null)VerifyForDecision(cached);
                        var result=WorkshopStartupDecision.Compare(true,hasLocal,updatePending,item.Remote,stamp,item.Package.ManifestDigest,
                            cached?.ManifestDigest,item.Package.ProductVersion,cached?.ProductVersion);
                        item.Finished=result!=WorkshopReleaseState.Unavailable;
                        item.Update=result==WorkshopReleaseState.UpdateAvailable || result==WorkshopReleaseState.DownloadToVerify;
                        item.Detail=result==WorkshopReleaseState.DownloadToVerify?"需取得工坊发布文件再比较":result==WorkshopReleaseState.UpdateAvailable?
                            "工坊已发布不同内容":item.Finished?"本机已是当前发布或更高版本":"Steam 缓存无法核实该发布包";
                    }
                }
                decision.FinishCheck(round,installs.Any(i=>i.Update),installs.All(i=>i.Finished));
                if(decision.State==WorkshopDecisionState.Unavailable)notice="部分条目无法核实，可重新检查。";
                log("event=workshop.check outcome=checked updates="+installs.Count(i=>i.Update));ReleaseQuery();
            }
            catch(Exception ex){Unavailable(ex.GetBaseException().Message);}
        }
        private void Download()
        {
            if(!valid() || !decision.BeginUpdate())return;
            deadline=Time.realtimeSinceStartup+150;next=0;installedAny=false;
            foreach(var item in installs.Where(i=>i.Update))
            {
                item.Finished=false;
                try
                {
                    var id=new PublishedFileId_t(item.WorkshopId);
                    if(!SteamUGC.DownloadItem(id,true)){item.Detail="Steam 未受理下载";item.Finished=true;}
                    else item.Detail="下载或核对 Steam 缓存中";
                }
                catch(Exception ex){item.Detail=ex.GetBaseException().Message;item.Finished=true;}
            }
            log("event=workshop.update-consented packages="+installs.Count(i=>i.Update));
        }
        private void Update()
        {
            if(valid==null)return;
            if(!valid()){Destroy(gameObject);return;}
            var events=UnityEngine.EventSystems.EventSystem.current;
            if(events!=null)
                foreach(var input in events.GetComponents<UnityEngine.EventSystems.BaseInputModule>())
                    if(input.enabled){suspended.Add(input);input.enabled=false;}
            if(checking && Time.realtimeSinceStartup>deadline){Unavailable("工坊查询超时");return;}
            if(!updating || Time.realtimeSinceStartup<next)return;
            next=Time.realtimeSinceStartup+.35f;
            foreach(var item in installs.Where(i=>i.Update&&!i.Finished))
            {
                try
                {
                    if(Time.realtimeSinceStartup>deadline)throw new TimeoutException("工坊下载超时");
                    var id=new PublishedFileId_t(item.WorkshopId);
                    var state=(EItemState)SteamUGC.GetItemState(id);
                    if((state&(EItemState.k_EItemStateDownloading|EItemState.k_EItemStateDownloadPending|EItemState.k_EItemStateNeedsUpdate))!=0)continue;
                    if(!SteamUGC.GetItemInstallInfo(id,out _,out var folder,4096,out uint stamp) || stamp<item.Remote)continue;
                    var release=VerifiedPackageUpdate.FindRelease(folder,item.Package.Product)??throw new InvalidDataException("下载的条目不含所需发布包。");
                    var current=new BootstrapPackage(item.Package.Root);
                    VerifyForDecision(release);VerifyForDecision(current);
                    bool wrote=WorkshopStartupDecision.InstallIfChanged(current.Product,current.ProductVersion,current.ManifestDigest,
                        release.Product,release.ProductVersion,release.ManifestDigest,()=>VerifiedPackageUpdate.Apply(current.Root,release.Root,item.Package.Product,log));
                    item.Finished=true;item.VerifiedCurrent=!wrote;item.InstalledNow=wrote;installedAny|=wrote;
                    item.Detail=wrote?"已安装 Core "+release.CoreVersion+"，重启后生效":"下载的发布与本机完全一致";
                    if(!wrote)log("event=workshop.already-current provider="+current.Product+" digest="+current.ManifestDigest);
                }
                catch(Exception ex){item.Detail=ex.GetBaseException().Message;item.Finished=true;log("event=workshop.install-failed provider="+item.Package.Product+" reason="+item.Detail);}
            }
            if(installs.Any(i=>i.Update&&!i.Finished))return;
            decision.FinishUpdate(installedAny,true,installs.Where(i=>i.Update).All(i=>i.VerifiedCurrent));
            notice=restart?"更新已安装。当前进程已读取旧包，重启游戏后生效。":decision.State==WorkshopDecisionState.Current?
                "工坊发布与本机一致，可以使用现有安装继续。":"更新未完成，可重新检查或使用已核实的现有安装。";
        }
        private void ReleaseQuery()
        {
            callback?.Dispose();callback=null;
            if(query==UGCQueryHandle_t.Invalid)return;
            var handle=query;query=UGCQueryHandle_t.Invalid;
            try{SteamUGC.ReleaseQueryUGCRequest(handle);}catch(Exception ex){log?.Invoke("event=workshop.query-release-failed reason="+ex.GetType().Name);}
        }
        private static void VerifyForDecision(BootstrapPackage package)
        {
            foreach(var file in package.Files)
                if(file.Relative.Split('/').Any(x=>(x.Equals("ModData",StringComparison.OrdinalIgnoreCase) || x.Equals("ModsData",StringComparison.OrdinalIgnoreCase)) || x.Equals("Drafts",StringComparison.OrdinalIgnoreCase)) ||
                    file.Relative.Equals("CorePackage.json",StringComparison.OrdinalIgnoreCase) || file.Relative.Equals("ModConfig.json",StringComparison.OrdinalIgnoreCase) ||
                    !new[]{"entry","foundation","api","core","product","resource","dependency"}.Contains(file.Role,StringComparer.Ordinal))
                    throw new InvalidDataException("发布清单含保留内容或无效角色。");
            var native=JObject.Parse(File.ReadAllText(PackageFile.ResolveExisting(package.Root,"ModConfig.json")));
            if((string?)native["ModName"]!=package.Product || !(native["ModVersion"]?.Type==JTokenType.String) ||
                BootstrapPackage.VersionOf((string)native["ModVersion"]!)!=package.ProductVersion)throw new InvalidDataException("发布包游戏身份或版本不符。");
            package.VerifyInstallLayout();
            foreach(var file in package.Files){using var verified=file.OpenVerified();}
            if(!package.IsCurrent())throw new IOException("核实时发布清单已变化。");
        }
        internal void ContinueInstalled()
        {
            if(valid==null || !valid() || !decision.ContinueInstalled())return;
            var apply=useInstalled;
            log("event=workshop.use-installed queryRound="+decision.QueryRound);
            Destroy(gameObject);apply();
        }
        internal void ContinueVerified()
        {
            if(valid==null || !valid() || useVerified==null)return;
            if(decision.ContinueVerified(()=>useVerified(installs.Where(i=>i.InstalledNow).Select(i=>i.Package.Root).ToArray())))
            { Destroy(gameObject);return; }
            notice="本轮无法核实可安全继续的模块，重启后生效。";useVerified=null;
        }
        private void OnDestroy()
        {
            ReleaseQuery();
            foreach(var input in suspended)if(input!=null)input.enabled=true;
            suspended.Clear();
            if(localFont!=null)Destroy(localFont);
        }
        private void OnGUI()
        {
            if(valid==null || !valid())return;
            if(labelStyle==null)
            {
                localFont=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","Arial"},17);
                labelStyle=new GUIStyle(GUI.skin.label){wordWrap=true,fontSize=17,font=localFont};
                buttonStyle=new GUIStyle(GUI.skin.button){fontSize=16,font=localFont};
            }
            GUI.depth=-32000;
            float w=Math.Min(640,Screen.width-24),h=Math.Min(430,Screen.height-24);
            area=new Rect((Screen.width-w)/2,(Screen.height-h)/2,w,h);
            GUI.ModalWindow(GetInstanceID(),area,Draw,"");
        }
        private void Draw(int id)
        {
            GUILayout.Label("已启用的 MOD 随包 Core 版本不同",labelStyle);
            scroll=GUILayout.BeginScrollView(scroll);
            foreach(var item in installs)
                GUILayout.Label(item.Package.Product+"    Core "+item.Package.CoreVersion+"    "+item.Detail,labelStyle);
            GUILayout.EndScrollView();
            GUILayout.Label(checking?"正在核实已发布的工坊内容…":notice,labelStyle);
            if(updating){GUILayout.Label("正在按发布清单核实安装结果…",labelStyle);return;}
            if(decision.State==WorkshopDecisionState.Offered && GUILayout.Button("核实并安装列出的工坊更新",buttonStyle))Download();
            if(!restart && !checking && GUILayout.Button("重新检查",buttonStyle))CheckWorkshop();
            if(decision.CanContinue && GUILayout.Button("使用现有安装尝试启动",buttonStyle))ContinueInstalled();
            if(restart && useVerified!=null && GUILayout.Button("仅继续已核实模块",buttonStyle))ContinueVerified();
            if(GUILayout.Button("退出游戏",buttonStyle))Application.Quit();
        }
    }
}
