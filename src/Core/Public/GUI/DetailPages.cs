using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.GUI;

public enum GuiMediaSymbol { Record, Speaker, Microphone, Film }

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
    /// <summary>Only the trigger occupies form space. Pass the options when expanded.</summary>
    public static ViewComponent SelectField(string key,string value,params ViewComponent[] options)
    {
        var trigger=DetailDisclosure("Select"+key,value,options.Length!=0);
        if(value.Length>14)trigger=trigger.WithHoverTable(new HoverTable("完整名称",new[]{"当前值"},new[]{new[]{value}}));
        return options.Length==0?DetailBlock("Field"+key,"detail.select",trigger):
            DetailBlock("Field"+key,"detail.select",trigger,DetailBlock("Options"+key,"detail.dropdown",options));
    }
    public static ViewComponent DetailLink(string key,string title)=>
        new ViewComponent(key,ComponentKind.Button,title,resource:"detail.link").WithAction(GuiActionRole.Standard);

    /// <summary>An aligned setting, with an optional second line of help and a single trailing control.</summary>
    public static ViewComponent Preference(string key,string title,string hint,ViewComponent control)
    {
        var caption=DetailNote(key+"/Title","settings.name",title);
        var label=string.IsNullOrEmpty(hint)?DetailBlock(key+"/Label","detail.preference",caption):
            DetailBlock(key+"/Label","detail.preference",caption,DetailNote(key+"/Hint","detail.aside",hint));
        return DetailLine(key,"detail.setting-row",label,control);
    }
    /// <summary>Two persistent, independently scrolling viewport surfaces in a detail form.</summary>
    public static ViewComponent PreferencePanes(string key,IEnumerable<ViewComponent> navigation,string page,IEnumerable<ViewComponent> details)=>
        DetailSplit(key,List(key+"/Nav",new[]{DetailBlock(key+"/Menu","detail.preference-nav",navigation.ToArray())}),
            List(key+"/Page/"+page,new[]{Preferences(key+"/Sheet/"+page,details)}),.225f);
    /// <summary>Two-column selectable covers. Caption, description and provenance each occupy their own slot.</summary>
    public static ViewComponent SelectionCard(string key,string title,string summary,string source,bool selected,bool available=true,string icon="Book")
    {
        static string Line(string text)=>text.Replace('\n',' ').Replace('\r',' ').Trim();
        return new ViewComponent(key,ComponentKind.Button,Line(title)+"\n"+Line(summary)+"\n"+Line(source),
            resource:"detail.selection/"+icon,enabled:available,accessibleName:Line(title)+" · "+Line(source))
            .WithAction(GuiActionRole.Standard,selected)
            .WithHoverTable(new HoverTable(Line(title),new[]{Line(source)},new[]{new[]{Line(summary)}}));
    }
    /// <summary>Single action for an entire library row. Identical credits can be left to the selected item.</summary>
    public static ViewComponent MediaItem(string key,string title,string source,string status,bool focused,bool available,bool showSource)
    {
        var item=SelectionCard(key,title,showSource?source:"",status,focused,available,"Catalog");
        return item.WithHoverTable(new HoverTable(title,new[]{source},new[]{new[]{status.Length>0?status:title}}));
    }

    /// <summary>Display a verified poster or a passive symbol. The surface owns no playback state.</summary>
    public static ViewComponent MediaArt(string key,GuiMediaSymbol symbol,ViewComponent? poster=null)=>
        poster==null?DetailBlock(key+"/"+symbol,"detail.media-art/"+symbol):DetailBlock(key+"/Poster","detail.media-art/Poster",poster);

    public static ViewComponent SelectionRow(string key,ViewComponent first,ViewComponent? second=null)=>
        DetailLine(key,"detail.selection-row",first,second??DetailNote(key+"/Empty","detail.empty",""));
    /// <summary>Two-line, single-action result. Full labels stay available on hover.</summary>
    public static ViewComponent CatalogItem(string key,string title,string summary,string category)=>
        SelectionCard(key,title,summary,category,false,icon:"Catalog");
    public static ViewComponent CatalogRow(string key,ViewComponent first,ViewComponent? second=null)=>
        DetailLine(key,"detail.catalog-row",first,second??DetailNote(key+"/Empty","detail.empty",""));
    public static ViewComponent MultilineInput(string key,string label,string value)=>
        new(key,ComponentKind.Input,value,resource:"detail.multiline",accessibleName:label);
    public static ViewComponent PreferencePair(string key,ViewComponent choice,ViewComponent input)=>
        DetailLine(key,"detail.preference-pair",choice,input);
    public static ViewComponent Preferences(string key,IEnumerable<ViewComponent> rows)=>
        DetailBlock(key,"detail.preferences",rows.ToArray());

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
