using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

/// <summary>One document, three editing tabs. Library, import and publishing never replace the editing context.</summary>
internal sealed partial class WorkshopPanel
{
    private Page editorTab=Page.Graph;
    private string pendingSwitch="", librarySearch="";
    private bool browseArt;
    private string? craftAttempt;
    private static ViewComponent Column(string key,params ViewComponent[] controls)=>
        new(key,ComponentKind.Column,children:controls);
    private static ViewComponent Command(string key,string title,bool enabled=true)=>
        GuiControls.Action(key,title,enabled).WithAction(GuiActionRole.Standard,size:GuiControlSize.Compact);
    private static ViewComponent Tab(string key,string caption,bool on)=>
        GuiControls.Action(key,caption).WithAction(GuiActionRole.Segment,on,size:GuiControlSize.Compact);
    private void ReleaseStudio()
    {
        pendingSwitch=librarySearch="";libraryPage=0;featured=2;
        ResetCandidate();
        reference?.Dispose();reference=null;
    }

    private Result<Unit> EnterStudio()
    {
        visible=true;status="";pendingSwitch="";
        if(workshop is IWorkshopEditHistoryApi api)
        {
            var resumed=api.ResumeLastEditor(WorkKind.Card);
            if(!resumed.IsSuccess)return RecoverLibrary("暂时无法恢复上次编辑。已保留原稿，可先打开其他作品。");
            if(resumed.Value!=null)return RestoreWorkEditor(resumed.Value);
        }
        draft=null;editing=null;dirty=false;page=Page.Welcome;
        return Refresh();
    }

    private ViewComponent StudioWindow(ViewContext context)
    {
        graphScope=context.Scope;graphLocale=context.Language;
        bool has=draft!=null;
        bool editingTab=page is Page.Card or Page.Graph or Page.Art;
        bool switching=pendingSwitch.Length!=0;
        bool cropping=page==Page.Art&&reference!=null;
        var header=new List<ViewComponent>();
        var title=has?TitleOf(draft!.Content)+(dirty?"    ·    未保存":"    ·    已保存"):"卡牌工坊";
        var actions=new List<ViewComponent>
        {
            Command("Close",cropping?"取消裁剪":switching?"返回":editingTab||page==Page.Welcome||!has?"返回":"返回编辑"),
            Label("WorkTitle",has?"卡牌工坊    /    "+title:title)
        };
        if(!switching&&!cropping&&page!=Page.Welcome)
        {
            actions.Add(Command("StudioNew","新建蓝图"));
            actions.Add(Command("Library","作品库"));
            if(has)
            {
                actions.Add(Command("Save","保存",dirty));
                actions.Add(GuiControls.Primary("Craft","制作到仓库",workshop is IWorkshopCraftApi));
                actions.Add(Command("More","更多"));
            }
        }
        header.Add(GuiControls.Toolbar("DocumentBar",actions.ToArray()));
        if(has&&!switching&&!cropping&&editingTab)
            header.Add(GuiControls.ToolStrip("EditorTabs",
                Tab("Graph","效果蓝图",page==Page.Graph),Tab("Card","卡牌属性",page==Page.Card),Tab("Art","卡面",page==Page.Art),
                Label("CommandSpace",""),Command("WorkUndo","撤销",editing?.CanUndo==true),Command("WorkRedo","重做",editing?.CanRedo==true),
                Command("Validate","检查"),Command("Preview","成品预览")));
        var body=switching?SwitchPrompt():page switch
        {
            Page.Library=>Works(),
            Page.Releases=>Published(),
            Page.More when has=>DocumentMenu(),
            Page.Graph when has=>BlueprintWorkspace(context),
            Page.Card when has=>Properties(),
            Page.Art when has=>Artwork(context),
            Page.Preview when has=>GuiControls.Studio("LargePreview",null,Proof("ExpandedProof"),null),
            _=>Welcome()
        };
        var feedback=Label("StudioMessage",status.Length>0?status:page switch
        {
            Page.Graph=>"拖动节点移动位置，拖动端口连接效果。滚轮缩放，按住中键平移。",
            Page.Card=>"更改属性时，右侧卡牌会同步更新。",
            Page.Art when !browseArt=>"滚轮缩放，中键拖动画布。按住空格拖动也可平移。",
            Page.Welcome=>"",
            _=>""
        });
        return GuiControls.Workspace("CardStudio",Column("StudioHeader",header.ToArray()),body,feedback);
    }

