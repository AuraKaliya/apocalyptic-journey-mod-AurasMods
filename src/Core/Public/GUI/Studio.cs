using System;
using System.Collections.Generic;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.GUI;

/// <summary>A document window keeps its tool palette and inspector independent of the center canvas.</summary>
public static partial class GuiControls
{
    public static ViewComponent Studio(string key,ViewComponent? left,ViewComponent center,ViewComponent? right)
    {
        var panes=new List<ViewComponent>();
        if(left!=null)panes.Add(left);
        panes.Add(center??throw new ArgumentNullException(nameof(center)));
        if(right!=null)panes.Add(right);
        return new ViewComponent(key,ComponentKind.Row,children:panes,
            resource:"gui.studio"+(left==null?"":"L")+(right==null?"":"R"));
    }

    /// <summary>Commands are measured from their captions. A text cell occupies the remaining width.</summary>
    public static ViewComponent Toolbar(string key,params ViewComponent[] controls)=>
        new(key,ComponentKind.Row,children:controls,resource:"gui.toolbar");

    public static ViewComponent ToolStrip(string key,params ViewComponent[] controls)=>
        new(key,ComponentKind.Row,children:controls,resource:"gui.strip");
}
