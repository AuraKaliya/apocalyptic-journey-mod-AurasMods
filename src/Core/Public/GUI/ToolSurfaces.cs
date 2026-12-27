using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.GUI;

public static partial class GuiControls
{
    /// <summary>One focusable record. The full title and summary are available even when ellipsized.</summary>
    public static ViewComponent DataRow(string key,string title,string summary,string tag="",bool selected=false,bool enabled=true)
        =>SelectionCard(key,title,summary,tag,selected,enabled,"Catalog");

    /// <summary>Do not materialize hidden controls or register their actions while folded.</summary>
    public static ViewComponent Fold(string key,string caption,bool expanded,Func<IEnumerable<ViewComponent>> contents)
    {
        var head=DetailDisclosure(key,caption,expanded);
        return expanded?DetailBlock(key+"/Group","detail.fold",new[]{head}.Concat(contents()).ToArray()):head;
    }

    /// <summary>A stable status area. Explanations and recovery actions are optional and belong to the current state.</summary>
    public static ViewComponent ResultPanel(string key,string title,string description="",ViewComponent? recovery=null)
    {
        var rows=new List<ViewComponent>{Section(key+"/Title",title)};
        if(!string.IsNullOrWhiteSpace(description))rows.Add(Label(key+"/Message",description));
        if(recovery!=null)rows.Add(recovery);
        return DetailBlock(key,"detail.result",rows.ToArray());
    }

    /// <summary>Flexible context, followed by the commands that apply to the current selection.</summary>
    public static ViewComponent ContextBar(string key,ViewComponent context,params ViewComponent[] commands)
        =>DetailLine(key,"detail.context",new[]{context}.Concat(commands).ToArray());

    /// <summary>Filter known checkboxes without changing their values. The caller owns their actions and the bulk scope.</summary>
    public static ViewComponent MultiSelect(string key,string query,IEnumerable<ViewComponent> choices,int page=0,int size=10,
        string language="zh",long session=0)
    {
        if(size<1)throw new ArgumentOutOfRangeException(nameof(size));
        var all=choices.ToArray();
        if(all.Any(c=>c.ActionRole!=GuiActionRole.CheckBox))throw new ArgumentException("Expected checkboxes.",nameof(choices));
        var results=GuiDirectory.Filter(all,query,c=>c.Text);
        int at=Math.Clamp(page,0,Math.Max(0,results.Length-1)/size);
        string T(string zh,string tw,string en,string ja)=>new GuiText(zh,tw,en,ja).Resolve(language);
        var shown=new List<ViewComponent>{
            Search(key+"/Query",query,T("搜索可选项","搜尋可選項","Search choices","候補を検索"),session),
            DetailNote(key+"/Summary","detail.aside",T("已选 ","已選 ","Selected ","選択中 ")+all.Count(c=>c.Selected)+" / "+all.Length+
                (query.Length==0?"":"    ·    "+T("匹配 ","符合 ","Matches ","一致 ")+results.Length))};
        if(results.Length==0)shown.Add(Label(key+"/Empty",T("没有匹配项","沒有符合項目","No matches","該当なし")));
        else shown.Add(DetailGrid(key+"/Items",results.Skip(at*size).Take(size),2,318));
        if(results.Length>size)shown.Add(GuiDirectory.Pages(key+"/Pages",at,results.Length,size));
        return DetailBlock(key,"detail.fold",shown.ToArray());
    }
}
