using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.GUI;

/// <summary>Composable controls. Item keys come from the business identity and survive reordering.</summary>
public static class GuiControls
{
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
    public static ViewComponent Search(string key,string query,string prompt)=>new(key,ComponentKind.Search,query,accessibleName:prompt);
    public static ViewComponent Category(string key,string title,bool active)=>new(key,ComponentKind.Button,title,
        resource:"settings.category",fraction:active?1:0);
    public static ViewComponent Category(string key,string title,bool active,string icon)=>new(key,ComponentKind.Button,title,
        resource:"settings.category/"+icon,fraction:active?1:0);
    public static ViewComponent SettingsRow(string key,params ViewComponent[] controls)=>new(key,ComponentKind.Row,
        children:controls,resource:"settings.row");
    public static ViewComponent SettingsToggle(string key,bool on,bool enabled=true)=>
        new(key,ComponentKind.Button,on?"开启":"关闭",resource:on?"settings.toggle.on":"settings.toggle.off",enabled:enabled);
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
    public static ViewComponent Toggle(string key,string label,bool on,bool enabled=true)=>
        Action(key,label+"　"+(on?"已开启":"已关闭"),enabled);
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
