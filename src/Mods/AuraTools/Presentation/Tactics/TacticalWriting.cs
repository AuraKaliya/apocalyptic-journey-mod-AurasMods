using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using G=Aura.Core.Api.GUI.GuiControls;

namespace AuraTools.Presentation;

internal sealed partial class TacticalAdvisor
{
    private IDisposable? organizing;
    private string suggestion="",original="";
    private KnowledgeArticle? writingArticle;
    private long writingGeneration;
    private void StopWriting()
    {
        writingGeneration++;writingArticle=null;
        var previous=organizing;organizing=null;original=suggestion="";previous?.Dispose();
    }
    private void Organize(KnowledgeArticle article)
    {
        var settings=api.Load();
        if(!settings.IsSuccess||settings.Value.AdviceModel<0){status="请先在顾问的模型服务中选择普通咨询模型。";return;}
        var config=settings.Value;
        var model=config.Models[config.AdviceModel];
        confirmation=($"仅将这一条的正文发送给「{model.Name}」整理，调用可能计费。请先移除私人内容。确认发送？",()=>
        {
            StopWriting();original=article.Body;
            var next=api.Load();
            if(!next.IsSuccess||next.Value.Revision!=config.Revision){status="设置已变化，请重新确认。";return;}
            long generation=writingGeneration;
            writingArticle=article;
            bool completed=false;
            var result=Workshop.PrepareText(original,reply=>
            {
                if(generation!=writingGeneration||!inWorkshop||!ReferenceEquals(editArticle,article))return;
                completed=true;organizing=null;
                if(original!=article.Body)status="正文已经改动，未采用旧建议。";
                else if(!reply.IsSuccess)status=reply.Error.Message;
                else{suggestion=reply.Value;status="请对照原文检查建议，采用后仍需保存。";}
                views.Refresh(panel!);
            });
            if(!result.IsSuccess){status=result.Error.Message;return;}
            if(completed||generation!=writingGeneration){result.Value.Dispose();return;}
            organizing=result.Value;status="正在整理这一条…";
        });
    }
    private void WriteBook(LibrarySave mode,bool cancel=false)
    {
        var saved=Workshop.SaveLibrary(bookDraft!,mode,cancel);
        if(!saved.IsSuccess&&saved.Error.Code==CoreErrorCode.Conflict)
        {confirmation=(saved.Error.Message,()=>WriteBook(mode,true));return;}
        if(!saved.IsSuccess){status=saved.Error.Message;return;}
        BrowseBooks(Books.Mine);
        status="已保存在本机。请在顾问设置中选取并应用。";
    }
    private void ShareBook(string id="")
    {
        if(bookDirty){status="请先保存更改，再分享。";return;}
        var draft=bookDraft!;
        confirmation=((id==""?"导出整本知识库":"仅导出所选条目")+"及作者、来源和依赖？请先确认正文不含私人信息。文件只写入本机发件箱。",()=>
        {
            if(bookDirty||bookDraft!=draft){status="草稿已更改，请重新核对。";return;}
            var result=Workshop.ExportLibrary(draft,id);
            if(!result.IsSuccess){status=result.Error.Message;return;}
            BrowseBooks(Books.Exports);status="已导出 "+result.Value;
        });
    }
    private static IEnumerable<KnowledgeArticle> DraftMatches(IEnumerable<KnowledgeArticle> entries,string query)
    {
        var words=query.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        if(words.Length==0)return entries;
        return entries.Where(a=>words.All(w=>Matches(a.Title,w)||Matches(a.Chapter,w)||Matches(a.Body,w)||
            Matches(a.Summary,w)||a.Aliases.Any(n=>Matches(n,w)))).OrderByDescending(a=>Matches(a.Title,query));
    }
    private void EditBook(List<ViewComponent> rows,LibraryDraft draft)
    {
        var book=draft.Library;
        void Field(string key,string name,string value,Action<string> set)=>
            rows.Add(Setting(name,"",Input("Input"+key,name,value,s=>{set(s);bookDirty=true;},false)));
        if(editArticle is {} a)
        {
            if(draft.Imported)
            {
                rows.Add(Title(a.Title));rows.Add(Note(a.Chapter));
                if(a.Summary!="")Lines(rows,a.Summary);
                if(a.Evidence!="")Lines(rows,a.Evidence);
                Lines(rows,a.Body);
                return;
            }
            rows.Add(Title("条目编辑"));
            Field("EntryTitle","标题",a.Title,s=>a.Title=s);
            Field("Chapter","章节",a.Chapter,s=>a.Chapter=s);
            Field("Abstract","摘要",a.Summary,s=>a.Summary=s);
            rows.Add(Note("正文必填　·　1 至 6000 字，支持 Markdown 文本"));
            handlers.Add("InputArticle",s=>{a.Body=s??"";bookDirty=true;});
            rows.Add(G.MultilineInput("InputArticle","条目正文",a.Body));
            if(organizing!=null)rows.Add(Link("StopWriting","停止整理",()=>{StopWriting();status="已停止。";}));
            else if(suggestion!=""&&ReferenceEquals(writingArticle,a))
            {
                rows.Add(Title("整理建议"));
                Lines(rows,suggestion);
                rows.Add(Row(Button("AdoptText","采用建议",()=>
                {
                    if(!ReferenceEquals(writingArticle,a)||a.Body!=original){status="正文已变化，请重新整理。";StopWriting();return;}
                    a.Body=suggestion;bookDirty=true;StopWriting();status="已更新草稿。";
                }),Button("DiscardText","保留原文",()=>{StopWriting();status="已保留原文。";})));
            }
            else rows.Add(Setting("整理经验","可选。只发送这一条，先预览再采用。",Link("Organize","用模型整理",()=>Organize(a))));
            rows.Add(Setting("关联对象",a.Objects.Count==0?"可按牌名或状态搜索。":"已关联 "+a.Objects.Count+" 个对象",
                Link("LinkObject","查找对象",()=>{selectors.Close();bookFilter=chapter="";sourceFilter=null;bookPage=0;connecting=true;})));
            if(a.Objects.Count>0)rows.Add(Link("Unlink","清除对象关联",()=>{a.Objects.Clear();bookDirty=true;}));
            Field("Aliases","搜索词（用逗号分隔）",string.Join("，",a.Aliases),s=>a.Aliases=s.Split(',','，').Select(x=>x.Trim()).Where(x=>x!="").Distinct().ToList());
            Field("Evidence","来源说明",a.Evidence,s=>a.Evidence=s);
            if(book.Entries.Count>1)
            {
                rows.Add(Title("关联条目"));
                if(book.Entries.Count>6)rows.Add(FilterBooks("FindRelated",relatedSearch,"搜索要关联的条目",v=>{relatedSearch=v;relatedPage=0;}));
                var choices=DraftMatches(book.Entries.Where(x=>x!=a),relatedSearch).ToArray();
                relatedPage=Math.Min(relatedPage,Math.Max(0,choices.Length-1)/10);
                if(choices.Length==0)rows.Add(Note("未找到可关联的条目。"));
                foreach(var other in choices.Skip(relatedPage*10).Take(10))
                {
                    string id="Relate"+sequence++;
                    handlers.Add(id,_=>{if(!a.Related.Remove(other.Id))a.Related.Add(other.Id);bookDirty=true;});
                    rows.Add(G.CheckBox(id,other.Title,a.Related.Contains(other.Id)));
                }
                if(choices.Length>10)rows.Add(BookPages(relatedPage,(relatedPage+1)*10<choices.Length,p=>relatedPage=p));
            }
            if(editing!=null)rows.Add(Button("ShareArticle","分享这一条",()=>ShareBook(a.Id),!bookDirty));
            if(book.Entries.Count>1)rows.Add(Link("RemoveArticle","移除条目",()=>confirmation=("从草稿移除这个条目及其关联？",()=>
            {
                book.Entries.Remove(a);foreach(var e in book.Entries)e.Related.Remove(a.Id);
                StopWriting();editArticle=null;bookDirty=true;entryPage=0;status="";
            })));
            return;
        }
        if(draft.Imported)
        {
            rows.Add(Title("导入预览"));
            Lines(rows,$"{book.Title} · {book.Version} · "+(book.Author==""?"未署名":book.Author));
            if(book.Summary!="")Lines(rows,book.Summary);
            if(draft.Comparison!="")
            {
                rows.Add(Note(draft.Comparison));
                if(draft.CanUpgrade)rows.Add(Link("UpgradeBook","升级本地版本",()=>
                    confirmation=("用新版本替换本地原件？旧版独有的条目将丢失。",()=>WriteBook(LibrarySave.Replace))));
                rows.Add(Note("返回会保留原件。另存副本会分配独立的知识库。"));
            }
            if(draft.Unavailable!="")rows.Add(Note(draft.Unavailable));
        }
        else
        {
            rows.Add(Title(editing==null?"新建知识库":"管理知识库"));
            Field("BookTitle","书名",book.Title,s=>book.Title=s);
            Field("BookSummary","简介",book.Summary,s=>book.Summary=s);
            Field("BookAuthor","作者（可选）",book.Author,s=>book.Author=s);
            Field("BookVersion","版本",book.Version,s=>book.Version=s);
        }
        if(book.GameBuild!="")rows.Add(Note("适用游戏版本　"+book.GameBuild));
        if(book.Requires.Count>0)Lines(rows,"依赖　"+string.Join("、",book.Requires));
        if(book.Entries.Count>4||editorSearch!="")
            rows.Add(FilterBooks("FindArticle",editorSearch,"在本书中搜索名称、分类、别名或正文",v=>{editorSearch=v;entryPage=0;}));
        var results=DraftMatches(book.Entries,editorSearch).ToArray();
        rows.Add(Title(editorSearch==""?"内容　·　"+book.Entries.Count+" 条":$"找到 {results.Length} 条　·　共 {book.Entries.Count} 条"));
        entryPage=Math.Min(entryPage,Math.Max(0,results.Length-1)/12);
        var cards=new List<ViewComponent>();
        foreach(var item in results.Skip(entryPage*12).Take(12))
        {
            string detail=item.Summary!=""?item.Summary:string.IsNullOrWhiteSpace(item.Body)?"待补正文":item.Body;
            cards.Add(Catalog("EditArticle"+cards.Count,item.Title,detail,item.Chapter,()=>
            {StopWriting();editArticle=item;relatedPage=0;relatedSearch="";}));
        }
        CatalogRows(rows,cards);
        if(results.Length>12)rows.Add(BookPages(entryPage,(entryPage+1)*12<results.Length,p=>entryPage=p));
        if(!draft.Imported)rows.Add(Link("AddArticle","添加条目",()=>
        {
            var item=new KnowledgeArticle{Id="n"+Guid.NewGuid().ToString("N"),Title="新条目",Chapter="战斗经验",Kind=KnowledgeKind.Experience};
            StopWriting();book.Entries.Add(item);editArticle=item;bookDirty=true;editorSearch=relatedSearch="";relatedPage=0;entryPage=(book.Entries.Count-1)/12;
        }));
        if(editing==null)return;
        rows.Add(Setting("分享知识包","导出前请先保存更改。",Button("ShareBook","导出整本",()=>ShareBook(),!bookDirty)));
        rows.Add(Link("RemoveBook","删除本机知识库",()=>confirmation=("删除本人这本知识库和全部条目？已导出的文件仍会保留。",()=>Remove(false))));
        void Remove(bool cancel)
        {
            var deleted=Workshop.DeleteLibrary(draft,cancel);
            if(!deleted.IsSuccess&&deleted.Error.Code==CoreErrorCode.Conflict)
            {confirmation=(deleted.Error.Message,()=>Remove(true));return;}
            if(!deleted.IsSuccess){status=deleted.Error.Message;return;}
            Draft.Libraries.RemoveAll(c=>c.Key==editing!.Key);
            BrowseBooks(Books.Mine);status="已删除。";
        }
    }
}
