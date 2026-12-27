using System;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;

namespace Aura.Core.GUI;

internal sealed partial class GuiCatalog
{
    // A lobby connection can outlive a run. The session survives departure, but
    // every change of authority (including returning to the same map) gets a new stage.
    internal sealed class ToolboxSession
    {
        internal (bool Right,float Height)? Dock;
    }

    internal sealed class ToolboxStage
    {
        internal readonly ToolboxSession Session;
        internal readonly ScopeRef Scope;
        internal readonly ScopeRef? Adventure;
        internal ViewSurface Host=>Scope.Kind switch
        {
            ScopeKind.Lobby=>ViewSurface.Lobby,
            ScopeKind.Battle=>ViewSurface.BattleHud,
            _=>ViewSurface.Map
        };
        internal ToolboxStage(ToolboxSession session,ScopeRef scope,ScopeRef? adventure)
        {Session=session;Scope=scope;Adventure=adventure;}
    }

    internal ToolboxStage? Toolbox {get;private set;}
    private (Item Reader,OwnerRef? Player)? resumeReader;
    internal Func<bool> ToolboxMode=null!;
    private bool toolboxEligible;

    // A save or remote identity can arrive after its lobby/adventure scope.
    internal bool RefreshToolboxMode()
    {
        if(Toolbox==null&&!scopes.HasKind(ScopeKind.Lobby)&&!scopes.HasKind(ScopeKind.Adventure))return false;
        if(toolboxEligible==ToolboxMode())return false;
        SyncToolbox();
        return true;
    }

    internal void SyncToolbox(ScopeChange? change=null)
    {
        if(change!=null&&!change.Scope.Owner.Equals(OwnerRef.System))return;
        toolboxEligible=ToolboxMode();
        if(!toolboxEligible)
        {
            Toolbox=null;
            if(Expanded?.Stage!=null)CollapseFloating();
            return;
        }
        var runs=scopes.Find(ScopeKind.Adventure,scopes.Root,OwnerRef.System);
        ScopeRef? run=runs.Count==1?runs[0]:null;
        ScopeRef? target=null;
        if(run.HasValue)
        {
            var battles=scopes.Find(ScopeKind.Battle,run.Value,OwnerRef.System);
            if(battles.Count<=1)target=battles.Count==1?battles[0]:run.Value;
        }
        else if(runs.Count==0&&(change==null||change.Scope.Kind==ScopeKind.Lobby))
        {
            var rooms=scopes.Find(ScopeKind.Lobby,scopes.Root,OwnerRef.System);
            if(rooms.Count==1)target=rooms[0];
        }
        var previous=Toolbox;
        if(previous==null?!target.HasValue:previous.Scope.Equals(target))return;
        bool continuing=previous!=null&&run.HasValue&&(!previous.Adventure.HasValue||previous.Adventure.Equals(run));
        Toolbox=target.HasValue?new ToolboxStage(continuing?previous!.Session:new ToolboxSession(),target.Value,run):null;
        if(Expanded is not {Stage:not null} open)return;
        if(!continuing||Toolbox==null){CollapseFloating();return;}

        // Revoke the old scope before notifying the provider. Reuse only readers,
        // never replay a map action, an expired registration, or a pinned HUD.
        if(Detail is {} detail)
            resumeReader=detail.Entry is GuiAdventureReader?(detail.Item,detailPlayer):null;
        Expanded=new Route(open.Item,new GuiContext(Toolbox.Scope,"",""),Toolbox);
        CloseFloatingDetail();
        FloatingChanged();
    }

    internal void ResumeReader(Route launcher,Route[] tools)
    {
        if(resumeReader is not {} pending||launcher.Stage==null||Expanded?.Stage!=launcher.Stage||
            Detail!=null||InputBusy?.Invoke()==true)return;
        resumeReader=null;
        var tool=tools.FirstOrDefault(t=>t.Item==pending.Reader&&t.Stage==launcher.Stage);
        if(tool==null||!pending.Player.Equals(tool.Item.Owner.HasLocalPlayer?tool.Item.Owner.LocalPlayer:(OwnerRef?)null))return;
        var result=ToggleTool(tool);
        if(!result.IsSuccess)Diag.For(log,"gui.entry.unavailable")?.Write(("provider",tool.Item.Owner.Provider),
            ("view",tool.Entry.Id),("scope",tool.Context.Scope.InstanceId),("reason",result.Error.Message));
    }
}
