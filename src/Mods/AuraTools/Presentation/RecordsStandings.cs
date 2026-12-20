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
        private void Locate(RecordFact hit)
        {
            int index=BattleOf(hit);
            if(CanWatch(index)){Start(index,hit.Sequence);return;}
            Choose(Position(hit),new (string,Action?)[]{
                (Who(Origin(hit).OwnerId??"")+" · "+SourceLabel(hit),null),
                ($"生命伤害 {Amount(hit.HealthLost)}　　破盾伤害 {Amount(hit.ShieldAbsorbed)}",null),
                ("本场没有完整回放　·　查看本战统计",index<0?null:()=>Navigate(Page.Scores,index,true))});
        }
        private void Inspect(string title,IEnumerable<RecordFact> hits)
        {
            var options=hits.OrderByDescending(Loss).Select(hit=>Option(Position(hit)+"　"+SourceLabel(hit)+"　"+Amount(Loss(hit)),
                (Action?)(()=>Locate(hit)))).ToArray();
            if(options.Length==0)Notice("这一回合没有已记录的伤害");
            else Choose(title,options);
        }
        private bool DrawScores()
        {
            LoadFacts();
            var score=ScoresAt(fight);
            if(score==null)return false;
            var hits=Hits(score);var order=Rank(score,hits);
            var peak=hits.OrderByDescending(Loss).FirstOrDefault();
            bool solo=people.Count<=1&&order.Length<=1&&Damage(score.Unattributed)==0;
            var team=score.Team;
            const string sum=Dpt+"Summary/",high=sum+"Peak/";
            ui.Text(sum+"Title0",solo?"平均 DPT":"队伍 DPT");ui.Text(sum+"Value0",Average(team.OutputDpt));
            ui.Text(sum+"Value1",Amount(Damage(team)));
            ui.Text(high+"Title",solo?"最强一击":"队伍最强一击");
            ui.Text(high+"Name",peak==null?"暂无已确认的命中":Who(Origin(peak).OwnerId??"")+"  ·  "+SourceLabel(peak));
            ui.Text(high+"Value",peak==null?"—":Amount(Loss(peak)));
            ui.Text(high+"Position",peak==null?"":Position(peak));
            ui.Text(high+"Jump",peak==null?"":CanWatch(BattleOf(peak))?"▶":"›");
            Icon(high+"Card",peak==null?null:Source(peak));
            Bind(sum+"Peak","Peak","最强一击",peak==null?null:()=>Locate(peak));
            ui.Visible(Dpt+"Standings",!solo);ui.Visible(Dpt+"Scope",!solo);ui.Visible(Dpt+"Solo",solo);
            DrawScope(solo);
            var selected=order.FirstOrDefault(r=>r.Player==subject&&r.Role==career)??
                order.FirstOrDefault(r=>r.Player==subject)??order.FirstOrDefault()??new Standing{Player=Self,Role=RoleId(Self,fight)};
            subject=selected.Player;career=selected.Role;
            if(!solo)DrawRanks(order,team,selected,Damage(score.Unattributed));
            DrawDetail(selected);
            return true;
        }
        private void DrawScope(bool solo)
        {
            var area=Dpt+(solo?"Solo/":"Scope/");
            int capacity=solo?2:4;
            int start=fight<0?0:fight/capacity*capacity;
            ui.Text(area+(solo?"Count":"All/Count"),solo?$"单人 · {Battles.Count} 场战斗":$"全部 {Battles.Count} 战");
            if(!solo)Selected(area+"All",fight<0,true);
            Bind(area+"All","All","本局累计",()=>Navigate(Page.Scores,-1,true));
            Bind(area+"Archive","Archive","查看场次信息",()=>Navigate(Page.History,link:true));
            if(!solo)ui.Rect(area+"Heading/Rule",width:678);
            if(Battles.Count>capacity)
            {
                Extra(area,"Fights",solo?310:570,solo?329:-2,196,"选择战斗  ﹀",()=>
                    Choose("战斗范围",Battles.Select((b,i)=>Option($"第 {i+1} 战　{Enemy(i)}　·　{b.Rounds} 回合",
                        (Action?)(()=>Navigate(Page.Scores,i,true))))));
                if(!solo)ui.Rect(area+"Heading/Rule",width:409);
            }
            for(int i=0;i<capacity;i++)
            {
                int index=start+i;string path=area+"Battle"+i;
                ui.Visible(path,index<Battles.Count);if(index>=Battles.Count)continue;
                var b=Battles[index];
                Selected(path,index==fight,true);
                Art(path+"/Crop/Enemy",b.Enemy,ResourceUse.SpiritAvatar,solo?100:62,solo?100:87);
                ui.Text(path+"/Name",Enemy(index));ui.Text(path+"/Info",$"第 {index+1} 战 · {b.Rounds} 回合");
                Bind(path,"Battle"+i,Enemy(index),()=>Navigate(Page.Scores,index,true));
                if(!solo)continue;
                var part=ScoresAt(index);
                var best=part==null?null:Hits(part).OrderByDescending(Loss).FirstOrDefault();
                ui.Text(path+"/Value0",part==null?"—":Amount(Damage(part.Team)));
                ui.Text(path+"/Value1",best==null?"—":Amount(Loss(best)));
                ui.Text(path+"/Value2",Average(part?.Team.OutputDpt));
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
            if(order.Length>4)Extra(list,"MoreRanks",275,0,120,$"{rankPage+1}/{(order.Length+3)/4}  ›",()=>rankPage=(rankPage+1)%((order.Length+3)/4));
            for(int i=0;i<4;i++)
            {
                int rank=4*rankPage+i;string row=list+"Row"+i;
                ui.Visible(row,rank<order.Length);if(rank>=order.Length)continue;
                var p=order[rank];Selected(row,p==selected,true);Avatar(row,p.Role);
                Bind(row,"Rank"+i,Who(p.Player),()=>{subject=p.Player;career=p.Role;sourcePage=chartPage=0;});
                string tone=rank switch{0=>Gold,1=>"C2DEFF",2=>"F1A67B",_=>"A19BBB"};
                bool showRank=ranked&&!p.Unknown;
                ui.Visible(row+"/Medal",showRank);
                ui.Tint(row+"/Medal",tone);ui.Text(row+"/Rank",showRank?(rank+1).ToString():"—",showRank?tone:Muted);
                string first=row+(byRole?"/Role":"/Name"),second=row+(byRole?"/Name":"/Role");
                ui.Text(second,StandingRole(p));ui.Rect(second,168,width:138);
                ui.Text(first,Who(p.Player));ui.Tag(row+"/Self",first,168,138,SelfBadge(p.Player));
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
            ui.Text(hero+"Name",Who(person.Player));ui.Tag(hero+"Self",hero+"Name",32,234,SelfBadge(person.Player));
            ui.Text(hero+"Class",person.Player==Self?"本人战绩":"个人战绩");
            ui.Text(hero+"Role",StandingRole(person));
            ui.Text(detail+"Metric0/Value",person.Unknown?"—":Amount(person.Life));
            ui.Text(detail+"Metric1/Value",person.Unknown?"—":Amount(person.Shield));
            ui.Text(detail+"Metric2/Value",person.Peak==null?"—":Amount(Loss(person.Peak))+"  ›");
            Bind(detail+"Metric2","PersonalPeak","个人最强一击",person.Peak==null?null:()=>Locate(person.Peak));
            var groups=person.Hits.GroupBy(h=>Origin(h).Source).OrderByDescending(g=>g.Sum(Loss)).ToArray();
            ui.Text(detail+"Count",person.Unknown?"未归属":$"共 {groups.Length} 种");
            ui.Rect(detail+"Sources/Rule",width:293);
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
                ui.Text(card+"/Amount",Amount(damage)+"  ›");Icon(card+"/Icon",Source(first));
                ui.Image(card+"/Fill","Bar");ui.Rect(card+"/Fill",width:(int)Math.Round(141*share));
                Bind(card,"Source"+i,SourceLabel(first),()=>Inspect(SourceLabel(first),group));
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
                Bind(bar,"Turn"+i,Position(turn),()=>Inspect(Position(turn),set));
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
