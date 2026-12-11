using Aura.Core.Api.GUI;
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking.Consistency;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Presentation
{
    internal sealed class RoomConsistencyPanel
    {
        private readonly IViewApi views;
        private readonly IRoomConsistencyApi service;
        private readonly ViewRegistration panel;
        private readonly IGuiFloatingApi floating;
        private readonly GuiRegistration tool;
        private ScopeRef? shown,jobRoom;
        private bool resources,confirm;
        private ConsistencyPlan? preview;
        private RoomPackageDetails? packages;
        private string? job;
        private string? packageJob;
        private string? expandedKey;
        private readonly HashSet<string> selected=new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string,(int Slot,string Name)> seats=new(StringComparer.Ordinal);
        private string status="";
        private long nextPoll;
        private bool pollResources,pollPackages;
        private string resourceProgress="",packageProgress="";

        internal RoomConsistencyPanel(IViewApi views,IRoomConsistencyApi service)
        {
            this.views=views;this.service=service;
            panel=views.RegisterView(new ViewDefinition("RoomSync","1",ScopeKind.Lobby,
                new MountSpec(ViewSurface.FloatingDetail,ViewRect.Fill)),Render,Click).Value;
            var gui=((IGuiSource)views).Gui;floating=(IGuiFloatingApi)gui;
            var check=gui.Register(new GuiEntry("RoomSync","版本与资源检查",30,"settings","RoomSync",Close),ctx=>{
                if(!jobRoom.Equals(ctx.Scope)){job=packageJob=null;jobRoom=ctx.Scope;}
                shown=ctx.Scope;resources=confirm=false;selected.Clear();expandedKey=null;return Compare(ctx.Scope);});
            if(!check.IsSuccess)throw new InvalidOperationException(check.Error.Message);
            tool=check.Value;
        }
        private void Close(){shown=null;preview=null;packages=null;pollResources=pollPackages=false;selected.Clear();confirm=false;expandedKey=null;views.Refresh(panel);}
        private static ViewComponent Button(string key,string text,bool enabled=true)=>new ViewComponent(key,ComponentKind.Button,text,enabled:enabled);
        private static ViewComponent Label(string key,string text)=>new ViewComponent(key,ComponentKind.Text,text);
        internal void Tick()
        {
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
            var plan=service.CompareSessionConfiguration(lobby);
            preview=plan.IsSuccess?plan.Value:null;
            packages=preview==null?null:new RoomPackageDetails(preview);
            seats.Clear();
            var window=Witch.UI.UIManager.Instance?.GetUI<Witch.UI.Window.GameEntryUI>("GameEntryUI");
            if(preview!=null&&window!=null&&window.isActiveAndEnabled)
                for(int i=1;i<=4;i++)
                {
                    var seat=window.transform.Find("Content/"+i+"P");
                    var id=seat?.Find("RoleParent/role")?.GetComponent<AnimatorRole>()?.InstanceId;
                    if(id==null||!preview.Room.Members.Contains(id))continue;
                    var label=seat!.Find("Bottom/Name/text")?.GetComponent<TMPro.TMP_Text>()?.text;
                    seats[id]=(i,string.IsNullOrWhiteSpace(label)?id:label!);
                }
            selected.Clear();
            confirm=false;
            expandedKey=null;
            status=!plan.IsSuccess?plan.Error.Message:(notice??"");
            ReadProgress(true);
            return views.Refresh(panel);
        }
        private ViewComponent Render(ViewContext ctx)
        {
            if(!shown.Equals(ctx.Scope))return new ViewComponent("Room",ComponentKind.Hidden);
            var lines=new List<ViewComponent>();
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
            if(preview!=null)
            {
                var room=preview.Room;
                var people=room.Members.OrderBy(id=>seats.TryGetValue(id,out var seat)?seat.Slot:int.MaxValue).ThenBy(id=>id,StringComparer.Ordinal).ToArray();
                string Member(string id)=>(seats.TryGetValue(id,out var seat)?seat.Slot+"P "+seat.Name:id)+(id==room.Host?"（房主）":"")+(id==room.Local?"（本机）":"");
                lines.Add(Label("Members",string.Join("　",people.Select(Member))));
                int i=0;
                if(!resources)
                {
                    packages!.AppendPackageTab(lines,people,Member,selected,expandedKey,currentPackageJob?.State==PackageSyncState.Running);
                }
                else
                {
                    if(confirm)lines.Add(Label("Scope","本次仅处理下列已登记的发布资源。个人设置、存档与草稿保存在本机。"));
                    foreach(var item in preview.Resources)
                        lines.Add(Label("Resource"+i++,item.Release.Identity.Id+" · "+item.Release.Identity.Version+" · "+
                            (item.Release.Descriptor.Policy==Api.Content.ResourceSyncPolicy.SyncFromHost?"同步主机":"同步所有")+" · "+ResourceState(item.State)+" "+item.Reason));
                    if(preview.Resources.Count==0)lines.Add(Label("Empty","当前房间没有已登记的受管资源。"));
                    else if(confirm){lines.Add(Button("Back","返回资源清单"));lines.Add(Button("Sync","确认同步已登记资源"));}
                    else lines.Add(Button("Preview","查看同步范围"));
                    foreach(string reason in preview.Unverified)lines.Add(Label("Unknown"+i++,RoomPackageDetails.FormatUnverified(reason,Member)));
                }
            }
            if(!resources)
            {
                RoomPackageDetails.AppendPackageJob(lines,currentPackageJob,packageJobError);
                if(currentPackageJob?.State==PackageSyncState.NeedsAttention && currentPackageJob.Items.Any(item=>item.State==PackageItemState.Failed || item.State==PackageItemState.ManualInstallation))
                    lines.Add(Button("RetryPackages","重试上次提交中失败或需手动处理的包"));
            }
            else
            {
                if(currentResourceJob!=null)
                    lines.Add(Label("ResourceJob","资源 "+currentResourceJob.State+" · "+currentResourceJob.ReceivedBytes+"/"+currentResourceJob.ExpectedBytes+" 字节 · "+currentResourceJob.Reason));
                else if(resourceJobError!=null)
                    lines.Add(Label("ResourceJobErr",resourceJobError));
                if(currentResourceJob!=null && currentResourceJob.State==SyncJobState.Interrupted)
                    lines.Add(Button("RetryResources","继续接收剩余资源"));
            }
            if(status.Length!=0)lines.Add(Label("Status",status));
            var toolbar=new ViewComponent("Buttons",ComponentKind.Row,children:new[]{
                Button("Packages","发布包"),Button("Resources","受管资源"),Button("Recheck","重新核对"),Button("Close","关闭")});
            return new ViewComponent("Room",ComponentKind.Column,children:new[]{Label("Title","版本与资源检查"),toolbar,new ViewComponent("Results",ComponentKind.Scroll,children:lines)});
        }
        private static string ResourceState(ResourceTransferState state)=>state switch{ResourceTransferState.Verified=>"已核对",ResourceTransferState.Needed=>"待接收",ResourceTransferState.Conflict=>"冲突",ResourceTransferState.MissingDependency=>"缺少依赖",_=>"待核实"};
        private Result<Unit> Click(ViewContext ctx,ViewAction action)
        {
            if(!shown.Equals(ctx.Scope))return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"房间已改变。");
            if(action.Key=="Close")return floating.CloseDetail(tool,ctx.Scope);
            if(action.Key=="Packages"||action.Key=="Resources"){resources=action.Key=="Resources";confirm=false;if(preview!=null)status="";return views.Refresh(panel);}
            if(action.Key=="Recheck")
            {
                bool hadPending=selected.Count>0||confirm;
                return Compare(ctx.Scope,hadPending?"已重新核对并清除原选择，请确认当前目标后重新选择":"");
            }
            if(resources)
            {
                if(action.Key=="Back"||action.Key=="Preview"){confirm=action.Key=="Preview";return views.Refresh(panel);}
                if(action.Key=="RetryResources" && job!=null)
                {
                    var retried=service.RetryJob(job);
                    if(!retried.IsSuccess)
                    {
                        if(retried.Error.Code==CoreErrorCode.StaleRevision)
                            return Compare(ctx.Scope,"资源清单已变化，请按新清单重新确认");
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
                        return Compare(ctx.Scope,"房间或清单已变化，请重新核对后选择（"+retried.Error.Message+"）");
                    status=retried.Error.Message;return views.Refresh(panel);
                }
                return Compare(ctx.Scope);
            }
            if(action.Key.StartsWith("Detail/",StringComparison.Ordinal))
            {
                string key=action.Key.Substring(7);
                expandedKey=expandedKey==key?null:key;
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
