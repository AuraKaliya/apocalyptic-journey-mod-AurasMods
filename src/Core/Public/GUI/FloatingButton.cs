using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.GUI;

public enum GuiDockEdge { Left, Right }

/// <summary>A floating launcher on a native lobby, map or combat HUD. Tool entries address it by provider/local ID.</summary>
public sealed class GuiFloatingButtonSpec : GuiEntry
{
    public GuiDockEdge Dock {get;}
    public bool Movable {get;}
    public ViewSurface Host {get;}
    public GuiFloatingButtonSpec(string id,string title,string icon,GuiDockEdge dock=GuiDockEdge.Right,bool movable=true,int order=100,
        ViewSurface host=ViewSurface.Lobby,ScopeKind lifetime=ScopeKind.Lobby)
        :base(id,title,GuiArea.FloatingButton,lifetime,order)
    {Icon=icon;Dock=dock;Movable=movable;Host=host;}
}

/// <summary>Available on the session GUI service. A module can control only its own live registration.</summary>
public interface IGuiFloatingApi
{
    Result<Unit> SetExpanded(GuiRegistration button,ScopeRef room,bool expanded);
    Result<Unit> CloseDetail(GuiRegistration tool,ScopeRef room);
}
