using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;

namespace AuraTools.Presentation;

internal sealed partial class RecordsPanel
{
    private sealed partial class RecordsBook
    {
        private const string Header="Journal/Header/",Dpt="Journal/Dpt/",Log="Journal/Adventure/";
        private const string Gold="F8D990",Muted="BCBEDB";
        private static readonly string[] Colors={"F5C36F","8ED2FE","EF9CAA","8CE2CD"};
        private enum Page { Scores,History,Watch }
        private readonly RecordsPanel owner;
        private readonly ScopeRef scope;
        private readonly Dictionary<string,Action> inputs=new(StringComparer.Ordinal);
        private readonly Dictionary<string,CharacterAppearance> portraits=new(StringComparer.Ordinal);
        private readonly Stack<(Page Page,int Battle,int Filter,int LogPage,int Anchor,int Revision)> previous=new();
        private readonly Dictionary<(ContentKind,string),ContentSnapshot?> definitions=new();
        private RecordInfo[] library=Array.Empty<RecordInfo>();
        private RecordInfo? item;
        private AdventureRunSummary? summary;
        private IReadOnlyList<RecordedBattleLink> Battles=>summary?.Battles??Array.Empty<RecordedBattleLink>();
        private string Self=>owner.scopes.HasLocalPlayer?owner.scopes.LocalPlayer.Id:"";
        private string id=>item!.Id;
        private Page page;
        private int fight=-1,filter,logPage,runPage;
        private bool favorites;
        private PanelSheet ui=null!;
        private string unavailable="";
        private string dialog="";
        private (string Label,Action? Click)[] choices=Array.Empty<(string,Action?)>();
        private int choicePage;
        private (string Key,string Label,Action Click)[] choiceTools=Array.Empty<(string,string,Action)>();
        private bool modal;
        internal bool Advanced {get;private set;}
        internal RecordsBook(RecordsPanel owner,ScopeRef scope){this.owner=owner;this.scope=scope;}

