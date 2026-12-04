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
        private ScopeRef? shown;
        private ConsistencyPlan? preview;
        private string? job;
        private string? packageJob;
        private readonly HashSet<string> selected=new HashSet<string>(StringComparer.Ordinal);
        private string status="";
        private long nextPoll;
        private string progress="";

        internal RoomConsistencyPanel(IViewApi views,IRoomConsistencyApi service)
        {
            this.views=views;this.service=service;
            panel=views.RegisterView(new ViewDefinition("RoomSync","1",ScopeKind.Lobby,
                new MountSpec(ViewSurface.Overlay,new ViewRect(.16f,.1f,.84f,.9f)),capturesInput:true),Render,Click).Value;
            views.RegisterView(new ViewDefinition("OpenRoomSync","1",ScopeKind.Lobby,
                new MountSpec(ViewSurface.Lobby,new ViewRect(.74f,.025f,.98f,.095f))),
                _=>Button("Open","版本与资源检查"),(ctx,_)=>{shown=ctx.Scope;job=null;packageJob=null;selected.Clear();return Compare(ctx.Scope);});
        }
        private static ViewComponent Button(string key,string text,bool enabled=true)=>new ViewComponent(key,ComponentKind.Button,text,enabled:enabled);
        private static ViewComponent Label(string key,string text)=>new ViewComponent(key,ComponentKind.Text,text);
        internal void Tick()
        {
            if(!shown.HasValue || (job==null && packageJob==null) || System.Diagnostics.Stopwatch.GetTimestamp()<nextPoll)return;
            nextPoll=System.Diagnostics.Stopwatch.GetTimestamp()+System.Diagnostics.Stopwatch.Frequency/2;
            string current=ReadProgress();
            if(current==progress)return;
            progress=current;status=current;views.Refresh(panel);
        }
        private string ReadProgress()
        {
            var messages=new List<string>();
            if(job!=null)
            {
                var state=service.GetJob(job);
                messages.Add(state.IsSuccess?"资源 "+state.Value.State+" · "+state.Value.ReceivedBytes+"/"+state.Value.ExpectedBytes+" 字节 · "+state.Value.Reason:state.Error.Message);
            }
            if(packageJob!=null)
            {
                var state=service.GetPackageJob(packageJob);
                messages.Add(state.IsSuccess?string.Join("，",state.Value.Items.Select(i=>i.Id+" · "+i.State+" "+i.Reason)):state.Error.Message);
            }
            return string.Join("  ",messages);
        }
        private Result<Unit> Compare(ScopeRef lobby)
        {
            var plan=service.CompareSessionConfiguration(lobby);
            preview=plan.IsSuccess?plan.Value:null;
            if(preview!=null)selected.RemoveWhere(id=>!preview.Packages.Any(p=>p.Id==id));
            status=plan.IsSuccess?"":plan.Error.Message;
            if(job!=null || packageJob!=null)progress=status=ReadProgress();
            return views.Refresh(panel);
        }
        private ViewComponent Render(ViewContext ctx)
        {
            if(!shown.Equals(ctx.Scope))return new ViewComponent("Room",ComponentKind.Hidden);
            var lines=new List<ViewComponent>();
            if(preview!=null)
            {
                var names=preview.Room.Received.Select(m=>m.Member+" · Core "+m.RunningCore);
                lines.Add(Label("Members","房间成员 "+string.Join("，",names)));
                lines.Add(Label("Packages","发布包差异 · "+preview.Packages.Count));
                int i=0;
                foreach(var difference in preview.Packages)
                    lines.Add(Label("Package"+(++i),difference.Id+" · "+difference.Reason));
                foreach(string id in preview.Packages.Where(p=>p.Host!=null).Select(p=>p.Id).Distinct().OrderBy(p=>p,StringComparer.Ordinal))
                    lines.Add(Button("Pick/"+id,(selected.Contains(id)?"☑ ":"☐ ")+id));
                if(preview.Packages.Count>0)lines.Add(Button("Install","确认同步所选发布包",selected.Count>0));
                foreach(string reason in preview.Unverified)lines.Add(Label("Unknown"+(++i),reason));
                lines.Add(Label("Resources","受管发布资源 · "+preview.Resources.Count));
                foreach(var item in preview.Resources)
                    lines.Add(Label("Resource"+(++i),item.Release.Identity.Id+" · "+item.Release.Identity.Version+" · "+
                        (item.Release.Descriptor.Policy==Api.Content.ResourceSyncPolicy.SyncFromHost?"同步主机":"同步所有")+" · "+item.State+" "+item.Reason));
            }
            if(status.Length!=0)lines.Add(Label("Status",status));
            if(job!=null && service.GetJob(job) is { IsSuccess:true } resource && resource.Value.State==SyncJobState.Interrupted)
                lines.Add(Button("RetryResources","继续接收剩余资源"));
            if(packageJob!=null && service.GetPackageJob(packageJob) is { IsSuccess:true } packages && packages.Value.Items.Any(i=>i.State==PackageItemState.Failed || i.State==PackageItemState.ManualInstallation))
                lines.Add(Button("RetryPackages","重新核实并重试所选包"));
            var toolbar=new ViewComponent("Buttons",ComponentKind.Row,children:new[]{
                Button("Recheck","重新核对"),Button("Sync","同步已登记资源",preview!=null),Button("Close","关闭")});
            return new ViewComponent("Room",ComponentKind.Column,children:new[]{toolbar,new ViewComponent("Results",ComponentKind.Scroll,children:lines)});
        }
        private Result<Unit> Click(ViewContext ctx,ViewAction action)
        {
            if(!shown.Equals(ctx.Scope))return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"房间已改变。");
            if(action.Key=="Close"){shown=null;preview=null;job=null;return views.Refresh(panel);}
            if(action.Key=="RetryResources" && job!=null)
            {
                var retried=service.RetryJob(job);
                if(!retried.IsSuccess){status=retried.Error.Message;return views.Refresh(panel);}
            }
            if(action.Key=="RetryPackages" && packageJob!=null)
            {
                var retried=service.RetryPackageJob(packageJob);
                if(!retried.IsSuccess){status=retried.Error.Message;return views.Refresh(panel);}
            }
            if(action.Key.StartsWith("Pick/",StringComparison.Ordinal))
            {
                string id=action.Key.Substring(5);
                if(!selected.Remove(id))selected.Add(id);
                return views.Refresh(panel);
            }
            if(action.Key=="Install" && preview!=null && selected.Count>0)
            {
                var request=service.RequestPackageSync(preview,selected.ToArray(),true);
                if(!request.IsSuccess){status=request.Error.Message;return views.Refresh(panel);}
                packageJob=request.Value.Id;selected.Clear();
            }
            if(action.Key=="Sync" && preview!=null)
            {
                var request=service.RequestResourceSync(preview);
                if(!request.IsSuccess){status=request.Error.Message;return views.Refresh(panel);}
                job=request.Value.Id;
            }
            return Compare(ctx.Scope);
        }
    }
}
