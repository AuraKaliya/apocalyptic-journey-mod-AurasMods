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
    private static readonly string[][] filterLabels=
    {
        new[]{"全部","0 费","1 费","2 费","3 费及以上"},new[]{"全部","一阶","二阶","三阶"},
        new[]{"全部","攻击牌","技能牌"},new[]{"全部","检查通过","需要修复","无法读取"},
        new[]{"全部","未发布","已发布","有新修改","已停止发布"}
    };
    private int PublicationState(DraftSummary row)
    {
        var last=Editions().FirstOrDefault(item=>item.LocalId==row.LocalId);
        return last==null?1:last.Stopped?4:last.SavedRevision==row.Revision?2:3;
    }
    private IEnumerable<DraftSummary> Filtered()
    {
        var rows=Inventory().Where(row=>(!starred||row.Favorite)&&
            (filters[4]==0||PublicationState(row)==filters[4]));
        if(filters.Take(4).Any(i=>i>0))rows=rows.Where(row=>
        {
            var card=Stored(row.LocalId);
            if(card==null)return filters[3]==3&&filters.Take(3).All(i=>i==0);
            var c=card.Content;
            return(filters[0]==0||filters[0]==Math.Min(3,c.Cost)+1)&&(filters[1]==0||filters[1]==c.Rarity)&&
                (filters[2]==0||filters[2]==(c.Blueprint?.Targeted==true?1:2))&&(filters[3]==0||filters[3]==(Valid(card)?1:2));
        });
        return GuiDirectory.Filter(alphabetical?rows.OrderBy(r=>r.Title,StringComparer.CurrentCulture):rows,
            librarySearch,row=>row.Title,row=>row.Name);
    }
    private string manageWork="";
    private ViewComponent PersonalShelf()
    {
        var toolbar=Band("ShelfTools","Line",new[]{-3,-1,-1,-1,-1},GuiControls.Search("LibrarySearch",librarySearch,"搜索作品名或卡牌名"),
            Tab("Filters","筛选"+(filters.Any(v=>v!=0)?" · 已选":""),filters.Any(v=>v!=0)),
            Command("ToggleSort",alphabetical?"按名称":"最近修改"),
            GuiControls.CheckBox("Starred","仅收藏",starred),Tab("Bulk",bulk?"取消多选":"多选",bulk));
        var rows=Filtered().ToArray();
        if(collectionIssue==MissingLibrary)return Stack("LibraryBlocked","Sheet",new[]{64,96,52},
            Head("Blocked","暂时无法读取作品索引"),Hint("Index","原有文件已保留。请检查本机文件后重新读取，避免覆盖原有作品。"),Command("ReloadShelf","重新读取"));
        int columns=compact?4:5,capacity=columns*2;
        libraryPage=Math.Clamp(libraryPage,0,Math.Max(0,(rows.Length-1)/capacity));
        int first=libraryPage*capacity;
        var visible=rows.Skip(first).Take(capacity).ToArray();
        var choice=visible.FirstOrDefault(r=>r.LocalId==focusWork)??visible.FirstOrDefault();
        focusWork=choice?.LocalId??"";
        var tiles=new List<ViewComponent>{toolbar};
        if(visible.Length==0)
        {
            tiles.Add(Label("Center/NoWorks",Inventory().Count==0?"还没有保存的作品":"没有符合条件的作品"));
            tiles.Add(Inventory().Count==0?Command("AllIdeas","从模板开始"):Command("ClearSearch","清除筛选"));
        }
        else for(int row=0;row<2;row++)
        {
            var cells=new List<ViewComponent>();
            for(int column=0;column<columns;column++)
            {
                int i=row*columns+column;
                if(i>=visible.Length){cells.Add(Label("EmptySlot/"+i,""));continue;}
                var item=visible[i];var work=Stored(item.LocalId);
                bool picked=bulk?marked.Contains(item.LocalId):item==choice;
                string prefix=bulk?"":work==null||!Valid(work)?"!  ":item.Favorite?"★  ":"";
                var tile=work!=null?ProofOf("LibraryProof/"+(first+i),work):Label("Unreadable/"+i,"原稿暂时无法读取");
                var select=bulk?GuiControls.CheckBox("Mark/"+item.LocalId,item.Title,picked):Tab("Select/"+item.LocalId,prefix+item.Title,picked);
                cells.Add(Stack("Cell/"+item.LocalId,picked?"Picked":"Tile",new[]{-1,38},tile,select));
            }
            tiles.Add(Line("Cards/"+row,cells.ToArray()));
        }
        if(rows.Length>capacity)tiles.Add(Pager("Shelf",libraryPage,rows.Length,capacity));
        var gallery=Stack("SavedWorks","Sheet",tiles.Select((tile,i)=>i==0?46:tile.Key=="ShelfPages"?42:tile.Key=="AllIdeas"||tile.Key=="ClearSearch"?52:-1).ToArray(),tiles.ToArray());
        return Band("Works","Plain",new[]{-67,-33},gallery,bulk?BatchDetails():WorkDetails(choice));
    }

    private ViewComponent WorkDetails(DraftSummary? row)
    {
        if(row==null)return Stack("EmptyDetails","Sheet",new[]{54,72},Head("Empty","作品详情"),Hint("Empty","保存后可在这里管理设计稿和发布新版。"));
        var work=Stored(row.LocalId);
        if(checkedLocal!=row.LocalId)
        {
            checkedLocal=row.LocalId;
            var read=Recovery.InspectDamage(row.LocalId);
            damage=read.IsSuccess?read.Value:null;
        }
        if(damage is {} broken)
        {
            bool editor=broken.EditorOnly;
            return Stack("Recover","Sheet",new[]{48,50,-1,96,70,48,48},Head("Problem",row.Title),
                Label("Warn/Problem",editor?"编辑恢复记录异常":broken.Missing?"设计稿文件已丢失":"设计稿无法读取"),
                editor&&work!=null?ProofOf("SavedProof",work):Label("Center/Preserved","暂时无法预览"),
                Label("Scope",editor?"已保存的设计稿仍可读取。可以从保存版本打开副本，保留原编辑记录。":"可先备份原件，再单独移除此条目。历史版本和仓库实牌会保留。"),
                Hint("Backup","备份可能包含个人信息，请留在本机。"),
                Line("BackupActions",Command("ReloadShelf","重新读取"),Command("BackupDamage","备份异常原件",!broken.Missing)),
                editor?GuiControls.Primary("CopySaved","从已保存版本打开副本"):GuiControls.Danger("RemoveDamage","移除异常条目",draft?.LocalId!=row.LocalId));
        }
        if(work==null)return Stack("Damaged","Sheet",new[]{42,88,46},Head("Damaged",row.Title),
            Label("Warn/Damaged","原稿暂时无法读取。原文件已保留，可先打开其他作品。"),Command("ReloadShelf","重新读取"));
        var valid=Valid(work);
        var last=Editions().FirstOrDefault(r=>r.LocalId==row.LocalId);
        var items=new List<ViewComponent>{
            Band("DetailHeading","Line",new[]{-1,110},Head("Selected","作品详情"),Tab("FavoriteCard",row.Favorite?"★ 收藏":"☆ 收藏",row.Favorite)),
            ProofOf("Spot/Selected",work),Label("Center/Selected",row.Title),Hint("Selected",Meta(work.Content)),
            Line("SavedAt",Hint("Saved","上次保存  "+When(row.SavedUtc)),Label(valid?"New/Check":"Warn/Check",valid?"检查通过":"效果待修复")),
            Label("PublicationStatus","我的发布    "+(last==null?"":last.Reference.Version+"  ·  ")+filterLabels[4][PublicationState(row)])};
        var spans=new List<int>{44,-1,38,31,36,36};
        if(!compact)
        {
            items.Add(valid?Hint("Private",work.Content.PersonalNote.Length==0?"":"个人备注    "+work.Content.PersonalNote):
                Label("Warn/Invalid","请先修复效果或核对说明，设计稿仍可导出。"));
            spans.Add(40);
        }
        bool locate=!valid&&CanEdit(work);
        string action=locate?"定位并编辑":!valid?"尝试打开":draft?.LocalId==row.LocalId?"继续编辑":"打开编辑";
        items.Add(Line("EntryActions",GuiControls.Primary((locate?"Repair/":"Open/")+row.LocalId,action),
            Command("ReleaseSelected",last==null?"发布作品":"发布新版",valid)));
        bool managing=manageWork==row.LocalId;
        items.Add(Band("MoreActions","Line",new[]{-1,176},Label("MoreSpace",""),
            Tab("ManageWork",managing?"收起管理  ﹀":"管理作品  ›",managing)));
        spans.AddRange(new[]{50,44});
        if(managing)
        {
            items.Add(Line("EntryManage",Command("DuplicateSelected","复制"),Command("ExportSelected","导出"),Command("EditSelected","作品信息")));
            spans.Add(44);
        }
        return Stack("WorkDetails","Sheet",spans.ToArray(),items.ToArray());
    }

    private ViewComponent BatchDetails()
    {
        var works=Inventory().Where(r=>marked.Contains(r.LocalId)).ToArray();
        var items=new List<ViewComponent>();
        bool ok=works.Length>0;
        foreach(var row in works)
        {
            var work=Stored(row.LocalId);
            bool share=work!=null&&Cards.CheckSharing(work).IsSuccess;
            ok&=share;
            items.Add(Band("Selected/"+row.LocalId,"QueueRow",new[]{-1,100},Label((share?"New/":"Warn/")+row.LocalId,row.Title+(share?"  ·  可导出":"  ·  受限")),Command("Unmark/"+row.LocalId,"移除")));
        }
        if(items.Count==0)items.Add(Hint("SelectSome","请在左侧勾选作品。"));
        return Stack("BatchDetails","Sheet",new[]{48,-1,90,52},Head("Bulk","批量导出    ·    已选 "+works.Length+" 项"),GuiControls.List("ExportQueue",items),
            Hint("ExportHint",ok?"每份文件保留蓝图、卡面与必要引用。\n个人备注和撤销记录留在本机。":"请先选择可分享的作品。\n受限卡面可单独导出无图设计稿。"),
            GuiControls.Primary("ExportBatch","导出 "+works.Length+" 份作品",ok));
    }
    private ViewComponent FragmentShelf()
    {
        var api=(IWorkshopBlueprintEditingApi)workshop;
        var all=api.ListFragments();
        var rows=all.IsSuccess?all.Value.Where(x=>x.Name.Contains(lookup,StringComparison.OrdinalIgnoreCase)).ToArray():Array.Empty<WorkSavedFragment>();
        var chosen=rows.FirstOrDefault(x=>x.Id==fragmentId)??rows.FirstOrDefault();
        fragmentId=chosen?.Id??"";
        var list=rows.Select(f=>Tab("Piece/"+f.Id,f.Name+"    ·    "+f.NodeCount+" 个节点",f==chosen)).ToList();
        if(list.Count==0)list.Add(Hint("EmptyPiece",!all.IsSuccess?"片段库暂不可读。":"在蓝图中选中节点并存为片段。"));
        var left=Stack("Pieces","Sheet",new[]{46,-1,55,46},GuiControls.Search("Lookup",lookup,"搜索个人片段"),GuiControls.List("PiecesList",list),
            Hint("Pieces","片段单独交换，插入后可独立编辑。"),Line("PieceFiles",Command("LoadPiece","导入片段"),Command("SavePiece","导出片段",chosen!=null)));
        if(chosen==null)return Band("FragmentShelf","Plain",new[]{-3,-7},left,Label("Center/Pick","请选择片段"));
        var graph=Cards.PreviewFragment(chosen.Fragment);
        var preview=graph.IsSuccess?GraphReview(graph.Value,chosen.Name,false):Label("InvalidPiece","请检查片段的节点或引用。");
        var body=Stack("PiecePreview","Plain",new[]{-1,54},preview,
            Band("PieceOptions","Line",new[]{-1,-1,-2,-2},Command("RenamePiece","重命名"),GuiControls.Danger("RemovePiece","删除"),
                Hint("Piece",chosen.NodeCount+" 个节点"),GuiControls.Primary("InsertPiece","插入当前蓝图",draft?.Content.Blueprint!=null&&graph.IsSuccess)));
        return Band("FragmentShelf","Plain",new[]{-3,-7},left,body);
    }
    private WorkSavedFragment? Piece()
    {
        var result=((IWorkshopBlueprintEditingApi)workshop).ListFragments();
        return result.IsSuccess?result.Value.FirstOrDefault(f=>f.Id==fragmentId):null;
    }
    private ViewComponent CollectionDialog()
    {
        if(popup=="InspectRemote")
        {
            var active=workshop.ListAvailable(WorkKind.Card);
            var edition=active.IsSuccess&&selectedRemote is {} remote&&active.Value.Contains(remote)?ReadEdition(remote):null;
            return Stack("EnlargedCard","Sheet",new[]{-1,56},
                edition==null?Label("Center/Unavailable","作品已不可用。"):ReleaseProof("RemoteLarge",edition.Content),
                Band("PreviewActions","Line",new[]{-1,242,-1},Label("StartGap",""),Command("CancelDialog","返回作品详情"),Label("EndGap","")));
        }
        var fields=new List<ViewComponent>();
        var sizes=new List<int>();
        void Add(ViewComponent part,int size=52){fields.Add(part);sizes.Add(size);}
        string confirm="确认",title="",key="ConfirmDialog";
        bool danger=false;
        if(popup=="RemoveDamage")
        {
            danger=true;title="移除异常条目";
            Add(Head("DamagedTitle",Inventory().FirstOrDefault(r=>r.LocalId==damage?.LocalId)?.Title??"原稿已变化"));
            Add(Hint("DamageTime","上次保存    "+When(Inventory().FirstOrDefault(r=>r.LocalId==damage?.LocalId)?.SavedUtc??0)));
            Add(Label("Warn/Scope","此操作无法撤销。仅从我的作品移除这条记录，保留磁盘原件、历史版本与仓库实牌。"),112);
            confirm="确认移除";
        }
        else if(popup=="CompareLatest"&&CurrentEdition() is {} selected)
        {
            var latest=Editions().First(e=>e.LocalId==selected.LocalId);
            title="与最新版对照";
            var a=ReadEdition(selected.Reference);var b=ReadEdition(latest.Reference);
            Add(Line("Versions",Label("Old/Selected",selected.Reference.Version.ToString()),Label("New/Latest",latest.Reference.Version.ToString())));
            if(a!=null&&b!=null)Add(Line("Compare",ReleaseProof("Edition/Selected",a.Content),ReleaseProof("Edition/Latest",b.Content)),360);
            Add(Line("Notes",Label("Before",selected.Policy.Notes),Label("After",latest.Policy.Notes)),74);
            confirm="完成";
        }
        else if(popup=="Filters")
        {
            title="筛选作品";
            var names=new[]{"能量费用","等阶","类型","检查状态","发布状态"};
            for(int k=0;k<filters.Length;k++)
            {
                var bar=new List<ViewComponent>{Label("Field/"+k,names[k])};
                for(int j=0;j<filterLabels[k].Length;j++)bar.Add(Tab("SetFilter/"+k+"/"+j,filterLabels[k][j],filters[k]==j));
                Add(Line("FilterLine/"+k,bar.ToArray()));
            }
            Add(Command("ClearFilters","清空筛选"));
            confirm="查看 "+Filtered().Count()+" 份作品";
        }
        else if(popup=="Information")
        {
            title="作品信息";
            var row=Inventory().FirstOrDefault(r=>r.LocalId==draft!.LocalId);
            Add(Head("CardName",TitleOf(draft!.Content)+"　·　卡牌名称在属性中修改"));
            Add(Line("TitleField",Label("TitleCaption","作品名称"),BookInput("PersonalTitle",infoName,"默认沿用牌名")));
            Add(Line("NoteField",Label("NoteCaption","个人备注"),GuiControls.MultilineInput("PersonalNote","仅自己可见",infoNote)),150);
            Add(Hint("Private","导出和发布不包含个人备注。保存作品信息时会一并保存当前编辑。"));
            Add(Hint("Time","创建   "+When(row?.CreatedUtc??0)+"　　 上次保存   "+When(row?.SavedUtc??0)));
            Add(Hint("Source","作品来源　 "+(draft.Content.Origin.Length==0?"自建":draft.Content.Origin)));
            confirm="保存作品信息";
        }
        else if(popup=="Conflict")
        {
            title="设计稿有新修改";
            var fresh=Stored(draft!.LocalId);
            Add(Label("Warn/Conflict","这份作品已在其他地方保存。重新载入会放弃当前修改，另存副本可以保留两份设计。"),84);
            Add(Line("Editions",Label("Old/Draft","当前编辑\n"+TitleOf(draft.Content)+"\n"+Proof("Look").Card?.Description),
                Label("New/Saved",fresh==null?"原稿暂不可读":"作品库中的最新版本\n"+TitleOf(fresh.Content)+"\n"+ProofOf("Look",fresh).Card?.Description)),150);
            Add(GuiControls.Danger("ReloadSaved","放弃修改并重新载入",fresh!=null));
            confirm="另存副本";
        }
        else if(popup is "RenamePiece" or "RemovePiece")
        {
            danger=popup=="RemovePiece";
            title=danger?"删除个人片段":"重命名片段";
            Add(danger?Label("Warn/Delete","删除「"+fragmentName+"」后，已插入其他作品的节点会保留。"):BookInput("PieceName",fragmentName,"片段名称"),76);
            confirm=danger?"确认删除":"保存名称";
        }
        else
        {
            danger=popup=="Stop";title=danger?"停止发布":"重新发布";
            var edition=CurrentEdition();
            Add(Head("Publication",edition==null?"版本已变化":edition.Name+"　·　"+edition.Reference.Version));
            Add(Label("Warn/Sync",danger?"停止后，这份作品将不再参与后续的房间同步。":"重新检查原件及依赖后，将再次提供最新版本。"),68);
            Add(Hint("Preserve",danger?"历史版本与仓库实牌会保留。其他玩家已取得的文件不会被收回。":"当前房间仍按已核实的版本运行。"),72);
            confirm="确认"+title;
        }
        fields.Insert(0,Label("Title/Dialog",title));sizes.Insert(0,62);
        Add(Line("DialogActions",Command("CancelDialog",popup=="Conflict"?"返回继续编辑":"取消"),
            danger?GuiControls.Danger(key,confirm):GuiControls.Primary(key,confirm)));
        int height=sizes.Sum()+12*(sizes.Count-1)+60;
        var dialog=Stack("Decision","Dialog",sizes.ToArray(),fields.ToArray());
        return Band("Prompt","Plain",new[]{-1,-3,-1},Label("LeftSpace",""),
            Stack("DialogStack","Plain",new[]{-1,height,-1},Label("TopSpace",""),dialog,Label("BottomSpace","")),Label("RightSpace",""));
    }
}
