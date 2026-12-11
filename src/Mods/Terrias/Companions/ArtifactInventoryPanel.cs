using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Terrias.Presentation;
using static Terrias.Presentation.BookActions;

namespace Terrias.Companions;

/// <summary>Map adapter for the same equipment and ability operations as the library.</summary>
internal sealed class ArtifactInventoryPanel:IArchiveOperations
{
    private readonly EquipmentBook equipment;
    private readonly Action<string> report;
    private readonly Stack<Func<ArchiveSheet>> pages=new();
    private readonly Dictionary<string,Action<string?>> actions=new(StringComparer.Ordinal);
    private string message="";
    private int generation;
    internal bool Visible=>pages.Count!=0;
    internal ArtifactInventoryPanel(ICompanionEquipmentApi gear,ICompanionDevelopmentApi dev,ICompanionCollectionApi owners,
        SpiritArtifactWishes pieces,Action<string> report)
    {equipment=new EquipmentBook(this,owners,dev,gear,pieces);this.report=report;}
    internal void Open(string target){Close();equipment.Browse(target);}
    internal void Change(CapturedIndividual member,string slot){Close();equipment.Browse(member.Id,slot);}
    internal void Close(){pages.Clear();actions.Clear();message="";}
    public void Sheet(Func<ArchiveSheet> render)=>pages.Push(render);
    public void Confirm(string title,string consequences,Action commit)=>Sheet(()=>{
        var page=new ArchiveSheet(title,"确认操作");page.Left.Text(consequences);
        page.Right.Button("确认"+title,commit,true);return page;
    });
    public void Back(){if(Visible)pages.Pop();}
    public void ReturnToPage(bool origin=false)=>Close();
    public void Refresh(){} // SpiritSchool refreshes once after each accepted action.
    public void Message(string text){if(Visible)message=text;else report(text);}
    internal bool Activate(ViewAction action)
    {
        message="";
        if(actions.TryGetValue(action.Key,out var run)){run(action.Value);return !action.Key.StartsWith("Input",StringComparison.Ordinal);}
        message="页面已变化，请重新选择。";return true;
    }
    internal ViewComponent Render()
    {
        actions.Clear();int version=++generation,index=0;ArchiveSheet sheet;
        try{sheet=pages.Peek()();}
        catch(Exception e){sheet=new ArchiveSheet("来源暂不可用","");sheet.Left.Text(e.GetBaseException().Message);}
        ViewComponent Column(ArchiveColumn column,string side)
        {
            var nodes=new List<ViewComponent>{GuiControls.Label(side+"Title",column.Title)};
            foreach(var item in column.Items)
            {
                string key=(item.Edit!=null?"Input":"Entry")+version+"_"+index++;
                var kind=item.Run!=null?ComponentKind.Button:item.Edit!=null?ComponentKind.Input:item.Image!=null?ComponentKind.Image:ComponentKind.Text;
                if(item.Run!=null)actions[key]=_=>item.Run();
                if(item.Edit!=null)actions[key]=value=>item.Edit(value??"");
                nodes.Add(new ViewComponent(key,kind,item.Text,resource:item.Image??""));
            }
            return new ViewComponent(side,ComponentKind.Scroll,children:nodes);
        }
        actions["Back"]=_=>Back();
        return new ViewComponent("Equipment",ComponentKind.Column,children:new[]{
            GuiControls.SplitColumns("Operation",Column(sheet.Left,"Left"),Column(sheet.Right,"Right")),
            GuiControls.Label("Message",message),GuiControls.Action("Back","返回")});
    }
}
