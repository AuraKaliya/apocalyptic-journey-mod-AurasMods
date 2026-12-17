using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Content;

namespace Aura.Core.Api.GUI;

/// <summary>Action emphasis is independent from interaction state and the local skin.</summary>
public enum GuiActionRole { Standard, Primary, Danger, Choice, Switch, Category, CheckBox, Segment }
public enum GuiControlSize { Standard, Compact, Large }

/// <summary>Composable controls. Item keys come from the business identity and survive reordering.</summary>
public static partial class GuiControls
{
    internal const string WorkspaceLayout="gui.workspace";
    internal const string TableLayout="gui.table-row";

    /// <summary>Keep navigation and commands visible while the middle list or split view fills the remaining space.</summary>
    public static ViewComponent Workspace(string key,ViewComponent header,ViewComponent body,ViewComponent footer)
    {
        if(header==null||body==null||footer==null)throw new ArgumentException("A workspace needs three regions.");
        return new ViewComponent(key,ComponentKind.Column,resource:WorkspaceLayout,children:new[]{header,body,footer});
    }

    /// <summary>Same width for each cell, regardless of caption length. Use the same count for the header and data.</summary>
    public static ViewComponent TableRow(string key,params ViewComponent[] cells)
    {
        if(cells==null||cells.Length==0||cells.Any(c=>c==null))throw new ArgumentException("A table row needs cells.",nameof(cells));
        return new ViewComponent(key,ComponentKind.Row,resource:TableLayout,children:cells);
    }

    /// <summary>Two independently laid out panes, with 40 percent reserved for the list.</summary>
    public static ViewComponent SplitColumns(string key,ViewComponent list,ViewComponent detail)=>
        new(key,ComponentKind.SplitColumns,children:new[]{list,detail});
    public static readonly GuiTheme MapTheme=new("Map",palette:new ViewTheme("#F6EAD0","#171326","#403047",22),
        gap:6,padding:9,controlHeight:42,highlight:"#EFDCAB",disabled:"#aaa3ae");
    public static readonly GuiTheme SettingsTheme=new("GameSettings",palette:new ViewTheme("#EEE3C8","#0D0B32","#28233F",22),
        gap:5,padding:6,controlHeight:44,highlight:"#EFDCAB",disabled:"#aaa3ae");
    public static ViewComponent SettingsColumns(ViewComponent categories,ViewComponent content)=>
        new("SettingsColumns",ComponentKind.SettingsColumns,children:new[]{categories,content});
    public static ViewComponent SettingsColumns(ViewComponent categories,ViewComponent content,string? backAction)=>
        new("SettingsColumns",ComponentKind.SettingsColumns,children:new[]{categories,content},resource:backAction??"");
    /// <summary>Advance the edit session when the owner, scope or search target changes, not for each keystroke.</summary>
    public static ViewComponent Search(string key,string query,string prompt,long editSession=0)=>
        new(key,ComponentKind.Search,query,resource:editSession==0?"":editSession.ToString(System.Globalization.CultureInfo.InvariantCulture),accessibleName:prompt);
    public static ViewComponent Category(string key,string title,bool active)=>new ViewComponent(key,ComponentKind.Button,title,
        resource:"settings.category",fraction:active?1:0).WithAction(GuiActionRole.Category,active);
    public static ViewComponent Category(string key,string title,bool active,string icon)=>new ViewComponent(key,ComponentKind.Button,title,
        resource:"settings.category/"+icon,fraction:active?1:0).WithAction(GuiActionRole.Category,active);
    public static ViewComponent SettingsRow(string key,params ViewComponent[] controls)=>new(key,ComponentKind.Row,
        children:controls,resource:"settings.row");
    private static ViewComponent ToolButton(ViewComponent button,string resource)
    {
        if(button.Kind!=ComponentKind.Button)throw new ArgumentException("Expected a button.",nameof(button));
        var item=new ViewComponent(button.Key,ComponentKind.Button,button.Text,resource:resource,
            enabled:button.Enabled,accessibleName:button.AccessibleName)
            .WithAction(button.ActionRole,button.Selected,button.Waiting,GuiControlSize.Compact);
        return button.Hover==null?item:item.WithHoverTable(button.Hover);
    }
    /// <summary>A local reset keeps its original action key, accessible name, and permission checks.</summary>
    public static ViewComponent ToolRestore(ViewComponent action)=>ToolButton(action,"tool.restore");

    /// <summary>The optional disclosure belongs to the identity, separate from the command, switch and reset.</summary>
    public static ViewComponent ToolCard(string id,string title,string summary,string icon,bool? expanded,
        ViewComponent? toggle,ViewComponent? action,IEnumerable<ViewComponent> body,string disclosureName,
        ViewComponent? restore=null)=>ToolCard(id,title,summary,icon,expanded,toggle,action,body,disclosureName,restore,null);

