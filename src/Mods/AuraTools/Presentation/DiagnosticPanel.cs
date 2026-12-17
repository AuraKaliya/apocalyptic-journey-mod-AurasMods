using Aura.Core.Api.GUI;
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation
{
    internal sealed class DiagnosticPanel:IDisposable
    {
        private enum Tab { Health,Log,Views }
        private readonly IRuntimeDiagnosticsApi diagnostics;
        private readonly IViewApi views;
        private readonly IChoiceApi choices;
        private readonly IScopeLifecycle scopes;
        private readonly Dictionary<string,Action<string?>> actions=new Dictionary<string,Action<string?>>(StringComparer.Ordinal);
        private readonly Stack<DiagnosticCursor?> pages=new Stack<DiagnosticCursor?>();
        private readonly Dictionary<ScopeKind,ViewRegistration> windows=new Dictionary<ScopeKind,ViewRegistration>();
        private IDisposable? watch,readOnly;
        private ScopeRef? opened;
        private Tab tab;
        private string filter="",message="",selected="";
        private DiagnosticCursor? cursor,next;
        private long last=-1;
        private readonly ToolPreferences tools;
        internal DiagnosticPanel(ICoreSession session,ToolPreferences tools)
        {
            this.tools=tools;
            diagnostics=session.GetService<IRuntimeDiagnosticsApi>().Value;views=session.GetService<IViewApi>().Value;
            scopes=session.GetService<IScopeLifecycle>().Value;choices=session.GetService<IChoiceApi>().Value;
        }
        internal Result<Unit> Register()
        {
            var gui=((IGuiSource)views).Gui;
            foreach(var kind in new[]{ScopeKind.Runtime,ScopeKind.Lobby,ScopeKind.Adventure,ScopeKind.Battle})
            {
                var window=views.RegisterView(new ViewDefinition("Diagnostics"+kind,"2",kind,new MountSpec(ViewSurface.SettingsDetail,
                    ViewRect.Fill),GuiControls.SettingsTheme,GuiWindowKind.Native),Render,Click);
                if(!window.IsSuccess)return Result<Unit>.Failure(window.Error);windows[kind]=window.Value;
                var icon=gui.Register(new GuiEntry("Diagnostics"+kind,kind switch {
                    ScopeKind.Lobby=>"房间诊断",ScopeKind.Adventure=>"本局诊断",ScopeKind.Battle=>"本场诊断",_=>"运行诊断"},
                    GuiArea.Settings,_=>{Close();views.Refresh(windows[kind]);},true,kind,90,"高级与诊断","Diagnostics"+kind),c=>Open(c.Scope),
                    c=>kind!=ScopeKind.Lobby||tools.On(c.Scope,"LobbyHealth"));
                if(!icon.IsSuccess)return Result<Unit>.Failure(icon.Error);
            }
            var sub=scopes.Observe(change=>{if(change.Kind==ScopeChangeKind.Closed&&opened.Equals(change.Scope))Close();});
            if(!sub.IsSuccess)return Result<Unit>.Failure(sub.Error);watch=sub.Value;return Result<Unit>.Success(Unit.Value);
        }
        private Result<Unit> Open(ScopeRef scope)
        {
            Close();if(choices.HasPendingInput)
            {
                var guard=choices.OpenReadOnly(scope);if(!guard.IsSuccess)return Result<Unit>.Failure(guard.Error);readOnly=guard.Value;
            }
            opened=scope;tab=Tab.Health;return views.Refresh(windows[scope.Kind]);
        }
        private void Close(){selected="";opened=null;readOnly?.Dispose();readOnly=null;actions.Clear();pages.Clear();cursor=next=null;filter=message="";last=-1;}
        public void Dispose(){Close();watch?.Dispose();}
        private Result<Unit> Click(ViewContext ctx,ViewAction action)
        {
            if(!opened.Equals(ctx.Scope)||!actions.TryGetValue(action.Key,out var run))return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"诊断窗口已关闭。");
            run(action.Value);return views.Refresh(windows[ctx.Scope.Kind]);
        }
        private ViewComponent Button(string id,string text,Action click,bool enable=true)
        {if(enable)actions[id]=_=>click();return new ViewComponent(id,ComponentKind.Button,text,enabled:enable);}
        private static ViewComponent Text(string id,string text)=>new ViewComponent(id,ComponentKind.Text,text);
        private void ResetPage(){selected="";pages.Clear();cursor=next=null;last=-1;}
        private ViewComponent Render(ViewContext ctx)
        {
            if(!opened.Equals(ctx.Scope))return new ViewComponent("Hidden",ComponentKind.Hidden);
            actions.Clear();
            var rows=new List<ViewComponent>();
            int index=0;
            var inspection=new List<ViewComponent>();
            void Inspect(string identity,string title,string summary,string detail)
            {
                string key="item."+(++index);
                var active=selected==identity;
                rows.Add(Button(key,title+(summary.Length==0?"":"\n"+summary),()=>selected=identity)
                    .WithAction(GuiActionRole.Choice,active));
                if(!active||inspection.Count>0)return;
                inspection.Add(GuiControls.Section("SelectedTitle",title));
                if(summary.Length!=0)inspection.Add(Text("SelectedSummary",summary));
                if(detail.Length!=0)inspection.Add(Text("SelectedDetail",detail));
            }
            ViewComponent SwitchTab(string key,string caption,Tab nextTab)=>
                Button(key,caption,()=>{tab=nextTab;filter=message="";ResetPage();}).WithAction(GuiActionRole.Choice,tab==nextTab);
            var header=new List<ViewComponent>{
                GuiControls.DetailHeader("DiagnosticHeader",GuiControls.Heading("Title",ctx.Scope.Kind switch{
                    ScopeKind.Lobby=>"房间诊断",ScopeKind.Adventure=>"本局诊断",ScopeKind.Battle=>"本场诊断",_=>"MOD 健康检查"}),
                    Button("close","关闭",()=>((IGuiSettingsDirectory)((IGuiSource)views).Gui).ReturnFromTool())),
                GuiControls.Segments("Tabs",SwitchTab("health","模块与资源",Tab.Health),
                    SwitchTab("log","本机日志",Tab.Log),SwitchTab("views","可见控件",Tab.Views))};
            if(tab!=Tab.Views)
            {
                actions["filter"]=v=>{filter=(v??"").Trim();ResetPage();};
                header.Add(GuiControls.Search("filter",filter,tab==Tab.Health?"按提供者 ID 查询":"按类别、等级、系统、模块、事件、追踪或操作编号筛选"));
            }
            message="";
            if(tab==Tab.Health && !tools.On(ctx.Scope,"Health"))rows.Add(Text("Disabled","已关闭模块健康检查。"));
            else if(tab==Tab.Health)
            {
                var values=diagnostics.GetHealth(ctx.Scope,filter.Length==0?null:filter);
                if(!values.IsSuccess)message=values.Error.Message;
                else foreach(var v in values.Value.OrderBy(v=>v.State==ModuleHealth.Available?2:v.State==ModuleHealth.Disabled?1:0)){
                    var name=v.Provider+(v.Module.Length>0?"/"+v.Module:"");
                    Inspect(name,name,Health(v.State),v.Detail);
                }
            }
            else if(tab==Tab.Views)
            {
                var values=diagnostics.InspectView(ctx.Scope);if(!values.IsSuccess)message=values.Error.Message;
                else foreach(var v in values.Value)Inspect(v.Provider+"/"+v.Name+"/"+v.Binding,
                    v.Provider+" · "+v.Name,v.Surface.ToString(),"对象 "+v.Binding+"　绑定 "+v.Generation+"　来源修订 "+v.SourceRevision);
            }
            else
            {
                rows.Add(Text("FilePrefs", "在个人设置中调整日志模式、追踪范围与写盘策略。"));
                var page=diagnostics.QueryDiagnostics(ctx.Scope,cursor,filter,30);
                if(!page.IsSuccess)message=page.Error.Message;
                else
                {
                    var data=page.Value;last=data.Entries.Count;next=data.Cursor;
                    rows.Add(Text("journal",data.JournalStatus+(data.EarlierDiscarded?"　较早的内存记录已移出窗口":"")));
                    foreach(var v in data.Entries)Inspect(v.Sequence.ToString(),v.Event,v.TimeUtc.ToLocalTime().ToString("HH:mm:ss")+"　"+v.Level+" · "+v.Category,
                        v.Sequence+"　"+v.Provider+
                        (v.Module.Length==0?"":"/"+v.Module)+(v.Trace.Length==0?"":"　追踪 "+v.Trace)+
                        (v.Operation.Length==0?"":"　操作 "+v.Operation)+"　"+v.Result);
                    rows.Add(new ViewComponent("Pages",ComponentKind.Row,children:new[]{Button("prev","上一页",()=>cursor=pages.Pop(),pages.Count>0),
                        Button("next","下一页",()=>{pages.Push(cursor);cursor=next;},last==30)}));
                }
            }
            if(index==0)rows.Add(Text("empty",message.Length>0?message:"当前范围没有匹配的记录。"));
            ViewComponent body=GuiControls.List("body",rows);
            if(index!=0)
            {
                if(inspection.Count==0)inspection.Add(GuiControls.Section("Overview",tab switch{
                    Tab.Log=>"本页日志",Tab.Views=>"当前界面",_=>"模块与资源"}) );
                if(inspection.Count==1)inspection.Add(Text("Total",index+" 项"));
                body=GuiControls.DetailSplit("DiagnosticPanes",body,GuiControls.List("Inspection",inspection),.42f);
            }
            return GuiControls.Detail("Diagnostic",GuiDetailLayout.Records,
                new ViewComponent("Header",ComponentKind.Column,children:header),body,
                GuiControls.Row("bottom",Button("refresh","刷新",()=>{})),"close");
        }
        private static string Health(ModuleHealth state)=>state switch
        {ModuleHealth.Available=>"可用",ModuleHealth.Disabled=>"玩家已停用",ModuleHealth.Missing=>"未安装",ModuleHealth.Rejected=>"加载被拒绝",ModuleHealth.Degraded=>"部分可用",_=>"状态待核实"};
    }
}
