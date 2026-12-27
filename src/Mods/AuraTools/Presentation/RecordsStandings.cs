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
        private bool CanWatch(int index)=>index>=0&&index<Battles.Count&&Battles[index].ReplayRetained&&item?.Perspective==Self;
        private bool DrawScores()
        {
            LoadFacts();
            var slice=ScoresAt(fight);
            if(slice==null)return false;
            var score=slice.Summary;var order=Rank(score,slice.Hits);
            var peak=slice.Peak;
            bool solo=people.Count<=1&&order.Length<=1&&Damage(score.Unattributed)==0;
            var team=score.Team;
            const string sum=Dpt+"Summary/",high=sum+"Peak/";
            ui.Text(sum+"Title0",solo?"平均 DPT":"队伍 DPT");ui.Text(sum+"Value0",Average(team.OutputDpt));
            ui.Text(sum+"Value1",Amount(Damage(team)));
            ui.Text(high+"Title",solo?"最强一击":"队伍最强一击");
            ui.Text(high+"Name",peak==null?"暂无已确认的命中":Who(Origin(peak).OwnerId??"",BattleOf(peak))+"  ·  "+SourceLabel(peak));
            ui.Text(high+"Value",peak==null?"—":Amount(Loss(peak)));
            ui.Text(high+"Position",peak==null?"":Position(peak));
            Icon(high+"Card",peak==null?null:Source(peak));
            ui.Visible(Dpt+"Standings",!solo);ui.Visible(Dpt+"Scope",!solo);ui.Visible(Dpt+"Solo",solo);
            DrawScope(solo);
            var selected=order.FirstOrDefault(r=>r.Player==subject&&r.Role==career)??
                order.FirstOrDefault(r=>r.Player==subject)??order.FirstOrDefault()??new Standing{Player=Self,Role=RoleId(Self,fight)};
            subject=selected.Player;career=selected.Role;
            if(!solo)DrawRanks(order,team,selected,Damage(score.Unattributed));
            DrawDetail(selected);
            return true;
        }
        // Bound the rows and portraits in one sheet. Long adventures keep direct page controls.
        private const int SoloBatch=24,SoloRows=3,SoloStride=154;
        private int scopeAnchor,scopeRevision,nextScopeRevision;
        private void DrawScope(bool solo)
        {
            string area=Dpt+(solo?"Solo/":"Scope/");
            int capacity=solo?SoloBatch:4;
            int current=Math.Min(scopeAnchor,Battles.Count-1)/capacity;
            int start=current*capacity,count=Math.Min(capacity,Battles.Count-start);
            int pages=(Battles.Count+capacity-1)/capacity;
            bool pick=Battles.Count>(solo?SoloRows:4);
            string range=fight<0?$"单人 · {Battles.Count} 场战斗":$"第 {fight+1} 战 · 共 {Battles.Count} 战";
            ui.Text(area+(solo?"Count":"All/Count"),solo?range:$"全部 {Battles.Count} 战");
            Selected(area+"All",fight<0,!solo);
            Bind(area+"All","All","本局累计",()=>Navigate(Page.Scores,-1,true));
            Bind(area+"Archive","Archive","查看场次信息",()=>Navigate(Page.History,link:true));
            void ChooseBattle()=>Choose("战斗范围",Battles.Select((b,i)=>Option($"第 {i+1} 战　{Enemy(i)}　·　{b.Rounds} 回合",
                ()=>Navigate(Page.Scores,i,true))));
            if(solo)
            {
                ui.Visible(area+"Fights",pick);
                if(pick)Bind(area+"Fights","Fights","选择战斗",ChooseBattle);
                ui.Rect(area+"Battles/Viewport/Content",height:count*SoloStride-16);
                ui.Viewport(area+"Battles",id+"/"+start+"/"+scopeRevision,Math.Max(0,fight-start)*SoloStride);
            }
            else if(pick)Extra(area,"Fights",593,-2,178,"选择战斗  ﹀",ChooseBattle);
            ui.Rect(area+"Heading/Rule",width:pages>1?(solo?330:182):(solo?628:678));
            if(pages>1)
            {
                int x=solo?463:314;
                Extra(area,"PrevFights",x,-2,90,"‹ 上页",current==0?null:()=>scopeAnchor=start-capacity);
                Extra(area,"FightPage",x+90,-2,87,$"{current+1} / {pages}",null);
                Extra(area,"NextFights",x+177,-2,90,"下页 ›",current+1==pages?null:()=>scopeAnchor=start+capacity);
            }
            string list=solo?area+"Battles/Viewport/Content/":area;
            for(int i=0;i<Math.Max(count,solo?2:4);i++)
            {
                int index=start+i;string path=list+"Battle"+i;
                if(solo&&i>=2)ui.Repeat(path,list+"Template",0,SoloStride*i);
                else ui.Visible(path,i<count);
                if(i>=count)continue;
                var b=Battles[index];string enemy=Enemy(index);
                Selected(path,index==fight,true);
                Art(path+"/Crop/Enemy",b.Enemy,ResourceUse.SpiritAvatar,solo?100:62,solo?100:87);
                ui.Text(path+"/Name",enemy);ui.Text(path+"/Info",$"第 {index+1} 战 · {b.Rounds} 回合");
                Bind(path,"Battle"+index,enemy,()=>Navigate(Page.Scores,index,true,fromRow:true));
                if(!solo)continue;
                var part=ScoresAt(index);
                var best=part?.Peak;
                ui.Text(path+"/Value0",part==null?"—":Amount(Damage(part.Summary.Team)));
                ui.Text(path+"/Value1",best==null?"—":Amount(Loss(best)));
                ui.Text(path+"/Value2",Average(part?.Summary.Team.OutputDpt));
            }
        }
        private void DrawRanks(Standing[] order,ContributionRow team,Standing selected,long unknown)
        {
            const string list=Dpt+"Standings/";
            void Group(bool role){byRole=role;rankPage=sourcePage=chartPage=0;}
            Selected(list+"Players",!byRole);Selected(list+"Roles",byRole);
            Bind(list+"Players","Players","玩家排名",()=>Group(false));Bind(list+"Roles","Roles","角色排名",()=>Group(true));
            ui.Text(list+"Identity",byRole?"角色 / 玩家":"玩家 / 角色");
            ui.Text(list+"Amount",metric==1?"平均 DPT":"总伤害");
            string cap=fight<0?$"本局累计　{Battles.Count} 场战斗":$"第 {fight+1} 战　{Enemy(fight)}";
            bool ranked=metric!=0||team.OutputDpt.HasValue;
            ui.Text(list+"Scope",cap+"　·　"+(team.OutputDpt.HasValue?team.StartedRounds+" 回合":
                team.StartedRounds==0?"尚无回合":"回合记录不全")+(unknown>0?"　·　未归属 "+Amount(unknown):""));
            ui.Text(list+"Sort/Label",Metrics[metric]+" ﹀");
            Bind(list+"Sort","Sort","排名依据",()=>Choose("排名依据",
                Metrics.Select((name,i)=>Option(name,(Action?)(()=>{metric=i;rankPage=0;})))));
            rankPage=Math.Min(rankPage,Math.Max(0,order.Length-1)/4);
            if(order.Length>4)Extra(list,"MoreRanks",275,0,120,$"{rankPage+1}/{(order.Length+3)/4}  ›",()=>rankPage=(rankPage+1)%((order.Length+3)/4));
            for(int i=0;i<4;i++)
            {
                int rank=4*rankPage+i;string row=list+"Row"+i;
                ui.Visible(row,rank<order.Length);if(rank>=order.Length)continue;
                var p=order[rank];Selected(row,p==selected,true);Avatar(row,p.Role);
                Bind(row,"Rank"+i,Who(p.Player,fight),()=>{subject=p.Player;career=p.Role;sourcePage=chartPage=0;});
                string tone=rank switch{0=>Gold,1=>"C2DEFF",2=>"F1A67B",_=>"A19BBB"};
                bool showRank=ranked&&!p.Unknown;
                ui.Visible(row+"/Medal",showRank);
                ui.Tint(row+"/Medal",tone);ui.Text(row+"/Rank",showRank?(rank+1).ToString():"—",showRank?tone:Muted);
                string first=row+(byRole?"/Role":"/Name"),second=row+(byRole?"/Name":"/Role");
                ui.Text(second,StandingRole(p));ui.Rect(second,168,width:138);
                ui.Text(first,Who(p.Player,fight));ui.Tag(row+"/Self",first,168,138,SelfBadge(p.Player,fight));
                string hue=Colors[Math.Max(0,people.IndexOf(p.Player))%4];
                double ratio=p.Total/(double)Math.Max(1,Damage(team));
                ui.Image(row+"/Fill","Bar",hue);ui.Rect(row+"/Fill",width:(int)Math.Round(265*ratio));
                ui.Text(row+"/Share",p.Unknown||Damage(team)==0?"—":ratio.ToString("P1"),hue);
                string avg=Average(team.OutputDpt.HasValue?(double)p.Total/team.StartedRounds:null);
                ui.Text(row+"/Total",p.Unknown?"—":metric==1?avg:Amount(p.Total));
                ui.Text(row+"/Metric",p.Unknown?"—":metric==0?avg:Amount(p.Value(metric)));
            }
        }
        private string StandingRole(Standing person)
        {
            if(!byRole&&fight<0)
            {
                int count=Battles.SelectMany(b=>b.Members).Where(m=>m.Player==person.Player&&m.Career!="")
                    .Select(m=>m.Career).Distinct().Count();
                if(count>1)return $"使用 {count} 个角色";
            }
            return CareerName(person.Player,person.Role);
        }
        private void DrawDetail(Standing person)
        {
            const string detail=Dpt+"Detail/",hero=detail+"Hero/";
            ui.Rect(hero+"Portrait",12,-5,670,377);
            Art(hero+"Portrait",person.Role,ResourceUse.CareerPortrait,670,377);ui.Image(hero+"Fade","Fade");
            ui.Text(hero+"Name",Who(person.Player,fight));ui.Tag(hero+"Self",hero+"Name",32,234,SelfBadge(person.Player,fight));
            ui.Text(hero+"Class",person.Player==Self?"本人战绩":"个人战绩");
            ui.Text(hero+"Role",StandingRole(person));
            ui.Text(detail+"Metric0/Value",person.Unknown?"—":Amount(person.Life));
            ui.Text(detail+"Metric1/Value",person.Unknown?"—":Amount(person.Shield));
            ui.Text(detail+"Metric2/Value",person.Peak==null?"—":Amount(Loss(person.Peak)));
            var groups=person.Hits.GroupBy(h=>Origin(h).Source).OrderByDescending(g=>g.Sum(Loss)).ToArray();
            ui.Text(detail+"Count",person.Unknown?"未归属":$"共 {groups.Length} 种");
            ui.Rect(detail+"Sources/Rule",width:293);
            sourcePage=Math.Min(sourcePage,Math.Max(0,groups.Length-1)/4);
            if(groups.Length>4)
            {
                ui.Rect(detail+"Sources/Rule",width:135);
                Extra(detail,"MoreSources",308,343,118,$"{sourcePage+1}/{(groups.Length+3)/4}  ›",()=>sourcePage=(sourcePage+1)%((groups.Length+3)/4));
            }
            for(int i=0;i<4;i++)
            {
                int index=i+4*sourcePage;string card=detail+"Card"+i;
                ui.Visible(card,index<groups.Length);if(index>=groups.Length)continue;
                var group=groups[index];var first=group.First();
                long damage=group.Sum(Loss);double share=damage/(double)Math.Max(1,person.Total);
                ui.Text(card+"/Name",SourceLabel(first));ui.Text(card+"/Share",share.ToString("P1"));
                ui.Text(card+"/Amount",Amount(damage));Icon(card+"/Icon",Source(first));
                ui.Image(card+"/Fill","Bar");ui.Rect(card+"/Fill",width:(int)Math.Round(141*share));
            }
            DrawTurns(person);
        }
        private void DrawTurns(Standing person)
        {
            const string detail=Dpt+"Detail/",chart=detail+"Chart/";
            ui.Visible(detail+"Chart",!person.Unknown);
            if(person.Unknown){ui.Text(detail+"Maximum","单回合最高 —");return;}
            var rounds=facts!.Where(f=>f.Kind==RecordEventKind.RoundOpened&&f.RoundId!=null&&(fight<0||f.BattleId==Battles[fight].Id))
                .GroupBy(f=>(f.BattleId,f.RoundId)).Select(g=>g.First()).ToArray();
            var hits=person.Hits.ToLookup(h=>(h.BattleId,Origin(h).RoundId));
            ui.Rect(detail+"ByTurn/Rule",width:227);
            chartPage=Math.Min(chartPage,Math.Max(0,rounds.Length-1)/14);
            if(rounds.Length>14)
            {
                ui.Rect(detail+"ByTurn/Rule",width:93);
                Extra(detail,"MoreTurns",246,568,115,$"{chartPage+1}/{(rounds.Length+13)/14}  ›",()=>chartPage=(chartPage+1)%((rounds.Length+13)/14));
            }
            ui.Text(detail+"Maximum","单回合最高 "+Amount(person.BestRound));
            var part=rounds.Skip(chartPage*14).Take(14).ToArray();
            double step=482d/Math.Max(1,part.Length);
            int captions=0;
            for(int i=0;i<14;i++)
            {
                string bar=chart+"Turn"+i;
                ui.Visible(bar,i<part.Length);if(i>=part.Length)continue;
                var turn=part[i];var set=hits[(turn.BattleId,turn.RoundId)];
                long amount=set.Sum(Loss);bool peak=amount>0&&amount==person.BestRound;
                int x=(int)Math.Round(i*step),width=Math.Min(32,(int)(step*.57)),h=Math.Max(2,(int)(71d*amount/Math.Max(1,person.BestRound)));
                ui.Rect(bar,x,0,(int)step);ui.Rect(bar+"/Value",((int)step-width)/2,76-h,width,h);
                ui.Tint(bar+"/Value",peak?Gold:"A796D0");ui.Visible(bar+"/Mark",peak);ui.Rect(bar+"/Mark",(int)step/2-6,68-h);
                if(captions==5||fight<0&&i>0&&part[i-1].BattleId==turn.BattleId||fight>=0&&i%((part.Length+4)/5)!=0)continue;
                int span=fight<0?part.Skip(i).TakeWhile(r=>r.BattleId==turn.BattleId).Count():Math.Min((part.Length+4)/5,part.Length-i);
                string caption=chart+"Caption"+captions++;
                ui.Visible(caption,true);ui.Rect(caption,x,78,(int)(step*span));
                ui.Text(caption,fight<0?$"第 {BattleOf(turn)+1} 战":$"第 {Turn(turn)} 回合");
            }
            for(int i=captions;i<5;i++)ui.Visible(chart+"Caption"+i,false);
        }
    }
}