        internal void Load(string entry)
        {
            page=entry=="History"?Page.History:entry=="ReplayLibrary"?Page.Watch:Page.Scores;
            Reload();
            if(page==Page.Watch)Latest();
        }
        private void Reload(bool keepPosition=false)
        {
            var read=owner.records.ListRecords();
            unavailable=!read.IsSuccess?"读取冒险记录失败":!owner.scopes.HasLocalPlayer?"请先选择本人的存档":"";
            library=read.IsSuccess&&Self.Length>0?read.Value.Where(r=>r.Readable&&!r.Temporary&&r.Perspective==Self)
                .GroupBy(r=>SafeText(r.AdventureId,r.Id),StringComparer.Ordinal)
                .Select(g=>g.OrderBy(r=>r.Sealed).ThenByDescending(r=>r.LastSequence).ThenByDescending(r=>r.UpdatedUtc,StringComparer.Ordinal).First())
                .OrderByDescending(r=>r.UpdatedUtc,StringComparer.Ordinal).ToArray():Array.Empty<RecordInfo>();
            var selected=library.FirstOrDefault(r=>r.Id==item?.Id)??library.FirstOrDefault();
            Select(selected,keepPosition);
        }
        private void Select(RecordInfo? next,bool keepPosition=false)
        {
            bool same=keepPosition&&next!=null&&item!=null&&next.Id==item.Id&&next.Perspective==item.Perspective;
            var before=Battles;
            Stop();item=next;summary=null;
            entries=null;readFailed=false;cachedScores.Clear();eventsBySequence.Clear();facts=null;people.Clear();aliases.Clear();
            if(!same)
            {
                previous.Clear();fight=-1;filter=metric=logPage=rankPage=sourcePage=chartPage=scopeAnchor=0;
                byRole=false;subject=Self;career="";scopeRevision=++nextScopeRevision;
            }
            if(next==null)return;
            var read=owner.RunSummary(next.Id);
            if(read.IsSuccess)summary=read.Value;
            unavailable=read.IsSuccess?"":"这次冒险的记录暂时无法读取";
            if(same&&!before.Select(b=>b.Id).SequenceEqual(Battles.Select(b=>b.Id)))
            {
                // A management operation can remove a battle. Never transfer selection by ordinal.
                previous.Clear();
                string? selected=fight>=0&&fight<before.Count?before[fight].Id:null;
                fight=selected==null?-1:Battles.ToList().FindIndex(b=>b.Id==selected);
                scopeAnchor=Math.Max(0,fight);scopeRevision=++nextScopeRevision;
                rankPage=sourcePage=chartPage=logPage=0;
            }
            var shown=ShownRuns();
            runPage=same?Math.Min(runPage,Math.Max(0,shown.Length-1)/4):Math.Max(0,Array.IndexOf(shown,next))/4;
            foreach(var member in Battles.SelectMany(b=>b.Members))Remember(member.Player,member.Name);
        }
        private void Navigate(Page dest,int battle=-1,bool link=false,bool fromRow=false)
        {
            if(link&&page!=dest)previous.Push((page,fight,filter,logPage,scopeAnchor,scopeRevision));
            if(!link)previous.Clear();
            if(dest==Page.Watch){Latest();return;}
            page=dest;
            if(dest==Page.Scores)
            {
                fight=battle;rankPage=sourcePage=chartPage=0;
                if(battle>=0)
                {
                    scopeAnchor=battle;
                    if(!fromRow)scopeRevision=++nextScopeRevision;
                }
            }
            else if(link){filter=logPage=0;}
        }
        private void Back()
        {
            if(dialog.Length>0){dialog="";CloseRunChooser();return;}
            if(session!=null)
            {
                if(review){review=false;return;}
                Stop();
                if(page==Page.Watch)page=Page.History;
                return;
            }
            if(previous.Count>0){(page,fight,filter,logPage,scopeAnchor,scopeRevision)=previous.Pop();return;}
            owner.Clear();
        }
        internal void Dispose(){Stop();inputs.Clear();}
        internal void ReturnFromTools()
        {
            Advanced=false;Reload(keepPosition:true);
            if(page==Page.Watch)page=Page.History;
        }
        private void Tools()
        {
            Stop();Advanced=true;owner.reader="DamageHistory";
            owner.ResetSelected();owner.RefreshList();
        }
        internal bool Activate(ViewAction action)
        {
            if(session!=null&&action.Key=="Seek"+segment!.FirstSequence&&dialog.Length==0&&int.TryParse(action.Value,out int value)&&value>=0&&value<=10000)
            {SeekTime(value);return true;}
            if(!inputs.TryGetValue(action.Key,out var run))return false;
            run();return true;
        }
        private void Bind(string path,string key,string label,Action? run)
        {
            if(modal||run==null)return;
            inputs.Add(key,run);ui.Button(path,key,label);
        }
        private void Key(string key,Action action)
        {
            if(modal)return;
            inputs.Add(key,action);ui.Shortcut(key,key);
        }
        private void Selected(string path,bool active,bool tile=false)
        {
            ui.Image(path,tile?(active?"CandidateSelected":"Candidate"):(active?"SegmentSelected":"ButtonFace"),pixelBorder:true);
            if(tile)ui.Visible(path+"/Focus",active);
            else ui.Image(path+"/Rim",active?"PrimaryRim":"ButtonRim",pixelBorder:true);
        }
        private void Extra(string parent,string name,int x,int y,int width,string label,Action? action)
        {
            var path=parent+name;
            ui.Repeat(path,Log+"Favorites",x,y);
            ui.Rect(path,width:width);ui.Rect(path+"/Label",width:width-6);
            ui.Text(path+"/Label",label,action==null?Muted:Gold);
            Bind(path,name,label,action);
        }
        private static (string Label,Action? Click) Option(string label,Action click)=>(label,click);
        private void Choose(string title,IEnumerable<(string Label,Action? Click)> rows,params (string Key,string Label,Action Click)[] tools)
        {
            if(session!=null)Pause();
            choices=rows.ToArray();dialog=title;choicePage=0;choiceTools=tools;
        }
        private void Notice(string reason)=>Choose("对局记录",new (string,Action?)[]{(reason,null)});
        private (string Role,string Month,string Result,bool Favorites)? beforeChooser;
        private void CloseRunChooser()
        {
            if(beforeChooser is not {} original)return;
            (roleFilter,monthFilter,resultFilter,favorites)=original;
            beforeChooser=null;
        }
        private void ChooseRun()
        {
            beforeChooser??=(roleFilter,monthFilter,resultFilter,favorites);
            var runs=ShownRuns();
            var rows=new List<(string Label,Action? Click)>();
            var tools=new List<(string,string,Action)>();
            if(library.Length>1||HasFilters||favorites)
            {
                tools.Add(("RunFilter","筛选    "+runs.Length+" / "+library.Length,()=>EditRunFilter(ChooseRun)));
                tools.Add(("RunStars",favorites?"★  查看全部":"☆  只看收藏",()=>{favorites=!favorites;ChooseRun();}));
            }
            if(runs.Length==0)rows.Add(("没有符合条件的冒险",null));
            foreach(var r in runs)rows.Add(Option(((r.Favorite||r.HasFavorites)?"★ ":"")+Stamp(r.UpdatedUtc)+"　"+RoleLabel(r)+"　·　"+Mode(r),
                ()=>{bool watch=session!=null||page==Page.Watch;beforeChooser=null;Select(r);if(watch)Latest();}));
            Choose("切换冒险",rows,tools.ToArray());
        }
        private void DrawDialog()
        {
            modal=false;
            const string body="Dialog/Panel/",rows=body+"Choices/Viewport/Content/";
            ui.Text(body+"Heading/Label",dialog);ui.Rect(body+"Heading/Label",width:524);
            ui.Visible(body+"Heading/Rule",false);
            Bind(body+"Close","Close","关闭",Back);
            const int size=8;
            int pages=Math.Max(1,(choices.Length+size-1)/size);
            choicePage=Math.Clamp(choicePage,0,pages-1);
            var show=choices.Skip(choicePage*size).Take(size).ToArray();
            int step=choices.Length>4?58:72;
            int height=Math.Max(86,(pages>1?size:show.Length)*step);
            int offset=choiceTools.Length>0?56:0;
            int total=height+114+offset+(pages>1?54:0);
            ui.Rect(body.TrimEnd('/'),470,(900-total)/2,660,total);
            for(int i=0;i<choiceTools.Length;i++)
            {
                var command=choiceTools[i];
                Extra(body,command.Key,34+294*i,82,288,command.Label,()=>{dialog="";command.Click();});
            }
            if(pages>1)
            {
                int line=height+offset+91;
                Extra(body,"ChooserPrev",36,line,168,"‹ 上页",choicePage>0?()=>choicePage--:null);
                Extra(body,"ChooserPage",208,line,244,$"{choicePage+1} / {pages}    ·    共 {choices.Length} 项",null);
                Extra(body,"ChooserNext",456,line,168,"下页 ›",choicePage+1<pages?()=>choicePage++:null);
            }
            ui.Rect(body+"Choices",y:87+offset,height:height);
            ui.Visible(body+"ChoicesTrack",false);
            ui.Rect(rows.TrimEnd('/'),height:height);
            ui.Viewport(body+"Choices",dialog+choicePage);
            for(int i=0;i<10;i++)
            {
                string path=rows+"Row"+i;
                ui.Visible(path,i<show.Length);
                if(i>=show.Length)continue;
                var row=show[i];
                ui.Rect(path,y:i*step,height:step-5);
                ui.Rect(path+"/Label",height:step-5);
                ui.Rect(path+"/Rim",height:step-5);
                ui.Text(path+"/Label",row.Label);
                bool picked=dialog=="排名依据"&&row.Label==Metrics[metric];
                Selected(path,picked);
                ui.Visible(path+"/Rim",picked);
                if(!picked)ui.Tint(path,i%2==0?"FFFFFF98":"FFFFFF52");
                Bind(path,"Option"+i,row.Label,row.Click==null?null:()=>{dialog="";row.Click();});
            }
        }
        internal ViewComponent Render()
        {
            inputs.Clear();portraits.Clear();modal=dialog.Length!=0;
            ui=new PanelSheet("battlerecords.bundle","Assets/AuraTools/GUI/BattleRecords/BattleRecords.prefab","Assets/RecordsPalette.asset");
            ui.Visible("Journal",session==null);ui.Visible("Replay",session!=null);ui.Visible("Dialog",modal);
            ui.Group("Journal",!modal);ui.Group("Replay",!modal);
            if(session!=null)DrawReplay();
            else DrawJournal();
            if(modal)DrawDialog();
            var view=ViewComponent.PanelWindow(ui,portraits,owner.Clear);
            return session!=null?view.WithPlayback("Replay/Field",session):view;
        }
        private void DrawJournal()
        {
            bool history=page==Page.History;
            ui.Visible(Header+"Back",previous.Count>0);ui.Visible(Header+"Crest",previous.Count==0);
            if(previous.Count>0)Bind(Header+"Back","Back","返回",Back);
            Bind(Header+"Close","Close","关闭",owner.Clear);
            ui.Rect(Header+"Fillet",width:106);
            ui.Repeat(Header+"Tools",Header+"Tab0",332,10);
            ui.Rect(Header+"Tools",width:138);ui.Rect(Header+"Tools/Rim",width:138);ui.Rect(Header+"Tools/Label",width:132);
            Selected(Header+"Tools",false);
            ui.Text(Header+"Tools/Label","记录管理");
            Bind(Header+"Tools","Tools","记录管理",Tools);
            for(int i=0;i<3;i++)
            {
                int tab=i;
                Selected(Header+"Tab"+i,(int)page==i);
                Bind(Header+"Tab"+i,"Tab"+i,new[]{"DPT 统计","场次信息","战斗回放"}[i],()=>Navigate((Page)tab));
            }
            ui.Visible(Header+"Adventure",item!=null);
            if(item!=null)
            {
                string title=history?(item.Favorite?"★   已收藏":"☆   收藏"):Mode(item)+"　│　"+Stamp(Started(item,summary))+"   ﹀";
                ui.Text(Header+"Adventure/Label",title);
                Bind(Header+"Adventure","Adventure",title,history?Favorite:ChooseRun);
            }
            bool empty=item==null||summary==null||!history&&(Battles.Count==0||page==Page.Watch);
            if(!empty&&!history)empty=!DrawScores();
            ui.Visible("Journal/Dpt",!empty&&!history);ui.Visible("Journal/Adventure",!empty&&history);ui.Visible("Journal/Empty",empty);
            if(!empty){if(history)DrawHistory();return;}
            var titleText=readFailed?"战斗记录未能完整读取":unavailable!=""?unavailable:item==null?"还没有本人的冒险记录":Battles.Count==0?"这次冒险还没有战斗":
                page==Page.Watch?"本局没有可播放的战斗":"本局暂时没有可用的战斗统计";
            ui.Text("Journal/Empty/Headline",titleText);
            ui.Text("Journal/Empty/Message",item==null?"在对局记录中开启数据记录后，后续冒险会保存在这里。":
                page==Page.Watch?"完整记录可以回看战场，已保留的统计和历程仍可查看。":"可到场次信息查看历程，或切换冒险。");
            bool retry=item==null||readFailed||summary==null&&library.Length<=1;
            string label=retry?"重新读取":"切换冒险";
            ui.Text("Journal/Empty/Choose/Label",label);
            Bind("Journal/Empty/Choose","Choose",label,retry?()=>{owner.ClearRecordCaches();Reload();}:ChooseRun);
        }
        private static string Started(RecordInfo info,AdventureRunSummary? data)=>SafeText(data?.StartedUtc,info.UpdatedUtc);
        private static string Stamp(string utc,string format="MM月dd日  HH:mm")=>
            DateTimeOffset.TryParse(utc,out var time)?time.ToLocalTime().ToString(format):"时间未记录";
        private static string Mode(RecordInfo info)=>SafeText(info.Mode,"冒险");
        private static string RoleLabel(RecordInfo info)=>SafeText(info.Role,"冒险记录");
        private ContentSnapshot? Resolve(ContentKind kind,string key)
        {
            if(string.IsNullOrWhiteSpace(key)||owner.content==null)return null;
            if(definitions.TryGetValue((kind,key),out var cached))return cached;
            var result=owner.content.ResolveNative(kind,key,scope);
            return definitions[(kind,key)]=result.IsSuccess&&result.Value.IsAvailable?result.Value:null;
        }
    }
}
