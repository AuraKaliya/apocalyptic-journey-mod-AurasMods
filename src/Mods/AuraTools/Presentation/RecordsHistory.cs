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
        private sealed class Entry
        {
            internal int Kind,Index=-1;
            internal string Time="",Stage="",Name="",Summary="",Title="";
            internal ContentSnapshot? Asset;
        }
        private List<Entry>? entries;
        private bool incomplete;
        private string roleFilter="",monthFilter="",resultFilter="";
        private bool HasFilters=>roleFilter!=""||monthFilter!=""||resultFilter!="";
        private static string Month(RecordInfo info)=>Stamp(info.UpdatedUtc,"yyyy 年 MM 月");
        private string Outcome(RecordInfo info)
        {
            var read=owner.RunSummary(info.Id);
            return read.IsSuccess?SafeText(read.Value.Status,"未记录"):"暂不可读";
        }
        private RecordInfo[] ShownRuns()=>library.Where(r=>(!favorites||r.Favorite||r.HasFavorites)&&
            (roleFilter==""||RoleLabel(r)==roleFilter)&&(monthFilter==""||Month(r)==monthFilter)&&
            (resultFilter==""||Outcome(r)==resultFilter)).ToArray();
        private void FilterRuns()=>EditRunFilter(Reselect);
        private void EditRunFilter(Action refresh)
        {
            void Options(string title,Func<RecordInfo,string> name,Action<string> change)
            {
                Choose(title,library.Select(name).Distinct().Prepend("").Select(value=>
                    Option(value==""?"全部":value,()=>{change(value);refresh();})));
            }
            Choose("筛选冒险",new[]{
                Option("角色    "+(roleFilter==""?"全部":roleFilter),()=>Options("角色",RoleLabel,v=>roleFilter=v)),
                Option("更新月份    "+(monthFilter==""?"全部":monthFilter),()=>Options("更新月份",Month,v=>monthFilter=v)),
                Option("冒险结果    "+(resultFilter==""?"全部":resultFilter),()=>Options("冒险结果",Outcome,v=>resultFilter=v)),
                Option("清空筛选",()=>{roleFilter=monthFilter=resultFilter="";favorites=false;refresh();})});
        }
        private void Reselect()
        {
            var matches=ShownRuns();runPage=0;
            if(matches.Length==0)return;
            if(item==null||!matches.Contains(item))Select(matches[0]);
            else runPage=Array.IndexOf(matches,item)/4;
        }
        private void Favorite()
        {
            var changed=owner.records.SetRecordFavorite(id,!item!.Favorite);
            if(!changed.IsSuccess){Notice("收藏状态未能保存，请重试。");return;}
            int at=Array.IndexOf(library,item);
            library[at]=item=changed.Value;
            owner.ClearRecordCaches();
            if(!item.Favorite)favorites=false;
            runPage=Array.IndexOf(ShownRuns(),item)/4;
        }
        private static string Floor(string? value)=>int.TryParse(value,out int floor)&&floor>=0?$"第 {floor} 层":"";
        private static string Duration(AdventureRunSummary? data)
        {
            if(data?.DurationMilliseconds is not long ms)return "时长未记录";
            return (data.DurationPartial?"已记 ":"")+(ms<60000?"不足 1 分钟":ms/60000+" 分钟");
        }
        private void ReadHistory()
        {
            if(entries!=null)return;
            entries=new List<Entry>();incomplete=false;
            LoadFacts();
            var journal=new List<AdventureJournalEntry>();
            if(owner.records is IAdventureOverviewApi api)
            {
                while(true)
                {
                    var next=api.ReadTimeline(id,journal.Count,100);
                    if(!next.IsSuccess){incomplete=true;break;}
                    journal.AddRange(next.Value.Entries);
                    if(!next.Value.HasMore||next.Value.Entries.Count==0)break;
                }
            }
            string stage="";
            foreach(var row in journal.OrderBy(r=>r.TimeUtc,StringComparer.Ordinal).ThenBy(r=>r.Order))
            {
                if(row.Event=="MapAdvanced"){stage=Floor(row.Choice);continue;}
                if(row.Event is "AdventureOpened" or "AdventureResumed" or "AdventureClosed")
                {
                    entries.Add(new Entry{Time=row.TimeUtc,Stage=stage,Title=Mode(item!),Name=row.Event switch{
                        "AdventureOpened"=>"启程","AdventureResumed"=>"继续冒险",_=>"结束冒险"}});
                    continue;
                }
                foreach(var change in row.Changes.Where(c=>c.Container is "Deck" or "Reserve" or "Relic" or "StoredRelic"))
                {
                    bool card=change.Container is "Deck" or "Reserve";
                    bool added=change.After>change.Before;
                    string label=change.Container switch{"Deck"=>"牌组","Relic"=>"遗物","Reserve"=>"未装备","StoredRelic"=>"背包",_=>""};
                    var data=Resolve(card?ContentKind.Card:ContentKind.Relic,change.Definition);
                    string name=data!=null&&data.Name!=change.Definition?SafeText(data.Name,""): "";
                    if(name=="")name=card?"卡牌未记录":"遗物未记录";
                    int? end=change.Container switch{"Deck"=>row.DeckSize,"Relic"=>row.EquippedRelics,_=>null};
                    int delta=row.Changes.Where(c=>c.Container==change.Container).Sum(c=>c.After-c.Before);
                    string changeText=end.HasValue&&end.Value-delta>=0?$"{end.Value-delta} → {end.Value}":(added?"+":"")+(change.After-change.Before);
                    entries.Add(new Entry{Time=row.TimeUtc,Stage=stage,Kind=card?2:3,Asset=data,Name=name,
                        Title=change.Container switch{"Deck"=>added?"选入卡组":"移出卡组","Reserve"=>added?"获得卡牌":"移出备选",
                            "Relic"=>added?"获得遗物":"卸下遗物",_=>added?"放入背包":"移出背包"},
                        Summary=label+"　"+changeText+(card?" 张":" 件")});
                }
            }
            for(int i=0;i<Battles.Count;i++)
            {
                var b=Battles[i];
                var floor=facts!.LastOrDefault(f=>f.Kind==RecordEventKind.MapAdvanced&&
                    string.CompareOrdinal(f.RecordedUtc,b.StartedUtc)<=0)?.Detail;
                entries.Add(new Entry{Index=i,Kind=1,Name=Enemy(i),Time=b.StartedUtc,Stage=Floor(floor),Title=$"第 {i+1} 战",
                    Summary=BattleResultLabel(b.Result)+"　　"+b.Rounds+" 回合"});
            }
            entries=entries.OrderByDescending(e=>e.Time,StringComparer.Ordinal).ToList();
        }
        private void DrawHistory()
        {
            ReadHistory();
            var runs=ShownRuns();
            runPage=Math.Clamp(runPage,0,Math.Max(0,runs.Length-1)/4);
            ui.Text(Log+"Favorites/Label",favorites?"查看全部":"☆ 只看收藏");
            ui.Rect(Log+"Heading",width:152);
            ui.Rect(Log+"Heading/Label",width:140);ui.Visible(Log+"Heading/Rule",false);
            Extra(Log,"FilterRuns",155,4,105,HasFilters?"筛选中":"筛选",FilterRuns);
            Bind(Log+"Favorites","Favorites","收藏筛选",()=>{favorites=!favorites;Reselect();});
            for(int i=0;i<4;i++)
            {
                string path=Log+"Run"+i;int index=4*runPage+i;
                ui.Visible(path,index<runs.Length);if(index>=runs.Length)continue;
                var record=runs[index];var read=owner.RunSummary(record.Id);
                var data=read.IsSuccess?read.Value:null;
                var members=data?.Battles.SelectMany(b=>b.Members).GroupBy(m=>m.Player).Select(g=>g.First()).ToArray();
                string role=members?.FirstOrDefault(m=>m.Player==Self&&!string.IsNullOrEmpty(m.Career))?.Career??OwnCareer(record);
                int count=members?.Length??0;
                Selected(path,item==record,true);Avatar(path,role);
                var company=count>1?count+" 人同行":count==1?"单人":Mode(record);
                ui.Text(path+"/Role",RoleLabel(record)+"　"+company);
                var stage=Floor(data?.Stage);
                ui.Text(path+"/Start",Stamp(Started(record,data))+(stage==""?"":"　·　"+stage));
                ui.Text(path+"/Results",data==null?"记录暂不可用":(data.Battles.Count==0?"暂无战斗":data.Battles.Count+" 场战斗")+"　·　"+Duration(data));
                ui.Visible(path+"/Favorite",record.Favorite||record.HasFavorites);
                Bind(path,"Run"+i,RoleLabel(record),()=>Select(record));
            }
            if(runs.Length>4)
            {
                int pages=(runs.Length+3)/4;
                Extra(Log,"PreviousRun",0,654,105,"‹ 上一页",runPage>0?()=>runPage--:null);
                Extra(Log,"Pages",117,654,133,$"{runPage+1} / {pages}",null);
                Extra(Log,"NextRun",268,654,105,"下一页 ›",runPage+1<pages?()=>runPage++:null);
            }
            ui.Visible(Log+"NoFavorite",runs.Length==0);
            ui.Text(Log+"NoFavorite",HasFilters?"没有符合筛选条件的冒险":"还没有收藏的冒险");
            bool hasCurrent=runs.Length>0&&runs.Contains(item!);
            ui.Visible(Log+"Team",hasCurrent);
            if(!hasCurrent)
            {
                ui.Visible(Log+"Growth",false);ui.Visible(Log+"Events",false);ui.Visible(Log+"EventsTrack",false);
                ui.Visible(Log+"NoEntries",true);ui.Text(Log+"NoEntries","更改筛选条件后查看冒险历程");
                ui.Visible(Header+"Adventure",false);
                return;
            }
            const string team=Log+"Team/";
            ui.Visible(team+"Scenery",false);
            ui.Text(team+"Start",Stamp(Started(item!,summary))+(string.IsNullOrEmpty(summary?.StartedUtc)?" 更新":" 启程"));
            string floor=Floor(summary!.Stage);
            ui.Text(team+"Title",Mode(item!)+(floor==""?"":"  ·  "+floor));
            ui.Text(team+"Results",summary.Status+"　·　"+Duration(summary)+"　·　"+Battles.Count+" 场战斗");
            ui.Visible(team+"Stats",Battles.Count>0);Bind(team+"Stats","TeamStats","本局 DPT",()=>Navigate(Page.Scores,-1,true));
            var teamIds=people.Prepend(Self).Distinct().Take(4).ToArray();
            for(int i=0;i<4;i++)
            {
                string path=team+"Member"+i;ui.Visible(path,i<teamIds.Length);if(i>=teamIds.Length)continue;
                var player=teamIds[i];int step=teamIds.Length==1?468:660/teamIds.Length,w=(int)(step/.866);
                ui.Rect(path,1061-step*(teamIds.Length-i),0,w);
                ui.Image(path,"Slice",new[]{"554337","303454","48304B","28424D"}[i]);
                int height=teamIds.Length==1?360:310,width=height*16/9;
                ui.Rect(path+"/Portrait",(w-width)/2,-8,width,height);
                Art(path+"/Portrait",RoleId(player,-1),ResourceUse.CareerPortrait,width,height);
                ui.Image(path+"/Fade","Fade");ui.Rect(path+"/Fade",width:w);
                ui.Text(path+"/Name",Who(player));ui.Tag(path+"/Self",path+"/Name",5,(int)(w*.89)-10,SelfBadge(player),true);
            }
            for(int i=0;i<5;i++)
            {
                int choice=i;
                Selected(Log+"Filter"+i,filter==i);
                Bind(Log+"Filter"+i,"Filter"+i,new[]{"全部","战斗","选牌","遗物","成长"}[i],()=>{filter=choice;logPage=0;});
            }
            var rows=entries!.Where(e=>filter==0||filter==e.Kind).ToArray();
            if(filter!=4)logPage=Math.Min(logPage,Math.Max(0,rows.Length-1)/11);
            ui.Visible(Log+"Growth",filter==4);ui.Visible(Log+"Events",filter!=4&&rows.Length>0);
            ui.Visible(Log+"NoEntries",filter!=4&&rows.Length==0);
            ui.Text(Log+"NoEntries",incomplete?"历程未能完整读取":"本次冒险还没有这类记录");
            ui.Visible(Log+"EventsTrack",filter!=4&&rows.Length-logPage*11>4);
            if(incomplete&&rows.Length>0)ui.Text(Log+"Timeline/Label","部分历程");
            else ui.Text(Log+"Timeline/Label","冒险历程");
            if(filter==4){Growth();return;}
            const string scroll=Log+"Events/Viewport/Content";
            var visible=rows.Skip(logPage*11).Take(11).ToArray();
            ui.Rect(Log+"Timeline/Rule",width:391);
            if(rows.Length>11)HistoryPages((rows.Length+10)/11);
            ui.Rect(scroll,height:visible.Length*85);ui.Viewport(Log+"Events",id+"/"+filter+"/"+logPage);
            for(int i=0;i<11;i++)
            {
                string path=scroll+"/Entry"+i;ui.Visible(path,i<visible.Length);if(i>=visible.Length)continue;
                var entry=visible[i];bool combat=entry.Index>=0;int n=entry.Index;
                ui.Text(path+"/Time",Stamp(entry.Time,"HH:mm"));ui.Text(path+"/Floor",entry.Stage);
                ui.Text(path+"/Kind",entry.Title);ui.Text(path+"/Name",entry.Name);
                ui.Text(path+"/Summary",entry.Summary,combat&&Battles[n].Result=="Win"?"8BE4CA":Muted);
                ui.Visible(path+"/Row",combat);ui.Visible(path+"/Tile",true);
                ui.Visible(path+"/Icon/Combat",combat);ui.Visible(path+"/Icon/Departure",entry.Kind==0);
                ui.Visible(path+"/Icon/Card",entry.Kind==2);ui.Visible(path+"/Icon/Relic",entry.Kind==3);
                ui.Visible(path+"/Stats",combat);ui.Visible(path+"/Open",combat);
                if(combat)
                {
                    Art(path+"/Tile/Image",Battles[n].Enemy,ResourceUse.SpiritAvatar,55,55);
                    ui.Text(path+"/Open/Label",CanWatch(n)?"▶  回放":"仅有统计");
                    Bind(path+"/Stats","Stats"+i,"本战统计",()=>Navigate(Page.Scores,n,true));
                    Bind(path+"/Open","Watch"+i,"战斗回放",CanWatch(n)?()=>Start(n,null):null);
                }
                else if(entry.Kind==0)Art(path+"/Tile/Image",RoleId(Self,-1),ResourceUse.Avatar,55,55);
                else Icon(path+"/Tile/Image",entry.Asset);
            }
        }
        private void HistoryPages(int pages)
        {
            ui.Rect(Log+"Timeline/Rule",width:122);
            Extra(Log,"Earlier",692,250,78,"‹ 上页",logPage>0?()=>logPage--:null);
            Extra(Log,"Extent",777,250,90,$"{logPage+1} / {pages}",null);
            Extra(Log,"Later",871,250,78,"下页 ›",logPage+1<pages?()=>logPage++:null);
        }
        private void Growth()
        {
            var changes=entries!.Where(e=>e.Kind is 2 or 3).ToLookup(e=>e.Kind);
            int pages=(Math.Max(changes[2].Count(),changes[3].Count())+2)/3;
            logPage=Math.Min(logPage,Math.Max(0,pages-1));
            if(pages>1)HistoryPages(pages);
            for(int i=0;i<2;i++)
            {
                var group=Log+"Growth/Group"+i+"/";
                var all=changes[2+i].ToArray();
                ui.Text(group+"Heading/Label",i==0?"卡牌变化":"遗物变化");
                ui.Text(group+"Count",all.Length==0?"暂无记录":all.Length+" 次变化");
                for(int j=0;j<3;j++)
                {
                    int index=3*logPage+j;string path=group+"Pick"+j;
                    ui.Visible(path,index<all.Length);if(index>=all.Length)continue;
                    var row=all[index];Icon(path+"/Image",row.Asset);
                    ui.Text(path+"/Name",row.Name);ui.Text(path+"/Time",Stamp(row.Time,"HH:mm")+"　"+row.Title);
                }
            }
        }
    }
}
