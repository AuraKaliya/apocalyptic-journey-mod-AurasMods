using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.GUI;

/// <summary>One open selector per view. Only input and navigation are owned here.
/// Option keys, permissions and mutations stay with the caller.</summary>
public sealed class GuiPicker
{
    private const int Batch=24;
    private readonly Dictionary<string,Action<string?>> inputs=new(StringComparer.Ordinal);
    private string open="",query="";
    private int page;
    private long session;
    public string? Trigger=>open==""?null:open;
    public void BeginFrame()=>inputs.Clear();

    /// <summary>Call after building all fields, before choosing the back target. A removed trigger cannot own the next frame.</summary>
    public string? EndFrame()
    {
        if(open.Length>0&&!inputs.ContainsKey(open))Close();
        return Trigger;
    }
    public void Close(){open=query="";page=0;session++;}
    public bool Handle(string key,string? value=null)
    {
        if(inputs.TryGetValue(key,out var action)){action(value);return true;}
        if(open.Length>0)Close();
        return false;
    }

    public ViewComponent Field(string key,string current,Func<IEnumerable<ViewComponent>> choices,
        bool enabled=true,string language="zh")=>Popup(key,current,choices,enabled,language,false);

    /// <summary>Context commands share placement and focus with pickers. No current value, no implicit dispatch.</summary>
    public ViewComponent Menu(string key,string title,Func<IEnumerable<ViewComponent>> commands,bool enabled=true,string language="zh")
        =>Popup(key,title,commands,enabled,language,true);

    private ViewComponent Popup(string key,string current,Func<IEnumerable<ViewComponent>> choices,bool enabled,string language,bool menu)
    {
        bool expanded=enabled&&open==key;
        if(!enabled&&open==key)Close();
        if(enabled)inputs.Add(key,_=>{Close();if(!expanded){open=key;page=-1;}});
        var trigger=new ViewComponent(key,ComponentKind.Button,current,resource:"detail.disclosure",enabled:enabled)
            .WithAction(GuiActionRole.Standard,expanded);
        if(!menu)trigger=trigger.WithHoverTable(new HoverTable(new GuiText("当前值","目前值","Selected","選択中").Resolve(language),
                new[]{new GuiText("完整名称","完整名稱","Name","名称").Resolve(language)},new[]{new[]{current}}));
        string name="Field/"+key;
        if(!expanded)return GuiControls.DetailBlock(name,"detail.select",trigger);
        var all=choices().ToArray();
        var results=GuiDirectory.Filter(all,query,x=>x.Text);
        var rows=new List<ViewComponent>();
        string prefix="Picker/"+key+"/";
        if(all.Length>6||query.Length!=0)
        {
            string search=prefix+"Query";
            rows.Add(GuiControls.Search(search,query,new GuiText("搜索选项","搜尋選項","Search options","選択肢を検索").Resolve(language),session));
            inputs.Add(search,v=>{query=v??"";page=0;});
        }
        if(page<0)page=Math.Max(0,Array.FindIndex(results,x=>x.Selected))/Batch;
        page=Math.Min(page,Math.Max(0,results.Length-1)/Batch);
        void Jump(string key,string title,int step)
        {
            key+="/"+page;
            inputs.Add(key,_=>page+=step);
            rows.Add(GuiControls.Category(key,title,false));
        }
        if(page>0)Jump(prefix+"Prev","↑ "+new GuiText("上一组","上一組","Previous","前へ").Resolve(language),-1);
        foreach(var item in results.Skip(page*Batch).Take(Batch))
        {
            var choice=new ViewComponent(item.Key,ComponentKind.Button,item.Text,enabled:item.Enabled,
                accessibleName:item.AccessibleName).WithAction(menu&&item.ActionRole==GuiActionRole.Danger?
                    GuiActionRole.Danger:GuiActionRole.Category,!menu&&item.Selected,item.Waiting);
            rows.Add(choice.WithHoverTable(item.Hover??new HoverTable(item.Text,
                new[]{new GuiText("选项","選項","Option","選択肢").Resolve(language)},new[]{new[]{item.Text}})));
        }
        if((page+1)*Batch<results.Length)Jump(prefix+"Next","↓ "+new GuiText("下一组","下一組","Next","次へ").Resolve(language)+"  "+((page+1)*Batch)+" / "+results.Length,1);
        if(results.Length==0)rows.Add(GuiControls.Label(prefix+"Empty",new GuiText("没有匹配的选项","沒有相符的選項","No matching options","該当なし").Resolve(language)));
        return GuiControls.DetailBlock(name,"detail.select",trigger,GuiControls.DetailBlock(prefix+"List","detail.dropdown",rows.ToArray()));
    }
}

/// <summary>Filter already authorized objects before counting, paging or constructing controls.
/// Stable ordering keeps matching objects in their source order inside each rank.</summary>
public static class GuiDirectory
{
    public static T[] Filter<T>(IEnumerable<T> source,string query,Func<T,string> title,Func<T,string>? detail=null)
    {
        string text=query.Trim().Normalize(NormalizationForm.FormKC);
        if(text.Length==0)return source.ToArray();
        var words=text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        int Rank(T item)
        {
            var name=title(item).Normalize(NormalizationForm.FormKC);
            if(name.Equals(text,StringComparison.OrdinalIgnoreCase))return 0;
            if(name.StartsWith(text,StringComparison.OrdinalIgnoreCase))return 1;
            if(name.Contains(text,StringComparison.OrdinalIgnoreCase))return 2;
            var all=detail==null?name:name+" "+detail(item).Normalize(NormalizationForm.FormKC);
            return words.All(word=>all.Contains(word,StringComparison.OrdinalIgnoreCase))?3:-1;
        }
        return source.Select(item=>(item,rank:Rank(item))).Where(x=>x.rank>=0).OrderBy(x=>x.rank).Select(x=>x.item).ToArray();
    }

    public static ViewComponent Pages(string key,int page,int total,int size)
    {
        if(size<1)throw new ArgumentOutOfRangeException(nameof(size));
        int last=Math.Max(0,total-1)/size;
        return GuiControls.DetailLine(key,"detail.pages",GuiControls.Action(key+"/Prev","‹",page>0),
            GuiControls.Label(key+"/Count",$"{page+1} / {last+1}    ·    {total}"),GuiControls.Action(key+"/Next","›",page<last));
    }
}