    private int featured=2;
    private int libraryPage;
    private ViewComponent Welcome()
    {
        var left=new List<ViewComponent>{GuiControls.Section("StartTitle","开始创作"),
            GuiControls.Primary("Blank","新建蓝图"),Button("Browse","打开作品"),Button("Import","导入作品"),
            GuiControls.Section("Examples","从模板开始")};
        for(int i=1;i<Templates.Length;i++)
            left.Add(DiagramControls.Item("Example/"+i,Templates[i],"Warm",selected:i==featured));
        var sample=BuildTemplate(featured);
        var catalog=(workshop as IWorkshopBlueprintApi)?.GetNodeCatalog();
        if(!sample.IsSuccess||catalog is not {IsSuccess:true})
            return GuiControls.Studio("Welcome",GuiControls.List("Start",left),Label("NoExample","模板预览暂不可用"),null);
        // The welcome screen has no active document. Showing an example never allocates a draft.
        ResetDiagram();
        var view=DrawDiagram(sample.Value,catalog.Value.ToDictionary(node=>node.TypeId,StringComparer.Ordinal));
        var heading=GuiControls.Toolbar("ExampleBar",Label("DemoTitle",Templates[featured]),
            GuiControls.Primary("UseTemplate","使用这个模板"));
        var note=Label("Usage","使用模板会新建一份独立的蓝图。");
        return GuiControls.Studio("Welcome",GuiControls.List("Start",left),
            GuiControls.Workspace("Demonstration",heading,new ViewComponent("Diagram",view.Diagram!,false,"模板蓝图预览"),note),null);
    }

    private ViewComponent TemplateList(string key)
    {
        var items=new List<ViewComponent>{GuiControls.Section("Examples","从模板开始")};
        for(int i=1;i<Templates.Length;i++)items.Add(DiagramControls.Item("Template/"+i,Templates[i],"Warm"));
        return GuiControls.List(key,items);
    }

    private ViewComponent Works()
    {
        var shelf=new List<ViewComponent>{GuiControls.Heading("MyWorks","我的作品"),
            GuiControls.Search("LibrarySearch",librarySearch,"按作品名称查找")};
        var drafts=workshop.ListDrafts(WorkKind.Card);
        if(!drafts.IsSuccess)shelf.Add(Label("Error",drafts.Error.Message));
        else
        {
            var saved=drafts.Value.Where(w=>w.Name.Contains(librarySearch,StringComparison.OrdinalIgnoreCase)).ToArray();
            const int count=3;
            int pages=Math.Max(1,(saved.Length+count-1)/count);
            libraryPage=Math.Clamp(libraryPage,0,pages-1);
            int start=libraryPage*count;
            var items=new List<ViewComponent>();
            for(int i=start;i<Math.Min(start+count,saved.Length);i++)
            {
                string title=string.IsNullOrWhiteSpace(saved[i].Name)?"未命名卡牌":saved[i].Name;
                int number=1;
                for(int j=i-1;j>=0&&saved[j].Name==saved[i].Name;j--)number++;
                if(number>1)title+="（"+number+"）";
                var opened=workshop.OpenDraft(WorkKind.Card,saved[i].LocalId);
                var tile=opened.IsSuccess?ProofOf("LibraryProof/"+i,opened.Value):Label("Missing/"+i,"作品暂不可用");
                items.Add(Column("Work/"+i,tile,GuiControls.Choice("Open/"+saved[i].LocalId,title,draft?.LocalId==saved[i].LocalId)));
            }
            if(items.Count>0)
            {
                while(items.Count<count)items.Add(Label("Blank/"+items.Count,""));
                shelf.Add(GuiControls.TableRow("Thumbnails",items.ToArray()));
                if(pages>1)shelf.Add(GuiControls.Toolbar("SavedPages",Command("ShelfPrevious","上一页",libraryPage>0),
                    Label("LibraryPage",(libraryPage+1)+" / "+pages),Command("ShelfNext","下一页",libraryPage+1<pages)));
            }
            else
            {
                shelf.Add(Label("Empty",librarySearch.Length>0?"没有找到这张卡牌":"还没有保存的作品"));
                shelf.Add(Button("Blank","新建蓝图"));
            }
        }
        var files=new List<ViewComponent>{GuiControls.Section("Exchange","作品管理"),Button("Releases","我的发布")};
        if(draft!=null)files.Add(Button("ExportWork","导出当前作品"));
        DrawExchange(files);
        return GuiControls.Studio("Works",TemplateList("LibraryIdeas"),GuiControls.List("SavedWorks",shelf),GuiControls.List("ExchangeActions",files));
    }

    private ViewComponent Published()
    {
        var rows=new List<ViewComponent>{Button("ReturnLibrary","返回作品库")};
        DrawReleases(rows);
        if(browser.Count==0)rows.Add(Label("None","还没有发布的卡牌"));
        return GuiControls.List("Publications",rows);
    }

