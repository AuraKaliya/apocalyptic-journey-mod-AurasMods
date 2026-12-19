using System;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.GUI;

/// <summary>Zero hides the badge. A positive count marks actionable items. Hint defaults to the title.</summary>
public sealed class GuiEntryState
{
    public string Hint {get;}
    public string DisabledReason {get;}
    public int Count {get;}
    public string Icon {get;}
    public string Caption {get;}
    public bool Enabled=>DisabledReason.Length==0;
    public GuiEntryState(string hint="",int count=0,string disabledReason="",string caption="",string icon="")
    {Icon=icon??"";Hint=hint??"";Count=Math.Max(0,count);DisabledReason=disabledReason??"";Caption=caption??"";}
}

/// <summary>MapTopBar inherits the native button. MapAction is a temporary, labelled action below it.
/// Visibility is supplied to Register. Icons use provider/resource identifiers.</summary>
public sealed class GuiMapEntry : GuiEntry
{
    public GuiMapEntry(string id,string title,string icon,int order=100,Func<GuiContext,GuiEntryState>? state=null,
        GuiArea area=GuiArea.MapTopBar,ViewTheme? theme=null):base(id,title,area,ScopeKind.Adventure,order,theme:theme)
    {
        if(area!=GuiArea.MapTopBar&&area!=GuiArea.MapAction)throw new ArgumentOutOfRangeException(nameof(area));
        Icon=icon??"";State=state;
    }
}

/// <summary>An adventure tool either invokes a scoped action or opens a registered FloatingDetail view.
/// Close ends the view session. Other providers may target a different registered map launcher.</summary>
public sealed class GuiMapTool : GuiEntry
{
    /// <summary>Allows a record reader to remain accessible on ordinary adventure browsing pages.</summary>
    public bool Browsing {get;private set;}
    public GuiMapTool WithBrowsing()
    {
        if(DetailView==null)throw new System.InvalidOperationException("Browsing requires a detail view.");
        var copy=(GuiMapTool)MemberwiseClone();copy.Browsing=true;return copy;
    }
    public const string DefaultToolbar="Core/MapToolbox";
    public GuiMapTool(string id,string title,int order,string icon,Func<GuiContext,GuiEntryState>? state=null,string toolbar=DefaultToolbar)
        :base(id,title,GuiArea.Toolbox,ScopeKind.Adventure,order)
    {Icon=icon;Toolbar=toolbar;State=state;}
    public GuiMapTool(string id,string title,int order,string icon,string detail,Action close,
        Func<GuiContext,GuiEntryState>? state=null,string toolbar=DefaultToolbar)
        :base(id,title,order,icon,detail,close,toolbar,ScopeKind.Adventure){State=state;}
}
