using System;
using System.Collections.Generic;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.GUI;

public enum GuiDetailLayout { Form, Objects, Resources, Records, Comparison, Editor }

public static partial class GuiControls
{
    /// <summary>Canvas units, shared by tools launched from native settings and independent overlays.</summary>
    public static ViewRect DetailBounds => new(0,0,1,1,14,14,-14,-14);

    /// <summary>One page, optionally with footer. Returning a new page does not open a second modal.</summary>
    public static ViewComponent Detail(string key, GuiDetailLayout layout, ViewComponent header,
        ViewComponent body, ViewComponent? footer=null, string? backKey=null,string? backText=null)
    {
        if(!Enum.IsDefined(typeof(GuiDetailLayout),layout)||header==null||body==null||
           backKey!=null&&string.IsNullOrWhiteSpace(backKey))throw new ArgumentException("Invalid detail page.");
        return new ViewComponent(key,ComponentKind.Column,resource:WorkspaceLayout,
            children:footer==null?new[]{header,body}:new[]{header,body,footer})
            {DetailLayout=layout,DetailBackKey=backKey,DetailBackText=backText};
    }

    public static ViewComponent DetailHeader(string key, ViewComponent title, ViewComponent close, ViewComponent? back=null)
    {
        if(title==null||close?.Kind!=ComponentKind.Button||back!=null&&back.Kind!=ComponentKind.Button)
            throw new ArgumentException("Invalid page header.");
        close=close.InSlot(ViewComponent.Slot.Close);
        back=back?.InSlot(ViewComponent.Slot.Back);
        return new ViewComponent(key,ComponentKind.Row,resource:"gui.detail-header",
            children:back==null?new[]{title,close}:new[]{back,title,close});
    }

    /// <summary>A named detail region. Its action keys and all data remain with the declaring provider.</summary>
    public static ViewComponent DetailBlock(string key,string resource,params ViewComponent[] children)=>
        new(key,ComponentKind.Column,resource:resource,children:children);
    public static ViewComponent DetailLine(string key,string resource,params ViewComponent[] children)=>
        new(key,ComponentKind.Row,resource:resource,children:children);
    public static ViewComponent DetailNote(string key,string resource,string text)=>
        new(key,ComponentKind.Text,text,resource:resource);
    public static ViewComponent DetailDisclosure(string key,string title,bool open)=>
        new ViewComponent(key,ComponentKind.Button,title,resource:"detail.disclosure").WithAction(GuiActionRole.Standard,open);
    public static ViewComponent DetailLink(string key,string title)=>
        new ViewComponent(key,ComponentKind.Button,title,resource:"detail.link").WithAction(GuiActionRole.Standard);

    /// <summary>Keep commands compact and give the search field or status the available width.</summary>
    public static ViewComponent DetailTools(string key, ViewComponent content, ViewComponent command, ViewComponent? filters=null)
    {
        if(content==null||command?.Kind!=ComponentKind.Button)throw new ArgumentException("Invalid detail toolbar.");
        return new ViewComponent(key,ComponentKind.Row,resource:"gui.detail-tools",
            children:filters==null?new[]{content,command}:new[]{filters,content,command});
    }

    /// <summary>Each pane owns its scrolling and its selection. The host may stack complete panes.</summary>
    public static ViewComponent DetailSplit(string key, ViewComponent left, ViewComponent right, float leftFraction=.4f)
    {
        if(left==null||right==null||!(leftFraction>=.2f&&leftFraction<=.8f))
            throw new ArgumentException("Invalid detail split.");
        return new ViewComponent(key,ComponentKind.SplitColumns,resource:"gui.detail-split",
            children:new[]{left,right},fraction:leftFraction);
    }

    /// <summary>Wrap complete items after measuring the actual viewport. Place inside a single scroll owner.</summary>
    public static ViewComponent DetailGrid(string key, IEnumerable<ViewComponent> items, int columns=3,int minCellWidth=280)
    {
        if(items==null||columns<1||columns>12||minCellWidth<80||minCellWidth>2000)
            throw new ArgumentException("Invalid grid dimensions.");
        return new ViewComponent(key,ComponentKind.Column,resource:"gui.detail-grid",children:items)
            {GridColumns=columns,GridMinimum=minCellWidth};
    }

    /// <summary>Declared actions use the same revision and authority as the confirmed number field.</summary>
    public static ViewComponent Stepper(string key,ViewComponent decrease,ViewComponent input,ViewComponent increase,ViewComponent? unlimited=null)
    {
        if(decrease?.Kind!=ComponentKind.Button||increase?.Kind!=ComponentKind.Button||
           input?.Kind!=ComponentKind.ConfirmedInput||unlimited!=null&&unlimited.Kind!=ComponentKind.Button)
            throw new ArgumentException("Invalid number field.");
        decrease=decrease.InSlot(ViewComponent.Slot.Decrease);
        increase=increase.InSlot(ViewComponent.Slot.Increase);
        unlimited=unlimited?.InSlot(ViewComponent.Slot.Unlimited);
        return new ViewComponent(key,ComponentKind.Row,resource:"gui.stepper",
            children:unlimited==null?new[]{decrease,input,increase}:new[]{decrease,input,increase,unlimited});
    }
}