    private ViewComponent DocumentMenu()
    {
        var rows=new List<ViewComponent>{GuiControls.Section("ActionsTitle","当前作品"),
            Button("ExportWork","导出当前作品"),Button("Releases","已发布的卡牌")};
        rows.Add(Button("Practice","效果试算"));
        if(workshop is IWorkLibrary)
        {
            rows.Add(Button("DuplicateWork","另存副本",draft!.Revision.Value>0));
            if(!dirty)rows.Add(GuiControls.Danger("DeleteWork","删除作品"));
        }
        if(draft!.HasImportOriginal)rows.Add(Button("ExportDraftOriginal","导出导入原件"));
        rows.Add(GuiControls.Section("Publication","发布作品"));
        rows.Add(Input("Version",version,"版本"));
        rows.Add(Button("Publish","发布已保存的版本",!dirty&&draft.Revision.Value>0));
        if(dirty)rows.Add(GuiControls.Danger("DropDocument","放弃未保存的编辑"));
        var deps=new List<ViewComponent>{GuiControls.Section("Resources","作品引用")};
        DrawImportDetails(deps,draft.Content);
        foreach(var dep in draft.Content.Dependencies)
        {
            var item=workshop.ReadRelease(dep);
            deps.Add(Label("Dependency/"+deps.Count,item.IsSuccess?TitleOf(item.Value.Content):"引用的作品已不可用"));
        }
        if(deps.Count==1)deps.Add(Label("NoReferences","没有外部作品引用"));
        return GuiControls.SplitColumns("DocumentMenu",GuiControls.List("Commands",rows),GuiControls.List("Used",deps));
    }

    private static string TitleOf(WorkContent c)=>string.IsNullOrWhiteSpace(c.Name)?"未命名卡牌":c.Name;
    private ViewComponent Proof(string key,string? icon=null,PixelArt? sample=null)=>ProofOf(key,draft!,icon,sample);
    private ViewComponent ProofOf(string key,WorkDraft work,string? icon=null,PixelArt? sample=null)
    {
        var c=work.Content;
        var art=icon==null&&(sample??c.Art) is {} bitmap&&Editable(bitmap,work.Kind)?
            new ViewBitmap(bitmap.Width,bitmap.Height,bitmap.Frames[0].Rgba):null;
        string description=c.Description;
        if(string.IsNullOrWhiteSpace(description))
        {
            var automatic=(workshop as IWorkshopDescriptionApi)?.DescribeCard(work);
            description=automatic is {IsSuccess:true} ? automatic.Value : "效果尚未完成";
        }
        return new ViewComponent(key,new CardProof(TitleOf(c),description,
            c.Cost,c.Rarity,c.Retain,c.Burnout,c.Blueprint?.Targeted==true,icon??c.GameIcon,art,c.Note));
    }
    private ViewComponent Properties()
    {
        var c=draft!.Content;
        var rows=new List<ViewComponent>{GuiControls.Section("Basic","基础属性"),
            Input("Name",c.Name,"卡牌名称"),
            GuiControls.TableRow("PriceAndRarity",
                Column("PriceField",GuiControls.Section("Energy","能量费用"),
                    GuiControls.Toolbar("Costs",Command("Less","−",c.Cost>0),
                        new ViewComponent("Cost",ComponentKind.Input,c.Cost.ToString(),accessibleName:"能量费用"),
                        Command("MoreEnergy","＋",c.Cost<99))),
                Column("RarityField",GuiControls.Section("Grade","稀有度"),
                    GuiControls.Segments("Grades",GuiControls.Choice("Rarity/1","一阶",c.Rarity==1),
                        GuiControls.Choice("Rarity/2","二阶",c.Rarity==2),GuiControls.Choice("Rarity/3","三阶",c.Rarity==3)))),
            GuiControls.Section("CardType","使用方式"),
            GuiControls.Segments("Targeting",GuiControls.Choice("Aim","选择目标",c.Blueprint?.Targeted==true),
                GuiControls.Choice("NoAim","无需目标",c.Blueprint?.Targeted!=true)),
            GuiControls.TableRow("Tags",GuiControls.CheckBox("WorkBurnout","焚毁",c.Burnout),GuiControls.CheckBox("WorkRetain","保留",c.Retain)),
            GuiControls.Section("Copy","卡面文字"),Input("Description",c.Description,"自定义说明（留空自动生成）"),Input("WorkNote",c.Note,"风味文字")};
        return GuiControls.Studio("PropertySheet",null,GuiControls.List("Props",rows),
            Column("ProofColumn",GuiControls.Section("Example","实时预览"),Proof("Proof")));
    }
}
