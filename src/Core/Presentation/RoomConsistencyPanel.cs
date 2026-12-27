using Aura.Core.Api.GUI;
using Aura.Core.Api.Content;
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking.Consistency;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Presentation
{
    internal sealed partial class RoomConsistencyPanel
    {
        private readonly IViewApi views;
        private readonly IScopeLifecycle scopes;
        private OwnerRef? jobPlayer;
        private bool SamePlayer=>scopes.HasLocalPlayer&&jobPlayer.Equals(scopes.LocalPlayer);
        private int memberPage;
        private bool resourceEvidence;
        private const int MemberColumns=4;
        private readonly IRoomConsistencyApi service;
        private ViewRegistration panel;
        private readonly IGuiFloatingApi floating;
        private readonly GuiRegistration tool;
        private ScopeRef? shown,jobRoom;
        private bool resources,confirm;
        private bool environment;
        private readonly Func<bool>? nativeUi;
        private ConsistencyPlan? preview;
        private RoomPackageDetails? packages;
        private string? job;
        private string? packageJob;
        private string comparisonQuery="";
        private bool differencesOnly;
        private string? expandedKey;
        private readonly HashSet<string> selected=new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string,(int Slot,string Name)> seats=new(StringComparer.Ordinal);
        private string status="";
        private long nextPoll;
        private bool pollResources,pollPackages;
        private string resourceProgress="",packageProgress="";

        internal RoomConsistencyPanel(IViewApi views,IRoomConsistencyApi service,IScopeLifecycle scopes,Aura.Core.Networking.Consistency.ConsistencyService? local=null,Aura.Core.Api.Settings.ISettingsApi? settings=null,Func<bool>? nativeUi=null)
        {
            this.views=views;this.service=service;this.scopes=scopes;this.nativeUi=nativeUi;
            panel=views.RegisterView(new ViewDefinition("RoomSync","1",ScopeKind.Lobby,
                new MountSpec(ViewSurface.FloatingDetail,ViewRect.Fill)),ctx=>!inline&&mode=="RoomComparison"?Render(ctx):new ViewComponent("Hidden",ComponentKind.Hidden),Click).Value;
            var gui=((IGuiSource)views).Gui;floating=(IGuiFloatingApi)gui;
            var original=panel;
            var check=gui.Register(new GuiEntry("RoomSync","MOD 一致性检查",1,"Check","RoomSync",Close).WithWideDetail(),ctx=>{
                panel=original;inline=false;mode="RoomComparison";management=false;
                if(!scopes.HasLocalPlayer)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"请选择本机玩家后再核对。");
                if(!jobRoom.Equals(ctx.Scope)||!SamePlayer)
                {
                    job=packageJob=null;jobRoom=ctx.Scope;jobPlayer=scopes.LocalPlayer;
                }
                shown=ctx.Scope;resources=confirm=false;selected.Clear();expandedKey=null;environment=false;return Compare(ctx.Scope);});
            if(!check.IsSuccess)throw new InvalidOperationException(check.Error.Message);
            tool=check.Value;
            if(local!=null&&settings!=null)RegisterRoomTools(gui,local,settings);
        }
        private void Close(){shown=null;preview=null;packages=null;pollResources=pollPackages=false;selected.Clear();confirm=false;expandedKey=null;environment=resourceEvidence=false;memberPage=0;seats.Clear();views.Refresh(panel);}
        internal void Tick()
        {
            if(jobPlayer.HasValue&&!SamePlayer)
            {
                jobPlayer=null;jobRoom=null;job=packageJob=null;
                if(shown.HasValue&&(inline||!floating.CloseDetail(mode=="LobbyStatus"?statusRoute!:tool,shown.Value).IsSuccess))Close();
                return;
            }
            if(shown.HasValue&&!inline&&mode=="LobbyStatus"&&System.Diagnostics.Stopwatch.GetTimestamp()>=nextPoll)
            {
                nextPoll=System.Diagnostics.Stopwatch.GetTimestamp()+System.Diagnostics.Stopwatch.Frequency/3;
                var state=ActiveSeats();
                if(!roster.SequenceEqual(state)){roster=state;views.Refresh(panel);}
            }
            if(!shown.HasValue || (!pollResources && !pollPackages) || System.Diagnostics.Stopwatch.GetTimestamp()<nextPoll)return;
            nextPoll=System.Diagnostics.Stopwatch.GetTimestamp()+System.Diagnostics.Stopwatch.Frequency/2;
            if(ReadProgress(false))views.Refresh(panel);
        }
        // Compare runs on open, submit, retry and recheck. Between comparisons only live jobs need polling.
        private bool ReadProgress(bool recheck)
        {
            bool changed=false;
            if(recheck) {pollResources=job!=null;pollPackages=packageJob!=null;}
            if(pollResources && job!=null)
            {
                var state=service.GetJob(job);
                pollResources=state.IsSuccess && state.Value.State==SyncJobState.Receiving;
                string current=state.IsSuccess
                    ? string.Join("|",state.Value.Id,state.Value.State,state.Value.ReceivedBytes,state.Value.ExpectedBytes,state.Value.Verified.Count,state.Value.Pending.Count,state.Value.Reason)
                    : "ERR:"+state.Error.Code+":"+state.Error.Message;
                changed|=current!=resourceProgress;
                resourceProgress=current;
            }
            if(pollPackages && packageJob!=null)
            {
                var state=service.GetPackageJob(packageJob);
                pollPackages=state.IsSuccess && state.Value.State==PackageSyncState.Running;
                string current=state.IsSuccess
                    ? state.Value.Id+"|"+state.Value.State+"|"+string.Join(";",state.Value.Items.Select(i=>i.Id+","+i.State+","+i.DesiredNativeEnabled+","+i.Reason))
                    : "ERR:"+state.Error.Code+":"+state.Error.Message;
                changed|=current!=packageProgress;
                packageProgress=current;
            }
            return changed;
        }
        private Result<Unit> Compare(ScopeRef lobby,string? notice=null)
        {
            comparisonQuery="";differencesOnly=false;summaryPage=0;summaryDetail=false;
            var plan=service.CompareSessionConfiguration(lobby);
            preview=plan.IsSuccess?plan.Value:null;
            packages=preview==null?null:new RoomPackageDetails(preview);
            seats.Clear();
            var window=nativeUi?.Invoke()==true?Witch.UI.UIManager.Instance?.GetUI<Witch.UI.Window.GameEntryUI>("GameEntryUI"):null;
            if(preview!=null&&window is not null&&window!=null&&window.isActiveAndEnabled)
                for(int i=1;i<=4;i++)
                {
                    var seat=window.transform.Find("Content/"+i+"P");
                    var id=seat?.Find("RoleParent/role")?.GetComponent<AnimatorRole>()?.InstanceId;
                    if(id==null||!preview.Room.Members.Contains(id))continue;
                    var label=seat!.Find("Bottom/Name/text")?.GetComponent<TMPro.TMP_Text>()?.text;
                    seats[id]=(i,string.IsNullOrWhiteSpace(label)||label==id?"":label!);
                }
            selected.Clear();
            confirm=false;
            expandedKey=null;
            environment=resourceEvidence=false;memberPage=0;
            status=plan.IsSuccess?notice??"":plan.Error.Code==CoreErrorCode.ScopeClosed?"尚未连接到房间，加入后可重新核对。":plan.Error.Message;
            ReadProgress(true);
            return views.Refresh(panel);
        }
        private ViewComponent Render(ViewContext ctx)
        {
            if(!shown.Equals(ctx.Scope)||!SamePlayer)return new ViewComponent("Room",ComponentKind.Hidden);
            if(!inline&&!management)return RenderSummary();
            if(mode!="RoomComparison")return RenderTools();
            PackageSyncJob? currentPackageJob=null;
            string? packageJobError=null;
            if(!resources && packageJob!=null)
            {
                var packageState=service.GetPackageJob(packageJob);
                if(packageState.IsSuccess)currentPackageJob=packageState.Value;
                else packageJobError=packageState.Error.Message;
            }
            SyncJob? currentResourceJob=null;
            string? resourceJobError=null;
            if(resources && job!=null)
            {
                var resourceState=service.GetJob(job);
                if(resourceState.IsSuccess)currentResourceJob=resourceState.Value;
                else resourceJobError=resourceState.Error.Message;
            }
            var room=preview?.Room;
            string[] pinned=room==null?Array.Empty<string>():new[]{room.Host,room.Local}.Distinct(StringComparer.Ordinal).ToArray();
            string[] others=room==null?Array.Empty<string>():room.Members.Except(pinned,StringComparer.Ordinal)
                .OrderBy(id=>seats.TryGetValue(id,out var seat)?seat.Slot:int.MaxValue).ThenBy(id=>id,StringComparer.Ordinal).ToArray();
            string[] people=pinned.Concat(others).ToArray();
            string Name(string id)
            {
                if(seats.TryGetValue(id,out var seat))return seat.Slot+"P"+(seat.Name.Length==0?"":" "+seat.Name);
                int index=Array.IndexOf(people,id);
                return index<0?"未记录":("成员 "+(index+1));
            }
            string Member(string id)=>Name(id)+(id==room?.Host?"（房主）":"")+(id==room?.Local?"（本机）":"");
            var header=new List<ViewComponent>{GuiControls.DetailHeader("RoomHeader",GuiControls.Heading("Title",inline?"联机检查":"版本与资源检查"),
                GuiControls.Action("Close","关闭"))};
            if(room!=null)
            {
                string identity=string.Join("　",pinned.Select(Member));
                header.Add(GuiControls.Label("Members",identity));
            }
            if(!confirm)header.Add(inline?RoomTabs():GuiControls.Segments("Tabs",
                GuiControls.Choice("Packages","发布包",!resources),GuiControls.Choice("Resources","受管资源",resources)));
            bool narrowed=!confirm&&(comparisonQuery.Length!=0||differencesOnly);
            bool hiddenSelection=false;
            void Filters(int count,int total)
            {
                if(confirm)return;
                header.Add(GuiControls.TableRow("ComparisonFilters",
                    GuiControls.Search("FindDifference",comparisonQuery,resources?"搜索资源、用途或来源":"搜索发布包或版本",resources?2:1),
                    GuiControls.CheckBox("OnlyDifferences","只看差异",differencesOnly),
                    narrowed?GuiControls.Action("ClearComparison","清空筛选  "+count+" / "+total):GuiControls.Label("ResultCount",count+" / "+total)));
                if(count==0&&total!=0)header.Add(GuiControls.Label("NoMatch","没有符合条件的项目。请清空搜索或取消筛选。"));
            }
            var body=new List<ViewComponent>();
            var footer=new List<ViewComponent>();
            if(preview!=null)
            {
                if(!resources)
                {
                    var details=packages!;
                    // Matrix row/name keys follow package keys, cells pair package key tokens with member IDs; actions stay on package keys.
                    var comparison=RoomComparison.Build(details,people);
                    var headCells=new List<ViewComponent>{GuiControls.Label("PkgHead/Name","发布包")};
                    int perPage=MemberColumns-pinned.Length;
                    int pages=Math.Max(1,(others.Length+perPage-1)/perPage);
                    memberPage=Math.Clamp(memberPage,0,pages-1);
                    var visibleMembers=pinned.Concat(others.Skip(perPage*memberPage).Take(perPage)).ToArray();
                    if(pages>1)
                        header.Add(GuiControls.TableRow("MemberPages",
                            GuiControls.Action("PrevMembers","上一组",memberPage>0),
                            GuiControls.Label("MemberPage",(memberPage+1)+" / "+pages),
                            GuiControls.Action("NextMembers","下一组",memberPage+1<pages)));
                    foreach(var member in visibleMembers)
                        headCells.Add(GuiControls.Label("PkgHead/Member/"+member,Member(member)));
                    headCells.Add(GuiControls.Label("PkgHead/Detail","依据"));
                    header.Add(GuiControls.TableRow("PkgHead",headCells.ToArray()));
                    if(comparison.Rows.Count==0)
                        body.Add(GuiControls.Label("NoPkg","当前成员清单中没有已上报的发布包"));
                    var matches=GuiDirectory.Filter(comparison.Rows.Where(x=>!differencesOnly||RoomComparison.HasDifference(x)),
                        comparisonQuery,x=>x.Name,x=>string.Join(" ",x.Cells.Select(c=>c.Caption)))
                        .OrderByDescending(RoomComparison.HasDifference).ToArray();
                    Filters(matches.Length,comparison.Rows.Count);
                    hiddenSelection=selected.Except(matches.Select(x=>x.Key)).Any();
                    if(hiddenSelection)body.Add(GuiControls.Action("RevealSelected","有已选发布包未显示，清空筛选后核对"));
                    foreach(var row in matches)
                    {
                        var cells=new List<ViewComponent>();
                        if(row.Entry.CanSelect)
                            cells.Add(GuiControls.CheckBox("Pick/"+row.Key,row.Name,selected.Contains(row.Key)));
                        else
                            cells.Add(GuiControls.Label("PkgName/"+row.Key,row.Name));
                        foreach(var cell in row.Cells.Where(c=>visibleMembers.Contains(c.Member)))
                            cells.Add(GuiControls.Label("PkgCell/"+RoomPackageDetails.KeyToken(row.Key)+"/"+cell.Member,cell.Caption));
                        cells.Add(GuiControls.Action("Detail/"+row.Key,expandedKey==row.Key?"收起依据":"查看依据"));
                        body.Add(GuiControls.TableRow("PkgRow/"+row.Key,cells.ToArray()));
                        if(expandedKey==row.Key)
                            details.AppendDetail(body,row.Entry,people,Member);
                    }
                    if(!details.HostReady || !details.LocalReady)
                        body.Add(GuiControls.Label("Wait","房主或本机清单尚未收齐，暂无法完成一致性核对"));
                    int systemIndex=0;
                    foreach(var difference in preview.Packages.Where(d=>d.Host==null&&d.Local==null))
                        body.Add(GuiControls.Label("SystemDiff/"+(systemIndex++),RoomPackageDetails.DifferenceKindText(difference.Kind)));
                    int unknownIndex=0;
                    foreach(string reason in preview.Unverified)
                        body.Add(GuiControls.Label("Unknown/"+(unknownIndex++),"待核实 · "+RoomPackageDetails.FormatUnverified(reason,Member)));
                    body.Add(GuiControls.Action("EnvDetail",environment?"收起运行环境依据":"查看运行环境依据"));
                    if(environment)
                        details.AppendEnvironmentEvidence(body,people,Member);
                    body.Add(GuiControls.Label("TargetScope","标为磁盘的版本只反映安装清单，进程版本未单独核实。若在游戏外换过包，请重启后重新核对。"));
                }
                else
                {
                    if(confirm)
                    {
                        int needed=preview.Resources.Count(item=>item.State==ResourceTransferState.Needed);
                        int verified=preview.Resources.Count(item=>item.State==ResourceTransferState.Verified);
                        body.Add(GuiControls.Label("Scope","本次待接收 "+needed+" 项，已核对 "+verified+" 项，暂不可同步 "+
                            (preview.Resources.Count-needed-verified)+" 项。个人设置、存档与草稿保存在本机。"));
                    }
                    if(preview.Resources.Count==0)
                        body.Add(GuiControls.Label("Empty","当前房间没有已登记的受管资源。"));
                    else
                    {
                        header.Add(GuiControls.TableRow("ResourceHead",
                            GuiControls.Label("ResourceHead/Source","来源"),GuiControls.Label("ResourceHead/Name","资源"),
                            GuiControls.Label("ResourceHead/Use","用途"),GuiControls.Label("ResourceHead/Policy","同步策略"),
                            GuiControls.Label("ResourceHead/State","本机状态")));
                        var captions=preview.Resources.Select(r=>GuiControls.ResourceTitle(r.Release,ctx.Language)).ToArray();
                        var duplicates=captions.GroupBy(c=>c,StringComparer.Ordinal).Where(group=>group.Count()>1)
                            .Select(group=>group.Key).ToHashSet(StringComparer.Ordinal);
                        var found=GuiDirectory.Filter(Enumerable.Range(0,preview.Resources.Count).Where(i=>
                            confirm||!differencesOnly||preview.Resources[i].State!=ResourceTransferState.Verified),
                            confirm?"":comparisonQuery,i=>captions[i],i=>preview.Resources[i].Release.Identity.Id.Provider.Value+" "+
                            Purpose(preview.Resources[i].Release.Descriptor)+" "+ResourceState(preview.Resources[i].State))
                            .OrderBy(i=>preview.Resources[i].State==ResourceTransferState.Verified).ToArray();
                        Filters(found.Length,preview.Resources.Count);
                        foreach(int r in found)
                        {
                            var item=preview.Resources[r];var release=item.Release;var identity=release.Identity;
                            string key="ResourceCell/"+r;
                            string name=captions[r]+(duplicates.Contains(captions[r])?" · "+identity.Version:"");
                            body.Add(GuiControls.TableRow("ResourceRow/"+r,
                                GuiControls.Label(key+"/Source",identity.Id.Provider.Value),
                                GuiControls.Label(key+"/Name",name),
                                GuiControls.Label(key+"/Use",Purpose(release.Descriptor)),
                                GuiControls.Label(key+"/Policy",release.Descriptor.Policy==ResourceSyncPolicy.SyncFromHost?"同步房主":"同步全员"),
                                GuiControls.Label(key+"/State",ResourceState(item.State))));
                            if(resourceEvidence)
                            {
                                string from=string.Join("、",item.Sources.Select(Member));
                                body.Add(GuiControls.Label(key+"/Evidence",identity.Id+" · "+identity.Version+
                                    (from.Length==0?"":"　提供者 "+from)+"\n"+identity.Sha256+
                                    (string.IsNullOrWhiteSpace(item.Reason)?"":"\n"+item.Reason)));
                            }
                        }
                    }
                    int unverifiedIndex=0;
                    foreach(string reason in preview.Unverified)
                        body.Add(GuiControls.Label("Unknown/"+(unverifiedIndex++),"待核实 · "+RoomPackageDetails.FormatUnverified(reason,Member)));
                }
            }
            if(!resources)
                RoomPackageDetails.AppendPackageJob(body,currentPackageJob,packageJobError,key=>packages?.PackageName(key)??RoomPackageDetails.DisplayKey(key));
            else
            {
                if(currentResourceJob!=null)
                {
                    string progress="资源 "+ResourceJobStateText(currentResourceJob.State)+" · "+currentResourceJob.ReceivedBytes+"/"+currentResourceJob.ExpectedBytes+" 字节";
                    if(resourceEvidence&&!string.IsNullOrWhiteSpace(currentResourceJob.Reason))progress+=" · "+currentResourceJob.Reason;
                    body.Add(GuiControls.Label("ResourceJob",progress));
                }
                else if(resourceJobError!=null)
                    body.Add(GuiControls.Label("ResourceJobErr",resourceJobError));
            }
            var actions=new List<ViewComponent>();
            bool receiving=currentResourceJob?.State==SyncJobState.Receiving;
            bool installing=currentPackageJob?.State==PackageSyncState.Running;
            if(!resources && packages!=null && packages.HasSelectable)
                actions.Add(GuiControls.Primary("Install","确认同步所选发布包（已选 "+selected.Count+" 项）",!installing&&selected.Count>0&&!hiddenSelection));
            if(resources && preview!=null && preview.Resources.Count!=0)
            {
                body.Insert(0,GuiControls.DetailDisclosure("ResourceEvidence","资源来源与依据",resourceEvidence));
                if(confirm)
                {
                    actions.Add(GuiControls.Action("Back","返回资源清单"));
                    actions.Add(GuiControls.Primary("Sync","确认同步已登记资源",!receiving));
                }
                else actions.Add(GuiControls.Primary("Preview",receiving?"接收中":"查看同步范围",!receiving));
            }
            if(!resources && currentPackageJob!=null && currentPackageJob.State==PackageSyncState.NeedsAttention &&
                currentPackageJob.Items.Any(item=>item.State==PackageItemState.Failed || item.State==PackageItemState.ManualInstallation))
                body.Add(GuiControls.ContextBar("RetryBundle",GuiControls.Label("FailedPackages","部分发布包失败或需手动安装"),GuiControls.Action("RetryPackages","重试这些包")));
            if(resources && currentResourceJob!=null && currentResourceJob.State==SyncJobState.Interrupted)
                body.Add(GuiControls.ContextBar("Resume",GuiControls.Label("FailedResources","资源接收已中断"),GuiControls.Action("RetryResources","继续接收")));
            if(!confirm)actions.Add(GuiControls.Action("Recheck","重新核对"));
            if(!inline&&!confirm)actions.Add(GuiControls.Action("Back","返回概览"));
            footer.Add(actions.Count==1?GuiControls.ContextBar("Buttons",GuiControls.Label("ProgressHint",
                installing?"正在安装发布包":receiving?"正在接收资源":""),actions[0]):GuiControls.Row("Buttons",actions.ToArray()));
            if(status.Length!=0)body.Insert(0,preview==null?GuiControls.ResultPanel("Status","暂时无法核对",status):GuiControls.Label("Status",status));
            return GuiControls.Detail("Room",GuiDetailLayout.Comparison,
                new ViewComponent("Header",ComponentKind.Column,children:header),
                GuiControls.List("Results",body),
                new ViewComponent("Footer",ComponentKind.Column,children:footer),narrowed?"ClearComparison":confirm?"Back":null,
                narrowed?"清空筛选":confirm?"返回资源清单":null);
        }
        private static string ResourceState(ResourceTransferState state)=>state switch{ResourceTransferState.Verified=>"已核对",ResourceTransferState.Needed=>"待接收",ResourceTransferState.Conflict=>"冲突",ResourceTransferState.MissingDependency=>"缺少依赖",_=>"待核实"};
        private static string ResourceJobStateText(SyncJobState state)=>state switch{SyncJobState.Receiving=>"接收中",SyncJobState.Completed=>"已完成",SyncJobState.Interrupted=>"已中断",SyncJobState.Cancelled=>"已取消",SyncJobState.RoomChanged=>"房间已变更",_=>state.ToString()};
        private static string Purpose(ResourceDescriptor data)
        {
            string[] uses=data.Usages.Select(u=>u.Use switch
            {
                ResourceUse.CardArtwork=>"卡面",ResourceUse.CardFrame=>"卡框",ResourceUse.CardSound=>"卡牌音效",
                ResourceUse.CardMaterial=>"卡牌材质",ResourceUse.BattleMusic=>"战斗音乐",ResourceUse.Voice=>"语音",
                ResourceUse.SkillScene or ResourceUse.CardScene or ResourceUse.MealScene or ResourceUse.LowHealthScene or ResourceUse.RouteStory=>"演出",
                ResourceUse.ModeCover or ResourceUse.ModeHighlight=>"模式封面",ResourceUse.BattlefieldBackdrop=>"战场背景",
                ResourceUse.MapNodeArtwork=>"地图图片",ResourceUse.Avatar or ResourceUse.SpiritAvatar or ResourceUse.FamiliarAvatar=>"头像",
                ResourceUse.BlessingIcon or ResourceUse.BuffIcon or ResourceUse.EnemyDictionaryIcon or ResourceUse.GuiEntryIcon or ResourceUse.ChoiceIcon=>"图标",
                ResourceUse.DynamicPortrait=>"动态立绘",ResourceUse.RoleSkin=>"角色外观",_=>"立绘"
            }).Distinct().ToArray();
            return uses.Length!=0?string.Join("、",uses):data.Kind switch
            {
                ResourceKind.CardDefinition or ResourceKind.CardEffect or ResourceKind.AuthoredCard=>"卡牌",
                ResourceKind.PixelEmoji=>"表情",ResourceKind.Skin=>"外观",ResourceKind.Audio=>"音频",
                ResourceKind.Image=>"图片",ResourceKind.Video=>"视频",ResourceKind.Text=>"文本",_=>"配套资源"
            };
        }
        private Result<Unit> Click(ViewContext ctx,ViewAction action)
        {
            if(!shown.Equals(ctx.Scope)||!SamePlayer)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"房间已改变。");
            if(action.Key=="Close")
            {
                if(!inline)return floating.CloseDetail(mode=="LobbyStatus"?statusRoute!:tool,ctx.Scope);
                ((IGuiSettingsDirectory)((IGuiSource)views).Gui).ReturnFromTool();
                return Result<Unit>.Success(Unit.Value);
            }
            if(!inline&&!(resources&&confirm&&action.Key=="Back"))
            {
                switch(action.Key)
                {
                    case "Manage":management=true;return Compare(ctx.Scope);
                    case "Differences":summaryPage=0;summaryDetail=true;return views.Refresh(panel);
                    case "Previous":summaryPage=Math.Max(0,summaryPage-1);return views.Refresh(panel);
                    case "Next":summaryPage++;return views.Refresh(panel);
                    case "BackSummary":case "Back":
                        if(management){management=false;confirm=false;selected.Clear();}else summaryDetail=false;
                        summaryPage=0;return views.Refresh(panel);
                }
            }
            if(inline&&!confirm&&action.Key is "ToLobby" or "ToSwitches" or "Packages" or "Resources")
            {
                string next=action.Key switch{"ToLobby"=>"LobbyStatus","ToSwitches"=>"ModSync",_=>"RoomComparison"};
                if(mode!=next)
                {
                    bool pending=selected.Count>0;
                    mode=next;resources=action.Key=="Resources";syncQuery="";
                    return Compare(ctx.Scope,pending?"已切换检查范围，原选择已清除。":null);
                }
                if(next!="RoomComparison")return Result<Unit>.Success(Unit.Value);
            }
            if(mode!="RoomComparison")return ToolInput(ctx.Scope,action.Key,action.Value);
            if(action.Key is "FindDifference" or "OnlyDifferences" or "RevealSelected" or "ClearComparison")
            {
                if(action.Key=="FindDifference")comparisonQuery=action.Value??"";
                else if(action.Key=="OnlyDifferences")differencesOnly=!differencesOnly;
                else{differencesOnly=false;comparisonQuery="";}
                expandedKey=null;return views.Refresh(panel);
            }
            if(action.Key=="Packages"||action.Key=="Resources"){comparisonQuery="";differencesOnly=false;resources=action.Key=="Resources";confirm=false;if(preview!=null)status="";return views.Refresh(panel);}
            if(action.Key=="Recheck")
            {
                bool hadPending=selected.Count>0||confirm;
                return Compare(ctx.Scope,hadPending?"已重新核对并清除原选择，请确认当前目标后重新选择":"");
            }
            if(resources)
            {
                if(action.Key=="ResourceEvidence"){resourceEvidence=!resourceEvidence;return views.Refresh(panel);}
                if((action.Key=="Preview"||action.Key=="Sync"||action.Key=="RetryResources")&&job!=null)
                {
                    var current=service.GetJob(job);
                    if(current.IsSuccess&&current.Value.State==SyncJobState.Receiving)
                    {
                        status="请等待本次资源接收结束。";
                        return views.Refresh(panel);
                    }
                }
                if(action.Key=="Back"||action.Key=="Preview"){confirm=action.Key=="Preview";return views.Refresh(panel);}
                if(action.Key=="RetryResources" && job!=null)
                {
                    var retried=service.RetryJob(job);
                    if(!retried.IsSuccess)
                    {
                        if(retried.Error.Code==CoreErrorCode.StaleRevision)
                        {
                            job=null;
                            return Compare(ctx.Scope,"资源清单已变化，请按新清单重新确认");
                        }
                        status=retried.Error.Message;return views.Refresh(panel);
                    }
                    return Compare(ctx.Scope);
                }
                if(action.Key=="Sync" && confirm && preview!=null)
                {
                    var request=service.RequestResourceSync(preview);
                    if(!request.IsSuccess)
                    {
                        if(request.Error.Code==CoreErrorCode.StaleRevision)
                            return Compare(ctx.Scope,"房间或清单已变化，已重置确认状态并重新核对，请重新确认");
                        status=request.Error.Message;return views.Refresh(panel);
                    }
                    job=request.Value.Id;confirm=false;
                    return Compare(ctx.Scope);
                }
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"当前不在受管资源页");
            }
            if(action.Key=="RetryPackages" && packageJob!=null)
            {
                var retried=service.RetryPackageJob(packageJob);
                if(!retried.IsSuccess)
                {
                    if(retried.Error.Code==CoreErrorCode.StaleRevision)
                    {
                        packageJob=null;
                        return Compare(ctx.Scope,"房间或清单已变化，请重新选择发布包。");
                    }
                    status=retried.Error.Message;return views.Refresh(panel);
                }
                return Compare(ctx.Scope);
            }
            if(action.Key=="PrevMembers"||action.Key=="NextMembers")
            {
                memberPage+=action.Key=="NextMembers"?1:-1;
                return views.Refresh(panel);
            }
            if(action.Key=="EnvDetail")
            {
                environment=!environment;
                if(environment)expandedKey=null;
                return views.Refresh(panel);
            }
            if(action.Key.StartsWith("Detail/",StringComparison.Ordinal))
            {
                string key=action.Key.Substring(7);
                expandedKey=expandedKey==key?null:key;
                environment=false;
                return views.Refresh(panel);
            }
            if(action.Key.StartsWith("Pick/",StringComparison.Ordinal))
            {
                string key=action.Key.Substring(5);
                if(packages==null || !packages.CanSelect(key))
                {
                    selected.Clear();
                    status="该发布包当前不可作为唯一同步目标，已清除无效选择";
                    return views.Refresh(panel);
                }
                if(!selected.Remove(key))selected.Add(key);
                status="";
                return views.Refresh(panel);
            }
            if(action.Key=="Install" && preview!=null && selected.Count>0)
            {
                if(packageJob!=null)
                {
                    var previous=service.GetPackageJob(packageJob);
                    if(previous.IsSuccess && previous.Value.State==PackageSyncState.Running)
                    {
                        status="请等待本次同步结束，再重新核对发布包";
                        return views.Refresh(panel);
                    }
                }
                if(packages==null || selected.Any(id=>!packages.CanSelect(id)))
                    return Compare(ctx.Scope,"原选择包含已失效项，已重新核对并清除选择，请重新确认");
                var request=service.RequestPackageSync(preview,selected.OrderBy(item=>item,StringComparer.Ordinal).ToArray(),true);
                if(!request.IsSuccess)
                {
                    if(request.Error.Code==CoreErrorCode.StaleRevision)
                        return Compare(ctx.Scope,"房间或清单已变化，原计划已失效并清除旧选择，请重新核对确认");
                    status=request.Error.Message;
                    return views.Refresh(panel);
                }
                packageJob=request.Value.Id;selected.Clear();
                return Compare(ctx.Scope);
            }
            return Compare(ctx.Scope);
        }
    }
}
