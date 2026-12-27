using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using G=Aura.Core.Api.GUI.GuiControls;

namespace AuraTools.Presentation;

internal sealed partial class TacticalAdvisor
{
    private IKnowledgeWorkshop Workshop=>(IKnowledgeWorkshop)api;
    private string libraryFilter="",bookFilter="";
    private int libraryPage,bookPage,entryPage;
    private bool inWorkshop,standalone,bookDirty;
    private enum Books { Mine, Browse, Inbox, Exports }
    private Books bookshelf;
    private LibraryDraft? bookDraft;
    private LibraryInfo? editing;
    private LibraryHit? reading;
    private KnowledgeArticle? editArticle;
    private bool connecting;
    private string chapter="",editorSearch="",relatedSearch="",mineSearch="";
    private int relatedPage;
    private LibraryInfo? sourceFilter;
    private static bool Matches(string value,string query)=>value.IndexOf(query.Trim(),StringComparison.OrdinalIgnoreCase)>=0;
    private ViewComponent FilterBooks(string key,string query,string prompt,Action<string> filter)
    {
        handlers.Add(key,s=>filter(s??""));return G.Search(key,query,prompt);
    }
    private ViewComponent BookPages(int current,bool more,Action<int> go)=>
        Row(Button("BooksPrev","上一页",()=>go(current-1),current>0),Text("第 "+(current+1)+" 页"),Button("BooksNext","下一页",()=>go(current+1),more));
    private void LibraryCards(List<ViewComponent> rows)
    {
        var result=Workshop.Libraries(Draft);
        if(!result.IsSuccess){rows.Add(Note(result.Error.Message));return;}
        var all=result.Value;
        rows.Add(Setting("知识库选取　·　已选 "+all.Count(x=>x.Enabled),"所选资料可供模型按需查阅，不影响本地试算。",Link("ManageKnowledge","知识库工坊",()=>StartWorkshop(false))));
        if(all.Length>4||libraryFilter!="")
            rows.Add(FilterBooks("LibrarySearch",libraryFilter,"按书名、来源或作者搜索",v=>{libraryFilter=v;libraryPage=0;}));
        var filtered=all.Where(x=>Matches(x.Title+" "+x.Author+" "+x.Provider+" "+x.Summary,libraryFilter)).ToArray();
        libraryPage=Math.Min(libraryPage,Math.Max(0,filtered.Length-1)/4);
        if(filtered.Length==0)rows.Add(Note("没有匹配的资料。"));
        ViewComponent Card(int i)
        {
            var info=filtered[i];
            string key="Library"+i;
            if(info.Unavailable=="")handlers.Add(key,_=>Edit(()=>
            {
                Draft.Libraries.RemoveAll(c=>c.Key==info.Key);
                Draft.Libraries.Add(info.Select(!info.Enabled));
            }));
            string source=info.Personal?(info.Author==""?"我的资料":info.Author):info.Provider=="Game"?"游戏本体":info.Provider;
            string credit=info.Count==0?"暂不可用":$"{source}  ·  {info.Version}  ·  {info.Count} 条";
            return G.SelectionCard(key,info.Title,info.Unavailable!=""?info.Unavailable:
                info.Summary==""?"玩家整理的战斗经验":info.Summary,credit,info.Enabled,info.Unavailable=="",
                info.Personal?"Pin":info.Key.EndsWith("/Wiki",StringComparison.Ordinal)?"People":"Book");
        }
        for(int i=libraryPage*4;i<Math.Min(filtered.Length,libraryPage*4+4);i+=2)
            rows.Add(G.SelectionRow("LibraryPair"+i,Card(i),i+1<filtered.Length?Card(i+1):null));
        if(filtered.Length>4)rows.Add(BookPages(libraryPage,(libraryPage+1)*4<filtered.Length,p=>libraryPage=p));
    }
    private void StartWorkshop(bool direct)
    {
        inWorkshop=true;standalone=direct;BrowseBooks(Books.Mine);
    }
    private void ResetWorkshop()
    {
        inWorkshop=standalone=false;BrowseBooks(Books.Mine);
    }
    private bool showFolder;
    private void BrowseBooks(Books target)
    {
        StopWriting();bookshelf=target;bookFilter="";bookPage=entryPage=0;status="";
        bookDraft=null;editing=null;editArticle=null;reading=null;connecting=bookDirty=false;sourceFilter=null;
        showFolder=false;selectors.Close();chapter=editorSearch=relatedSearch=mineSearch="";relatedPage=0;
    }
    private void LeaveBook(Action action)
    {
        if(bookDirty)confirmation=("放弃这份尚未保存的知识库草稿？",action);
        else action();
    }
    private void QuitWorkshop()
    {
        if(standalone)Close();else ResetWorkshop();
    }
    private void WorkshopBack()
    {
        status="";
        if(openChoice!=""){selectors.Close();return;}
        if(connecting){connecting=false;bookFilter=chapter="";bookPage=0;sourceFilter=null;return;}
        if(editArticle!=null){StopWriting();editArticle=null;return;}
        if(bookDraft!=null){LeaveBook(()=>{bookDraft=null;editing=null;bookDirty=false;});return;}
        if(reading!=null){reading=null;return;}
        QuitWorkshop();
    }
    private void LoadBook(Result<LibraryDraft> draft,LibraryInfo? from=null)
    {
        if(!draft.IsSuccess){status=draft.Error.Message;return;}
        editorSearch=relatedSearch="";relatedPage=0;bookDraft=draft.Value;editing=from;entryPage=0;editArticle=null;connecting=false;
        bookDirty=from==null&&!bookDraft.Imported;status="";
    }
    private void NewBook()=>LoadBook(Workshop.Create());
    private ViewComponent RenderWorkshop()
    {
        var nav=new List<ViewComponent>{Title("资料管理")};
        void Tab(Books target,string label)
        {
            string key="Books"+target;
            handlers.Add(key,_=>LeaveBook(()=>BrowseBooks(target)));
            nav.Add(G.Category(key,label,bookshelf==target));
        }
        Tab(Books.Mine,"我的知识库");Tab(Books.Browse,"查阅与摘录");Tab(Books.Inbox,"导入资料");Tab(Books.Exports,"我的分享");
        var rows=new List<ViewComponent>();
        string section=bookshelf.ToString();
        if(connecting){section="Objects";BookBrowser(rows,true);}
        else if(bookDraft!=null)
        {
            section=editArticle!=null?"Article/"+editArticle.Id:bookDraft.Imported?"Import":"Editor";
            EditBook(rows,bookDraft);
        }
        else if(reading!=null)
        {
            section="Read";
            var page=Workshop.ReadArticle(reading.Key,reading.Article);
            if(!page.IsSuccess)rows.Add(Note(page.Error.Message));
            else
            {
                rows.Add(Setting(page.Value.Title,reading.Source,Link("StudyArticle","摘录为草稿",()=>LoadBook(Workshop.Create(reading.Key,reading.Article)))));
                if(page.Value.Evidence!="")Lines(rows,page.Value.Evidence);
                Lines(rows,page.Value.Body);
            }
        }
        else if(bookshelf==Books.Mine)
        {
            rows.Add(Setting("我的知识库","修改后需要在顾问设置中重新选取。",Link("NewBook","新建知识库",NewBook)));
            rows.Add(Setting("战斗复盘模板","分开记录局面、选择和实际结果。",Link("StudyTemplate","使用模板",()=>
            {
                NewBook();if(bookDraft==null)return;
                bookDraft.Library.Title="战斗复盘";
                editArticle=bookDraft.Library.Entries[0];editArticle.Title="一次关键选择";
                editArticle.Body="当时的局面\n\n我的选择与原因\n\n实际结果\n\n适用条件与例外";
            })));
            var list=Workshop.Libraries(Draft);
            if(!list.IsSuccess)rows.Add(Note(list.Error.Message));
            else
            {
                var mine=list.Value.Where(x=>x.Personal).ToArray();
                if(mine.Length==0)rows.Add(Note("从空白笔记开始，或在「查阅与摘录」中选一条资料作为起点。"));
                if(mine.Length>4||mineSearch!="")rows.Add(FilterBooks("MineSearch",mineSearch,"搜索书名或作者",v=>{mineSearch=v;bookPage=0;}));
                var results=mine.Where(b=>Matches(b.Title+" "+b.Author+" "+b.Summary,mineSearch)).ToArray();
                bookPage=Math.Min(bookPage,Math.Max(0,results.Length-1)/12);
                var cards=new List<ViewComponent>();
                foreach(var item in results.Skip(bookPage*12).Take(12))
                    cards.Add(Catalog("EditBook"+cards.Count,item.Title,
                        item.Unavailable!=""?item.Unavailable:$"{item.Count} 条  ·  {item.Version}  "+item.Author,
                        item.Enabled?"已选取":"未选取",()=>LoadBook(Workshop.OpenLibrary(item.Key),item)));
                CatalogRows(rows,cards);
                if(mine.Length>0&&results.Length==0)rows.Add(Note("没有找到这本资料，试试作者名或部分书名。"));
                if(results.Length>12)rows.Add(BookPages(bookPage,(bookPage+1)*12<results.Length,p=>bookPage=p));
            }
        }
        else if(bookshelf==Books.Browse)BookBrowser(rows,false);
        else
        {
            bool sent=bookshelf==Books.Exports;
            rows.Add(G.ContextBar("ExchangeTitle",Title(sent?"我的分享":"导入资料"),Link("ReloadBooks","刷新列表",()=>bookPage=0)));
            rows.Add(Note(sent?"分享文件仅保存到本机，可自行分发。":"将知识包、Markdown 或纯文本放入收件箱，刷新后选取文件预览。"));
            handlers.Add("Folder",_=>showFolder=!showFolder);
            rows.Add(G.Fold("Folder",sent?"查看分享位置":"查看收件箱位置",showFolder,()=>
                new[]{Text("ModsData / AuraCore / Tactics / Exchange / Knowledge / "+(sent?"Outbox":"Inbox"))}));
            var result=Workshop.ExchangeFiles(sent);
            if(!result.IsSuccess)rows.Add(Note(result.Error.Message));
            else
            {
                if(result.Value.Length>6||bookFilter.Length>0)
                    rows.Add(FilterBooks("FindFile",bookFilter,"搜索文件名",v=>{bookFilter=v;bookPage=0;}));
                var files=GuiDirectory.Filter(result.Value,bookFilter,n=>n);
                bookPage=Math.Min(bookPage,Math.Max(files.Length-1,0)/10);
                if(files.Length==0)rows.Add(Note(bookFilter.Length>0?"没有匹配的文件。":sent?"分享知识库后，文件会列在这里。":"收件箱为空。"));
                int n=0;
                foreach(string name in files.Skip(bookPage*10).Take(10))
                    rows.Add(sent?Text(name):Catalog("ImportBook"+n++,name,"预览后再决定是否导入","预览",()=>LoadBook(Workshop.PreviewImport(name))));
                if(files.Length>10)rows.Add(BookPages(bookPage,(bookPage+1)*10<files.Length,p=>bookPage=p));
            }
        }
        selectors.EndFrame();
        bool nested=bookDraft!=null||reading!=null;
        var header=G.DetailHeader("BooksHeader",G.Heading("BooksTitle","知识库工坊"),
            Button(nested?"CloseWorkshop":"TacticBack","关闭",openChoice!=""&&!nested?Back:()=>LeaveBook(QuitWorkshop)),nested?Button("TacticBack","返回",Back):null);
        string info=status!=""?status:bookDirty?"草稿尚未保存":
            bookshelf==Books.Browse&&!nested?"点条目查看全文，选择来源可生成整本草稿":"仅保存在本机，导入后默认不启用";
        ViewComponent main=bookDraft==null||connecting?Button("FinishBooks",standalone?"完成":"返回顾问",()=>LeaveBook(QuitWorkshop)):
            editArticle!=null?Button("FinishArticle",bookDraft!.Imported?"返回预览":"完成编辑",Back,true,true):
            bookDraft.Imported&&bookDraft.Comparison!=""?Button("CopyBook","另存副本",()=>WriteBook(LibrarySave.Copy),true,true):
            Button("SaveBook",bookDraft.Imported?"确认导入":"保存知识库",()=>WriteBook(editing==null?LibrarySave.Create:LibrarySave.Replace),true,true);
        return G.Detail("BooksWorkspace",GuiDetailLayout.Form,header,G.PreferencePanes("BooksSplit",nav,section,rows),
            G.DetailLine("BookFooter","detail.inventory-actions",Text(info),main),"TacticBack",openChoice!=""?"收起选项":nested?"返回上一级":standalone?"返回妙妙工具":"返回顾问");
    }
    private ViewComponent Catalog(string id,string name,string summary,string tag,Action open)
    {
        handlers.Add(id,_=>open());
        return G.CatalogItem(id,string.IsNullOrWhiteSpace(name)?"未命名条目":name,summary,tag);
    }
    private static void CatalogRows(List<ViewComponent> rows,List<ViewComponent> cards)
    {
        for(int i=0;i<cards.Count;i+=2)
            rows.Add(G.CatalogRow("Pair"+cards[i].Key,cards[i],i+1<cards.Count?cards[i+1]:null));
    }
    private ViewComponent BookPageInput(int count)
    {
        handlers.Add("GoBookPage",v=>{
            if(int.TryParse(v,out int page)&&page>0&&page<=count){bookPage=page-1;status="";}
            else status="请输入 1 至 "+count+" 的页码。";
        });
        return new ViewComponent("GoBookPage",ComponentKind.ConfirmedInput,(bookPage+1).ToString(),accessibleName:"跳转到页码，共 "+count+" 页");
    }
    private void BookBrowser(List<ViewComponent> rows,bool associate)
    {
        var list=Workshop.Libraries(Draft);
        if(!list.IsSuccess){rows.Add(Note(list.Error.Message));return;}
        var sources=list.Value.Where(v=>v.Unavailable=="").ToArray();
        int current=Array.FindIndex(sources,v=>v.Key==sourceFilter?.Key)+1;
        if(current>0)sourceFilter=sources[current-1];
        else if(sourceFilter!=null){sourceFilter=null;chapter="";bookPage=0;status="原资料已卸载，正在显示可用资料。";}
        rows.Add(FilterBooks("BookSearch",bookFilter,associate?"查找要关联的卡牌、角色或状态":"搜索名称、别名或正文，多个关键词用空格分隔",v=>{bookFilter=v;bookPage=0;}));
        var result=Workshop.Browse(bookFilter,sourceFilter?.Key??"",chapter,bookPage,associate);
        if(!result.IsSuccess){rows.Add(Note(result.Error.Message));return;}
        var page=result.Value;
        var chapters=page.Chapters;
        if(chapter!=""&&!chapters.Contains(chapter))chapters=chapters.Append(chapter).ToArray();
        rows.Add(G.DetailLine("BookFilters","detail.filter-row",
            Selector("Source",current,new[]{"全部来源"}.Concat(sources.Select(b=>b.Title+" · "+b.Count+" 条")).ToArray(),
                i=>{sourceFilter=i==0?null:sources[i-1];chapter="";bookPage=0;}),
            Selector("Chapter",Array.IndexOf(chapters,chapter)+1,new[]{"全部分类"}.Concat(chapters).ToArray(),
                i=>{chapter=i==0?"":chapters[i-1];bookPage=0;})));
        bookPage=page.Page;
        string label=page.Total+" 条"+(page.PageCount>1?"   ·   共 "+page.PageCount+" 页":"");
        if(page.PageCount>1)
        {
            rows.Add(G.DetailLine("BrowsePages","detail.catalog-nav",Text(label),
                Button("BooksPrev","上一页",()=>bookPage--,bookPage>0),
                BookPageInput(page.PageCount),
                Button("BooksNext","下一页",()=>bookPage++,bookPage+1<page.PageCount)));
        }
        else rows.Add(Text(label));
        if(!associate&&sourceFilter is {} selected)
            rows.Add(Setting("从整本资料制作知识库","复制全部 "+selected.Count+" 条，保留原件。",Link("StudyVolume","生成整本草稿",()=>LoadBook(Workshop.Create(selected.Key)))));
        var cards=new List<ViewComponent>();
        foreach(var hit in page.Items)
        {
            var summary=hit.Summary==""?hit.Book:hit.Summary;
            if(sourceFilter==null&&hit.Book!=""&&summary!=hit.Book&&hit.Book!="游戏本体")summary=hit.Book+" · "+summary;
            cards.Add(Catalog("ReadBook"+cards.Count,hit.Title,summary,hit.Badge,()=>
            {
                if(!associate){reading=hit;return;}
                var entry=editArticle!;
                foreach(var obj in hit.Objects)
                    if(!entry.Objects.Contains(obj)&&entry.Objects.Count<20)entry.Objects.Add(obj);
                if(hit.Title.Length<=72&&!entry.Aliases.Contains(hit.Title)&&entry.Aliases.Count<12)entry.Aliases.Add(hit.Title);
                bookDirty=true;WorkshopBack();
            }));
        }
        CatalogRows(rows,cards);
        if(cards.Count==0)
        {
            rows.Add(Note(associate?"没有找到可关联的对象。":"没有找到相符的条目。"));
            if(bookFilter!=""||sourceFilter!=null||chapter!="")
                rows.Add(Link("ResetSearch","清空搜索和筛选",()=>{bookFilter=chapter="";sourceFilter=null;bookPage=0;}));
        }
    }
}
