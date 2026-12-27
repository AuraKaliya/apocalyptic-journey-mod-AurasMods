using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private enum Shelf { Personal, Templates, Fragments, Published, Available }
    private Shelf shelf;
    private ICardCollection Cards=>(ICardCollection)workshop;
    private IWorkshopEditHistoryApi History=>(IWorkshopEditHistoryApi)workshop;
    private string popup="",focusWork="",infoName="",infoNote="",lookup="",fragmentId="",fragmentName="";
    private int templateGroup,templatePage;
    private bool compact,alphabetical,starred,bulk,showGraph;
    private readonly int[] filters=new int[5];
    private readonly HashSet<string> marked=new(StringComparer.Ordinal);
    private IReadOnlyList<DraftSummary>? inventory;
    private IReadOnlyList<CardEdition>? editions;
    private readonly Dictionary<string,WorkDraft?> visibleDrafts=new(StringComparer.Ordinal);
    private readonly Dictionary<string,bool> validCards=new(StringComparer.Ordinal);
    private readonly Dictionary<int,WorkDraft> examples=new();
    private readonly Dictionary<string,PixelArt> exampleArt=new(StringComparer.Ordinal);
    private const string MissingLibrary="暂时无法读取作品库，原件已保留。";
    private string collectionIssue="",checkedLocal="";
    private CardDamage? damage,pendingCopy;
    private IWorkshopRecoveryApi Recovery=>(IWorkshopRecoveryApi)workshop;
    private void InvalidateCollection()
    {
        inventory=null;editions=null;visibleDrafts.Clear();validCards.Clear();
        templates=null;examples.Clear();exampleArt.Clear();collectionIssue=checkedLocal="";damage=null;
    }
    private void ClearCollection()
    {
        InvalidateCollection();
        shelf=Shelf.Personal;popup=focusWork=lookup=fragmentId=fragmentName=infoName=infoNote="";
        templateGroup=templatePage=0;bulk=alphabetical=starred=showGraph=false;
        Array.Clear(filters,0,filters.Length);marked.Clear();
        pendingCopy=null;receipts.Clear();fileIndex=0;publishTarget=null;selectedEdition=null;selectedRemote=null;
        signature=notes="";version="1.0.0";permission=CardPermission.GameOnly;pool=false;
    }
    private IReadOnlyList<DraftSummary> Inventory()
    {
        if(inventory!=null)return inventory;
        var read=workshop.ListDrafts(WorkKind.Card);
        if(!read.IsSuccess)collectionIssue=MissingLibrary;
        return inventory=read.IsSuccess?read.Value.OrderByDescending(r=>r.SavedUtc).ToArray():Array.Empty<DraftSummary>();
    }
    private IReadOnlyList<CardEdition> Editions()
    {
        if(editions!=null)return editions;
        var read=Cards.Editions();
        if(!read.IsSuccess)collectionIssue="暂时无法读取发布历史。";
        return editions=read.IsSuccess?read.Value:Array.Empty<CardEdition>();
    }
    private WorkDraft? Stored(string id)
    {
        if(id.Length==0)return null;
        if(visibleDrafts.TryGetValue(id,out var card))return card;
        var read=workshop.OpenDraft(WorkKind.Card,id);
        return visibleDrafts[id]=read.IsSuccess?read.Value:null;
    }
    private bool Valid(WorkDraft card)
    {
        if(validCards.TryGetValue(card.LocalId,out var valid))return valid;
        var result=workshop.ValidateDraft(card);
        return validCards[card.LocalId]=result.IsSuccess&&result.Value.Count==0&&
            (workshop as IWorkshopDescriptionApi)?.InspectCardText(card) is {IsSuccess:true} text&&!text.Value.NeedsReview(card.Content);
    }
    private static string When(long ticks)=>ticks<=0||ticks>DateTime.MaxValue.Ticks?"未记录":new DateTime(ticks,DateTimeKind.Utc).ToLocalTime().ToString("MM 月 dd 日 HH:mm");
    private static string WorkName(WorkContent c)=>string.IsNullOrWhiteSpace(c.WorkTitle)?TitleOf(c):c.WorkTitle;
    private static string Meta(WorkContent c)=>c.Cost+" 费   ·   "+(c.Rarity==1?"一阶":c.Rarity==2?"二阶":"三阶")+"   ·   "+
        (c.Blueprint?.Targeted==true?"攻击牌":"技能牌")+(c.Burnout?"   ·   焚毁":"")+(c.Retain?"   ·   保留":"");
    private static ViewComponent Stack(string id,string style,int[] weights,params ViewComponent[] parts)=>
        GuiControls.CollectionRegion(id,false,style,weights,parts);
    private static ViewComponent Band(string id,string style,int[] weights,params ViewComponent[] parts)=>
        GuiControls.CollectionRegion(id,true,style,weights,parts);
    private static ViewComponent Line(string id,params ViewComponent[] parts)=>Band(id,"Line",Enumerable.Repeat(-1,parts.Length).ToArray(),parts);
    private static ViewComponent BookInput(string key,string value,string label)=>new(key,ComponentKind.Input,value,accessibleName:label);
    private static ViewComponent Head(string id,string text)=>Label("Head/"+id,text);
    private static ViewComponent Hint(string id,string text)=>Label("Hint/"+id,text);
    private static ViewComponent Pager(string id,int current,int total,int capacity)
    {
        int pages=Math.Max(1,(total+capacity-1)/capacity);
        return Band(id+"Pages","Line",new[]{-1,100,95,100,-1},Hint(id+"Count","共 "+total+" 项"),
            Command(id+"Previous","上一页",current>0),Label("Center/"+id+"Page",(current+1)+" / "+pages),
            Command(id+"Next","下一页",current+1<pages),Label(id+"End",""));
    }
    private ViewComponent CollectionWindow(ViewContext context)
    {
        compact=context.CompactCards;
        bool home=page==Page.Welcome,library=page is Page.Library or Page.Releases;
        bool modal=popup.Length>0;
        string title=home?"卡牌工坊":library?"作品库":page==Page.Files?"导入作品":page!=Page.Publication?"卡牌工坊":LastRelease()==null?"发布作品":"发布新版本";
        var actions=new List<ViewComponent>{Label("WorkTitle",title)};
        if(!modal)
        {
            if(library&&(draft!=null||bulk||shelf!=Shelf.Personal))actions.Add(Command("Home","创作首页"));
            if(home||library)actions.Add(Command("Import",receipts.Count>0?"继续导入":"导入作品"));
            if(home)actions.Add(Command("Browse","作品库"));
            if(library&&!bulk)actions.Add(Command("StudioNew","新建卡牌"));
        }
        string back=popup=="InspectRemote"?"返回详情":modal?"取消":showGraph&&(home||library)?"返回预览":home?"返回设置":
            library&&manageWork.Length!=0?"收起管理":library&&bulk?"退出多选":library&&shelf!=Shelf.Personal?"返回我的作品":
            library?(draft==null?"创作首页":"返回编辑"):"返回";
        actions.Add(Command("Close",back));
        var bar=GuiControls.Toolbar("DocumentBar",actions.ToArray());
        var header=library&&!modal?Stack("StudioHeader","Plain",new[]{54,46},bar,
            Band("BookTabs","Line",new[]{-1,-1,-1,-1,-1,-5},Tab("ReturnLibrary","我的作品",shelf==Shelf.Personal),
                Tab("Templates","案例模板",shelf==Shelf.Templates),Tab("Fragments","我的片段",shelf==Shelf.Fragments),
                Tab("Releases","我的发布",shelf==Shelf.Published),Tab("Available","可用作品",shelf==Shelf.Available),Label("TabsEnd",""))):bar;
        string tip="";
        var bottom=new List<ViewComponent>();
        ViewComponent body;
        if(modal)body=CollectionDialog();
        else if(home){body=HomeShelf();tip="使用模板会打开一份新的设计稿，主动保存后可在作品库中找到。";}
        else if(page==Page.Files)body=FileShelf(bottom,out tip);
        else if(page==Page.Publication)body=Publication(bottom,out tip);
        else if(shelf==Shelf.Templates){body=TemplateShelf(false);tip="选中模板只更新预览。使用模板后可独立编辑。";}
        else if(shelf==Shelf.Fragments){body=FragmentShelf();tip="插入的节点可以独立修改。删除片段不会移除已插入的节点。";}
        else if(shelf==Shelf.Published){body=VersionShelf();tip="每个版本单独保留，删除个人设计稿不会移除已发布的版本。";}
        else if(shelf==Shelf.Available){body=AvailableShelf();tip="只列出其他作者当前可用的作品。房间提供的作品在退出后不再列出。";}
        else {body=PersonalShelf();tip=bulk?"每份作品单独导出，仅包含已保存的内容。":"作品库显示上次保存的内容。个人备注仅自己可见。";}
        bottom.Insert(0,Label("StudioMessage",status.Length>0?status:collectionIssue.Length>0?collectionIssue:tip));
        bottom.Insert(0,Label("StudioBack","Esc   "+back));
        var footer=Band("BookFooter","Line",new[]{214,-1}.Concat(bottom.Skip(2).Select(b=>b.Text.Length>=6?246:182)).ToArray(),bottom.ToArray());
        return GuiControls.Workspace("CardStudio",header,body,footer);
    }

    private ViewComponent HomeShelf()
    {
        var recent=Inventory().Where(x=>x.LocalId!=draft?.LocalId).Take(3).ToArray();
        var before=draft!=null;
        var left=Stack("ResumePanel","Plain",new[]{38,65,45,54},Head("Resume",before?"上次编辑":"开始创作"),
            Label("Title/Resume",before?WorkName(draft!.Content)+(dirty?"  ·  未保存":""):"新建卡牌"),
            Hint("Workspace",before?(editorTab==Page.Card?"卡牌属性":editorTab==Page.Art?"卡面":"效果蓝图"):"从空白蓝图开始，设计效果和卡面。"),
            before?Line("HeroActions",GuiControls.Primary("Continue","继续编辑"),Command("StudioNew","新建卡牌")):
                Band("HeroActions","Line",new[]{-1,-1},GuiControls.Primary("Blank","新建蓝图"),Label("HeroSpace","")));
        var hero=Band("Moonlight","Hero",new[]{-57,-43},left,before?Proof("Mini/Recent"):CatalogTemplates.Length==0?Label("Mini/Recent",""):TemplateProof(Math.Min(2,CatalogTemplates.Length),"Mini/Recent"));
        var right=new List<ViewComponent>{Head("Recent","最近编辑")};
        foreach(var row in recent)
            right.Add(Command("Open/"+row.LocalId,row.Title+"    "+When(row.SavedUtc)));
        if(recent.Length==0)right.Add(Hint("GettingStarted",before?"这里会显示其他最近保存的作品。":"保存后，可从这里继续编辑。"));
        return Stack("Welcome","Plain",new[]{-38,-62},
            Band("Top","Plain",new[]{-64,-36},hero,Stack("RecentWorks","Sheet",new[]{36}.Concat(right.Skip(1).Select(_=>56)).ToArray(),right.ToArray())),TemplateShelf(true));
    }
    private static readonly string[] categories={"全部","基础效果","条件效果","多段效果","特殊触发"};
    private int Category(int i)=>(int)TemplateAt(i).Category;
    private WorkDraft? Example(int i)
    {
        if(examples.TryGetValue(i,out var old))return old;
        var copy=CopyTemplate(i);
        return copy.IsSuccess?examples[i]=copy.Value:null;
    }
    private ViewComponent TemplateProof(int i,string key)
    {
        var sample=Example(i);
        if(sample==null)return Label(key,"模板暂不可用");
        var definition=TemplateAt(i);
        string preview=definition.PreviewCardId;
        string identity=ReleaseKey(definition.Reference);
        if(!exampleArt.TryGetValue(identity,out var art)&&preview.Length>0&&artworkApi?.ListCardArt(graphLocale) is {IsSuccess:true} list)
        {
            var candidates=list.Value.Where(s=>s.Origin==ArtworkOrigin.Game?s.Icon==preview:
                s.NativeId==preview&&s.Provider==definition.Reference.Id.Provider.Value).Take(2).ToArray();
            if(candidates.Length==1&&artworkApi.PreviewCardArt(candidates[0],64) is {IsSuccess:true} image)
                exampleArt[identity]=art=image.Value.Sample;
        }
        return ProofOf(key,sample,sample:art,templateCaption:definition.Caption.Length>0?definition.Caption:null);
    }
    private ViewComponent TemplateShelf(bool home)
    {
        int columns=compact?4:5,capacity=home?columns:columns*2;
        var choices=Enumerable.Range(1,CatalogTemplates.Length).Where(n=>templateGroup==0||Category(n)==templateGroup).ToArray();
        if (choices.Length==0)
        {
            showGraph=false;
            return templateGroup==0 ? Hint("NoTemplates","暂无可用模板，可以从空白蓝图开始。") :
                Line("EmptyGroup",Tab("Category/0","全部",false),Hint("NoTemplates","此分类暂无可用模板。"));
        }
        templatePage=Math.Clamp(templatePage,0,(choices.Length-1)/capacity);
        var visible=choices.Skip(templatePage*capacity).Take(capacity).ToArray();
        if(!visible.Contains(featured))featured=visible[0];
        var bars=categories.Select((name,i)=>Tab("Category/"+i,name,templateGroup==i)).ToList();
        if(home){bars.Insert(0,Head("Start","从模板开始"));bars.Add(Command("Templates","打开模板库"));}
        var rows=new List<ViewComponent>{Line("TemplateKinds",bars.ToArray())};
        for(int r=0;r<(home?1:2);r++)
        {
            var cells=new List<ViewComponent>();
            foreach(int i in visible.Skip(r*columns).Take(columns))
                cells.Add(Stack("TemplateTile/"+i,i==featured?"Picked":"Tile",new[]{-1,39},
                    TemplateProof(i,"LibraryProof/"+i),Tab("Example/"+i,categories[Category(i)],i==featured)));
            while(cells.Count<columns)cells.Add(Label("Vacant/"+r+"/"+cells.Count,""));
            rows.Add(Line("TemplateLine/"+r,cells.ToArray()));
        }
        if(choices.Length>capacity)rows.Add(Pager("Examples",templatePage,choices.Length,capacity));
        var sample=Example(featured);
        var info=new List<ViewComponent>{Head("Template","模板预览")};
        if(showGraph&&sample?.Content.Blueprint!=null)return GraphReview(sample.Content.Blueprint,TemplateAt(featured).Name,true);
        var proof=TemplateProof(featured,"Spot/Template");
        info.Add(proof);
        info.Add(Label("Center/Example",TemplateAt(featured).Name));
        info.Add(Label("TemplateSummary",proof.Card?.Description??""));
        info.Add(Line("TemplateOperations",Command("ShowGraph","查看蓝图"),GuiControls.Primary("UseTemplate","使用模板")));
        return Band("TemplateShelf","Plain",new[]{-67,-33},Stack("TemplateGrid","Sheet",rows.Select((x,i)=>i==0?44:x.Key=="ExamplesPages"?40:-1).ToArray(),rows.ToArray()),
            Stack("Selection","Sheet",new[]{32,-1,38,home?56:88,48},info.ToArray()));
    }
    private ViewComponent GraphReview(WorkBlueprint graph,string title,bool template)
    {
        var definitions=(workshop as IWorkshopBlueprintApi)?.GetNodeCatalog();
        if(definitions is not {IsSuccess:true})return Label("NoGraph","蓝图预览暂不可用。");
        var saved=(diagram,diagramX,diagramY,diagramScale,restoredDiagramPosition,selectedNode);
        var oldSelection=diagramSelection.ToArray();
        var ports=diagramPorts.ToArray();var members=diagramMembers.ToArray();var fields=diagramFields.ToArray();
        ViewComponent preview;
        try
        {
            diagram=null;restoredDiagramPosition=false;diagramSelection.Clear();selectedNode="";
            preview=DrawDiagram(graph,definitions.Value.ToDictionary(n=>n.TypeId,StringComparer.Ordinal));
        }
        finally
        {
            (diagram,diagramX,diagramY,diagramScale,restoredDiagramPosition,selectedNode)=saved;
            diagramSelection.Clear();diagramSelection.UnionWith(oldSelection);
            diagramPorts.Clear();foreach(var pair in ports)diagramPorts.Add(pair.Key,pair.Value);
            diagramMembers.Clear();foreach(var pair in members)diagramMembers.Add(pair.Key,pair.Value);
            diagramFields.Clear();foreach(var pair in fields)diagramFields.Add(pair.Key,pair.Value);
        }
        var buttons=new List<ViewComponent>{Head("ReadOnly",title),Command("HideGraph","返回预览")};
        if(template)buttons.Add(GuiControls.Primary("UseTemplate","使用模板"));
        if(!template&&shelf==Shelf.Fragments)buttons.RemoveAt(1);
        return Stack("BlueprintReview","Sheet",new[]{50,-1},Line("GraphHeading",buttons.ToArray()),
            new ViewComponent("Diagram",preview.Diagram!,false,"只读蓝图"));
    }
}
