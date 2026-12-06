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
        private string filter="",message="";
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
            foreach(var pair in new[]{(ScopeKind.Runtime,ViewSurface.Menu),(ScopeKind.Lobby,ViewSurface.Lobby),(ScopeKind.Adventure,ViewSurface.Map),(ScopeKind.Battle,ViewSurface.BattleHud)})
            {
                var window=views.RegisterView(new ViewDefinition("Diagnostics"+pair.Item1,"1",pair.Item1,new MountSpec(ViewSurface.Overlay,
                    new ViewRect(.1f,.1f,.9f,.89f)),capturesInput:true),Render,Click);
                if(!window.IsSuccess)return Result<Unit>.Failure(window.Error);windows[pair.Item1]=window.Value;
                bool battle=pair.Item2==ViewSurface.BattleHud;
                var icon=views.RegisterView(new ViewDefinition("OpenDiagnostics"+pair.Item1,"1",pair.Item1,
                    new MountSpec(pair.Item2,battle?BattleHudButtons.Diagnostics:new ViewRect(.02f,.10f,.16f,.155f)),battle?BattleHudButtons.Theme:null),
                    c=>pair.Item1==ScopeKind.Lobby&&!tools.On(c.Scope,"LobbyHealth")?new ViewComponent("Hidden",ComponentKind.Hidden):
                        battle?BattleHudButtons.Button("诊断","运行诊断"):new ViewComponent("Open",ComponentKind.Button,"运行诊断"),(c,_)=>Open(c.Scope));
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
        private void Close(){opened=null;readOnly?.Dispose();readOnly=null;actions.Clear();pages.Clear();cursor=next=null;filter=message="";last=-1;}
        public void Dispose(){Close();watch?.Dispose();}
        private Result<Unit> Click(ViewContext ctx,ViewAction action)
        {
            if(!opened.Equals(ctx.Scope)||!actions.TryGetValue(action.Key,out var run))return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"诊断窗口已关闭。");
            run(action.Value);return views.Refresh(windows[ctx.Scope.Kind]);
        }
        private ViewComponent Button(string id,string text,Action click,bool enable=true)
        {if(enable)actions[id]=_=>click();return new ViewComponent(id,ComponentKind.Button,text,enabled:enable);}
        private static ViewComponent Text(string id,string text)=>new ViewComponent(id,ComponentKind.Text,text);
        private void ResetPage(){pages.Clear();cursor=next=null;last=-1;}
        private ViewComponent Render(ViewContext ctx)
        {
            if(!opened.Equals(ctx.Scope))return new ViewComponent("Hidden",ComponentKind.Hidden);
            actions.Clear();
            var rows=new List<ViewComponent>{Text("Title","运行诊断"),new ViewComponent("Tabs",ComponentKind.Row,children:new[]{
                Button("health","模块与资源",()=>{tab=Tab.Health;filter=message="";ResetPage();}),
                Button("log","本机日志",()=>{tab=Tab.Log;filter=message="";ResetPage();}),
                Button("views","可见控件",()=>{tab=Tab.Views;filter=message="";ResetPage();})})};
            if(tab!=Tab.Views)
            {
                actions["filter"]=v=>{filter=(v??"").Trim();ResetPage();};
                rows.Add(new ViewComponent("filter",ComponentKind.Input,filter,accessibleName:tab==Tab.Health?"按提供者 ID 查询":"按事件、提供者或操作编号筛选"));
            }
            message="";int index=0;
            if(tab==Tab.Health && !tools.On(ctx.Scope,"Health"))rows.Add(Text("Disabled","已关闭模块健康检查。"));
            else if(tab==Tab.Health)
            {
                var values=diagnostics.GetHealth(ctx.Scope,filter.Length==0?null:filter);
                if(!values.IsSuccess)message=values.Error.Message;
                else foreach(var v in values.Value)rows.Add(Text("item."+(++index),v.Provider+(v.Module.Length>0?"/"+v.Module:"")+"　"+Health(v.State)+"　"+v.Detail));
            }
            else if(tab==Tab.Views)
            {
                var values=diagnostics.InspectView(ctx.Scope);if(!values.IsSuccess)message=values.Error.Message;
                else foreach(var v in values.Value)rows.Add(Text("item."+(++index),v.Surface+"　"+v.Provider+"/"+v.Name+"　对象 "+v.Binding+"　绑定 "+v.Generation+"　来源修订 "+v.SourceRevision));
            }
            else
            {
                rows.Add(Text("FilePrefs", "文件最低级别、引擎来源与写盘间隔可在工具箱个人设置中调整。"));
                var page=diagnostics.QueryDiagnostics(ctx.Scope,cursor,filter,30);
                if(!page.IsSuccess)message=page.Error.Message;
                else
                {
                    var data=page.Value;last=data.Entries.Count;next=data.Cursor;
                    rows.Add(Text("journal",data.JournalStatus+(data.EarlierDiscarded?"　较早的内存记录已移出窗口":"")));
                    foreach(var v in data.Entries)rows.Add(Text("item."+(++index),v.Sequence+"　"+v.TimeUtc.ToLocalTime().ToString("HH:mm:ss")+"　"+v.Event+"　"+v.Provider+
                        (v.Operation.Length==0?"":"　操作 "+v.Operation)+"　"+v.Result));
                    rows.Add(new ViewComponent("Pages",ComponentKind.Row,children:new[]{Button("prev","上一页",()=>cursor=pages.Pop(),pages.Count>0),
                        Button("next","下一页",()=>{pages.Push(cursor);cursor=next;},last==30)}));
                }
            }
            if(index==0)rows.Add(Text("empty",message.Length>0?message:"当前范围没有匹配的记录。"));
            rows.Add(new ViewComponent("bottom",ComponentKind.Row,children:new[]{Button("refresh","刷新",()=>{}),Button("close","关闭",Close)}));
            return new ViewComponent("body",ComponentKind.Scroll,children:rows);
        }
        private static string Health(ModuleHealth state)=>state switch
        {ModuleHealth.Available=>"可用",ModuleHealth.Disabled=>"玩家已停用",ModuleHealth.Missing=>"未安装",ModuleHealth.Rejected=>"加载被拒绝",ModuleHealth.Degraded=>"部分可用",_=>"状态待核实"};
    }
}