    public static ViewComponent ToolCard(string id,string title,string summary,string icon,bool? expanded,
        ViewComponent? toggle,ViewComponent? action,IEnumerable<ViewComponent> body,string disclosureName,
        ViewComponent? restore,HoverTable? help)
    {
        if(string.IsNullOrWhiteSpace(id)||string.IsNullOrWhiteSpace(title)||string.IsNullOrWhiteSpace(icon)||
            toggle!=null&&(toggle.Kind!=ComponentKind.Button||toggle.ActionRole!=GuiActionRole.Switch)||
            action!=null&&action.Kind!=ComponentKind.Button||!expanded.HasValue&&toggle==null&&action==null||
            restore!=null&&restore.Kind!=ComponentKind.Button)
            throw new ArgumentException("Invalid tool card.");
        ViewComponent Missing(string slot)=>new("Slot/"+slot+"/"+id,ComponentKind.Hidden);
        ViewComponent Explain(ViewComponent node)=>help==null?node:node.WithHoverTable(help);
        var emblem=new ViewComponent("Emblem/"+id,ComponentKind.Image,resource:icon,accessibleName:title);
        var caption=SettingsLabel("ModuleTitle/"+id,string.IsNullOrWhiteSpace(summary)?title:title+"\n"+summary);
        bool sole=action!=null&&toggle==null&&!expanded.HasValue&&restore==null;
        if(!sole&&!expanded.HasValue&&help!=null)
        {
            emblem=Explain(emblem);
            caption=new ViewComponent(caption.Key,caption.Kind,caption.Text,caption.Children.Select(Explain),resource:caption.Resource);
        }
        var info=new List<ViewComponent>{emblem,caption};
        if(expanded.HasValue)
            info.Add(Explain(new ViewComponent("Fold/"+id,ComponentKind.Button,resource:"tool.disclosure",
                accessibleName:disclosureName).WithAction(GuiActionRole.Standard,expanded.Value,size:GuiControlSize.Compact)));
        var identity=new ViewComponent("Identity/"+id,ComponentKind.Row,resource:"tool.identity",children:info);
        var actions=new ViewComponent("Actions/"+id,ComponentKind.Row,resource:"tool.actions",children:new[]{
            action==null?Missing("Entry"):sole?Explain(ToolButton(action,"tool.launch")):
                ToolButton(action,toggle==null?"tool.entry":"tool.gear"),
            toggle??Missing("Toggle"),restore==null?Missing("Disclosure"):ToolRestore(restore)
        });
        var header=new ViewComponent("Header/"+id,ComponentKind.Row,resource:"tool.header",children:new[]{identity,actions});
        var sections=new List<ViewComponent>{header};
        var details=body.ToArray();
        if(details.Length!=0)sections.Add(new ViewComponent("Details/"+id,ComponentKind.Column,resource:"tool.details",children:details));
        return new ViewComponent("Module/"+id,ComponentKind.Column,resource:"tool.card",children:sections);
    }
    public static ViewComponent SettingsToggle(string key,bool on,bool enabled=true)=>
        Switch(key,on?"开启":"关闭",on,enabled);
    public static ViewComponent SettingsLabel(string key,string caption)
    {
        int split=caption.IndexOf('\n');
        var labels=new List<ViewComponent>{new(key+"/Title",ComponentKind.Text,
            split<0?caption:caption.Substring(0,split),resource:"settings.name")};
        if(split>=0&&split+1<caption.Length)labels.Add(new ViewComponent(key+"/Hint",ComponentKind.Text,
            caption.Substring(split+1),resource:"settings.hint"));
        return new ViewComponent(key,ComponentKind.Column,caption,children:labels,resource:"settings.caption");
    }
    public static ViewComponent Heading(string key,string text)=>new(key,ComponentKind.Text,text,resource:"settings.heading");
    public static ViewComponent Section(string key,string text)=>new(key,ComponentKind.Text,text,resource:"settings.section");
    public static ViewComponent Label(string key,string text)=>new(key,ComponentKind.Text,text);
    public static ViewComponent Action(string key,string label,bool enabled=true)=>new(key,ComponentKind.Button,label,enabled:enabled);
    public static ViewComponent Primary(string key,string text,bool enabled=true)=>
        Action(key,text,enabled).WithAction(GuiActionRole.Primary);
    public static ViewComponent Danger(string key,string text,bool enabled=true)=>
        Action(key,text,enabled).WithAction(GuiActionRole.Danger);
    public static ViewComponent Choice(string key,string text,bool selected,bool enabled=true)=>
        Action(key,text,enabled).WithAction(GuiActionRole.Choice,selected);
    /// <summary>A binary setting. The owner commits the change before sending the next state.</summary>
    public static ViewComponent Switch(string key,string label,bool on,bool enabled=true)=>
        Action(key,label,enabled).WithAction(GuiActionRole.Switch,on);
    /// <summary>An independent inclusion choice, for example a row in an application preview.</summary>
    public static ViewComponent CheckBox(string key,string label,bool selected,bool enabled=true)=>
        Action(key,label,enabled).WithAction(GuiActionRole.CheckBox,selected);
    /// <summary>Mutually exclusive named alternatives. No implicit selection when the old value is missing.</summary>
    public static ViewComponent Segments(string key,params ViewComponent[] options)
    {
        if(options==null||options.Length<2||options.Any(o=>o==null||o.Kind!=ComponentKind.Button||
            o.PickupDeadline.HasValue||o.ActionRole is not (GuiActionRole.Standard or GuiActionRole.Choice or GuiActionRole.Segment))||
            options.Count(o=>o.Selected)>1||options.Select(o=>o.Key).Distinct(StringComparer.Ordinal).Count()!=options.Length)
            throw new ArgumentException("Expected distinct actions with at most one selection.",nameof(options));
        return new ViewComponent(key,ComponentKind.Row,resource:"settings.segments",children:options.Select(o=>
            o.WithAction(GuiActionRole.Segment,o.Selected,o.Waiting,o.ControlSize)));
    }
    /// <summary>Player-facing label only. Never render the resource address or hash in a setting.</summary>
    public static string ResourceTitle(PublishedResource resource,string? language)
    {
        var data=resource.Descriptor;
        string? caption=data.DisplayName?.Resolve(language);
        if(!string.IsNullOrWhiteSpace(caption)&&caption!=data.LocalId&&caption!=resource.Identity.Id.ToString()&&
            caption!=data.PackagePath&&caption!=data.Sha256)return caption!;
        return (data.Kind switch
        {
            ResourceKind.Skin=>new GuiText("立绘","立繪","Portrait","立ち絵"),
            ResourceKind.Image=>new GuiText("图片","圖片","Image","画像"),
            ResourceKind.Audio=>new GuiText("音频","音訊","Audio","音声"),
            _=>new GuiText("素材","素材","Asset","素材")
        }).Resolve(language);
    }
    /// <summary>Keep the resource's player-facing name, preview and replacement on one responsive row.</summary>
    public static ViewComponent ResourceSelector(string key,ViewComponent caption,ViewComponent preview,ViewComponent change)
    {
        if(caption?.Kind is not (ComponentKind.Column or ComponentKind.Text)||
            preview?.Kind is not (ComponentKind.Button or ComponentKind.Hidden)||change?.Kind!=ComponentKind.Button)
            throw new ArgumentException("Invalid resource selector fields.");
        return new ViewComponent(key,ComponentKind.Row,resource:"settings.resource",children:new[]{caption,preview,change});
    }
    public static ViewComponent Row(string key,params ViewComponent[] children)=>new(key,ComponentKind.Row,children:children);
    public static ViewComponent List(string key,IEnumerable<ViewComponent> items)=>new(key,ComponentKind.Scroll,children:items);
    public static ViewComponent Page<T>(string key,IReadOnlyList<T> items,int page,int size,Func<T,ViewComponent> draw)
    {
        if(size<1||page<0)throw new ArgumentOutOfRangeException();
        return List(key,items.Skip(checked(page*size)).Take(size).Select(draw));
    }
    public static ViewComponent Progress(string key,string label,double value)=>new(key,ComponentKind.Progress,label,fraction:Math.Clamp(value,0,1));
}

/// <summary>Local overrides inherit unchanged visual properties. A view never writes to a global skin.</summary>
public sealed class GuiTheme
{
    public string Id { get; }
    public ViewTheme Palette { get; }
    public int Gap { get; }
    public int Padding { get; }
    public int ControlHeight { get; }
    public string Highlight { get; }
    public string Disabled { get; }
    public GuiTheme(string id,GuiTheme? parent=null,ViewTheme? palette=null,int? gap=null,int? padding=null,
        int? controlHeight=null,string? highlight=null,string? disabled=null)
    {
        Id=id;Palette=palette??parent?.Palette??new ViewTheme();Gap=gap??parent?.Gap??5;
        Padding=padding??parent?.Padding??6;ControlHeight=controlHeight??parent?.ControlHeight??32;
        Highlight=highlight??parent?.Highlight??"#FFF3D5";Disabled=disabled??parent?.Disabled??"#918D87";
        if(Gap<0||Padding<0||ControlHeight<1)throw new ArgumentOutOfRangeException();
    }
}
