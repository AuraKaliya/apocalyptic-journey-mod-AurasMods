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
        private readonly Stack<(Page Page,int Battle,int Filter,int LogPage)> previous=new();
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
        private bool modal;
        internal bool Advanced {get;private set;}
        internal RecordsBook(RecordsPanel owner,ScopeRef scope){this.owner=owner;this.scope=scope;}

        internal void Load(string entry)
        {
            page=entry=="History"?Page.History:entry=="ReplayLibrary"?Page.Watch:Page.Scores;
            Reload();
            if(page==Page.Watch)Latest();
        }
        private void Reload()
        {
            var read=owner.records.ListRecords();
            unavailable=!read.IsSuccess?"读取冒险记录失败":!owner.scopes.HasLocalPlayer?"请先选择本人的存档":"";
            library=read.IsSuccess&&Self.Length>0?read.Value.Where(r=>r.Readable&&!r.Temporary&&r.Perspective==Self)
                .GroupBy(r=>SafeText(r.AdventureId,r.Id),StringComparer.Ordinal)
                .Select(g=>g.OrderBy(r=>r.Sealed).ThenByDescending(r=>r.LastSequence).ThenByDescending(r=>r.UpdatedUtc,StringComparer.Ordinal).First())
                .OrderByDescending(r=>r.UpdatedUtc,StringComparer.Ordinal).ToArray():Array.Empty<RecordInfo>();
            var selected=library.FirstOrDefault(r=>r.Id==item?.Id)??library.FirstOrDefault();
            Select(selected);
        }
        private void Select(RecordInfo? next)
        {
            Stop();previous.Clear();item=next;summary=null;
            fight=-1;filter=metric=logPage=rankPage=sourcePage=chartPage=0;byRole=false;
            subject=Self;career="";entries=null;readFailed=false;cachedScores.Clear();facts=null;people.Clear();aliases.Clear();
            if(next==null)return;
            var read=owner.RunSummary(next.Id);
            if(read.IsSuccess)summary=read.Value;
            unavailable=read.IsSuccess?"":"这次冒险的记录暂时无法读取";
            runPage=Math.Max(0,Array.IndexOf(ShownRuns(),next))/4;
            foreach(var member in Battles.SelectMany(b=>b.Members))Remember(member.Player,member.Name);
        }
        private void Navigate(Page dest,int battle=-1,bool link=false)
        {
            if(link&&page!=dest)previous.Push((page,fight,filter,logPage));
            if(!link)previous.Clear();
            if(dest==Page.Watch){Latest();return;}
            page=dest;
            if(dest==Page.Scores){fight=battle;rankPage=sourcePage=chartPage=0;}
            else if(link){filter=logPage=0;}
        }
        private void Back()
        {
            if(dialog.Length>0){dialog="";return;}
            if(session!=null)
            {
                if(review){review=false;return;}
                Stop();
                if(page==Page.Watch)page=Page.History;
                return;
            }
            if(previous.Count>0){(page,fight,filter,logPage)=previous.Pop();return;}
            owner.Clear();
        }
        internal void Dispose(){Stop();inputs.Clear();}
        internal void ReturnFromTools()
        {
            Advanced=false;Reload();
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
        private void Choose(string title,IEnumerable<(string Label,Action? Click)> rows)
        {
            if(session!=null)Pause();
            choices=rows.ToArray();dialog=title;choicePage=0;
        }
        private void Notice(string reason)=>Choose("对局记录",new (string,Action?)[]{(reason,null)});
        private void ChooseRun()
        {
            Choose("切换冒险",library.Select(r=>Option("更新于 "+Stamp(r.UpdatedUtc)+"　"+RoleLabel(r)+"　·　"+Mode(r),
                (Action?)(()=>{bool watch=session!=null||page==Page.Watch;favorites=false;Select(r);if(watch)Latest();}))));
        }
        private void DrawDialog()
        {
            modal=false;
            const string body="Dialog/Panel/",rows=body+"Choices/Viewport/Content/";
            ui.Text(body+"Heading/Label",dialog);ui.Rect(body+"Heading/Label",width:524);
            ui.Visible(body+"Heading/Rule",false);
            Bind(body+"Close","Close","关闭",Back);
            string currentTitle=dialog;
            var show=choices.Skip(choicePage*8).Take(8).ToList();
            if(choicePage>0)show.Insert(0,("‹  上一页",()=>{choicePage--;dialog=currentTitle;}));
            if((choicePage+1)*8<choices.Length)show.Add(("下一页  ›",()=>{choicePage++;dialog=currentTitle;}));
            int height=Math.Max(90,Math.Min(510,show.Count*72));
            ui.Rect(body.TrimEnd('/'),470,(786-height)/2,660,height+114);
            ui.Rect(body+"Choices",height:height);ui.Rect(body+"ChoicesTrack",height:height);
            ui.Rect(rows.TrimEnd('/'),height:show.Count*72);
            ui.Viewport(body+"Choices",dialog+choicePage);
            for(int i=0;i<10;i++)
            {
                string path=rows+"Row"+i;
                ui.Visible(path,i<show.Count);
                if(i>=show.Count)continue;
                var row=show[i];ui.Text(path+"/Label",row.Label);
                Selected(path,dialog=="排名依据"&&row.Label==Metrics[metric]);
                Bind(path,"Option"+i,row.Label,row.Click==null?null:()=>{dialog="";row.Click();});
            }
        }
        internal ViewComponent Render()
        {
            inputs.Clear();portraits.Clear();modal=dialog.Length!=0;
            ui=new PanelSheet("battlerecords.bundle","Assets/AuraTools/GUI/BattleRecords/BattleRecords.prefab","Assets/RecordsPalette.asset");
            ui.Visible("Journal",session==null);ui.Visible("Replay",session!=null);ui.Visible("Dialog",modal);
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
