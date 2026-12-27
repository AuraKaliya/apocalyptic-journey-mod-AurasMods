using System;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;

namespace Terrias.Adventure;

internal sealed partial class SolarPanel
{
    private static readonly string[] Colors={"FF967D","FFD070","89DDCF","BCABFA"};
    private static string OriginName(string name)=>name switch{
        "Strength"=>"魔力","Lucky"=>"幸运","Perceive"=>"感知","Wisdom"=>"精神",_=>"—"};
    private void Portrait(string path,int width,int height,bool closeUp=false)
    {
        if(string.IsNullOrEmpty(form.Career))return;
        string key=closeUp?"Dialogue":"Career";
        portraits[key]=new CharacterAppearance(form.Career,closeUp?ResourceUse.DialoguePortrait:ResourceUse.CareerPortrait);
        sheet.Portrait(path,key,width,height);
    }
    private void Origins()
    {
        const string block="Origins/Distribution/";
        Portrait("Origins/Figure/Visual/Portrait",802,724);
        sheet.Text("Origins/Figure/Name",form.CareerName);
        var titles=form.ChosenOrigins.Take(2).Select((n,i)=>(i==0?"主本源  ":"副本源  ")+OriginName(n));
        sheet.Text("Origins/Figure/Caption",string.Join("　　",titles));
        sheet.Text(block+"Heading/Count",$"剩余 {Remaining} / {form.AvailablePoints} 点",Remaining==0?Green:Gold);
        Button(block+"Reset","重置分配",()=>{
            foreach(var o in form.Origins)points[o.Name]=0;
            SaveStep(1);
        },Remaining<form.AvailablePoints);
        for(int i=0;i<4;i++)
        {
            int index=i;
            var stat=form.Origins[i];
            int max=Math.Max(1,stat.Maximum),added=points[stat.Name],total=stat.Current+added;
            string row=block+"Row"+i+"/",info=row+"Details/",track=info+"Track/";
            Art(info+"Icon",ContentKind.Blessing,form.Milestones[stat.Name][0].Id);
            sheet.Text(info+"Title",OriginName(stat.Name),origin==i?Gold:Ivory);
            sheet.Text(info+"Base","初始 "+stat.Current);
            sheet.Text(info+"Bonus","＋"+added);sheet.Text(info+"Value",$"{total} / {stat.Maximum}");
            sheet.Tint(track+"Added",Colors[i]);
            sheet.Rect(track+"Added",width:Math.Clamp(660*total/max,0,660));
            sheet.Rect(track+"Current",width:Math.Clamp(660*stat.Current/max,0,660));
            for(int j=0;j<4;j++)
            {
                int value=(j+1)*10;string mark=track+"Threshold"+j;
                sheet.Visible(mark,value<=max);
                if(value>max)continue;
                sheet.Rect(mark,x:660*value/max-9);
                string color=value<=total?Gold:"8F89AD";
                sheet.Text(mark+"/Point",value.ToString(),color);sheet.Tint(mark+"/Gem",color);
            }
            Button(row+"Details",OriginName(stat.Name),()=>origin=index);
            void Adjust(int delta)
            {
                origin=index;
                points[stat.Name]+=Math.Clamp(delta,-added,Math.Min(Remaining,stat.Room-added));
                SaveStep(1);
            }
            bool more=total<max&&Remaining>0;
            Button(row+"Minus","减一点",()=>Adjust(-1),added>0);
            Button(row+"Plus","加一点",()=>Adjust(1),more);
            Button(row+"More","加五点",()=>Adjust(5),more);
            sheet.Text(row+"Minus/Label","－1",added>0?Gold:Disabled);
            sheet.Text(row+"Plus/Label","＋1",more?Gold:Disabled);
            sheet.Text(row+"More/Label","＋5",more?Gold:Disabled);
        }
        var selected=form.Origins[origin];
        sheet.Text(block+"Rewards/Note",OriginName(selected.Name)+"达到对应数值时获得，不占开局祝福名额。");
        for(int i=0;i<4;i++)
        {
            int need=(i+1)*10;
            string bonus=block+"Rewards/Bonus"+i+"/";
            sheet.Visible(block+"Rewards/Bonus"+i,need<=selected.Maximum);
            if(need>selected.Maximum)continue;
            bool earned=selected.Current+points[selected.Name]>=need;
            var value=form.Milestones[selected.Name][i];
            Art(bonus+"Icon",ContentKind.Blessing,value.Id);
            sheet.Tint(bonus+"Icon",earned?"FFFFFF":"8E82A8AC");
            sheet.Text(bonus+"Name",value.Name,earned?Ivory:Muted);
            sheet.Text(bonus+"Condition",need+" 点"+(earned?" · 已达到":" · 未达到"),earned?Green:Muted);
        }
    }
    private void Blessings()
    {
        const string side="Blessings/Selection/";
        sheet.Text(side+"Heading/Count",$"{gifts.Count} / {GiftLimit} 份",Complete(2)?Green:Gold);
        for(int i=0;i<4;i++)
        {
            int index=i;
            string tab="Blessings/Tiers/Item"+i;
            string title=Tiers[i]+"　"+Chosen(i)+" / "+Limit(i);
            Segment(tab,tier==i);
            sheet.Text(tab+"/Label",title,tier==i?Gold:Ivory);
            Button(tab,title,()=>{tier=index;giftPage=0;});
            string section=side+"Tier"+i+"/";
            sheet.Text(section+"Count",Chosen(i)+" / "+Limit(i),Chosen(i)==Limit(i)?Green:Muted);
            var chosen=gifts.Select(id=>giftIndex[id]).Where(g=>g.Tier==4-i).ToArray();
            for(int j=0;j<Limit(i);j++)
            {
                string slot=section+"Slot"+j;
                var item=chosen.ElementAtOrDefault(j);
                if(item==null)sheet.Visible(slot+"/Art",false);else Art(slot+"/Art",ContentKind.Blessing,item.Id);
                sheet.Text(slot+"/Name",item?.Name??"待选",item==null?Muted:Ivory);
                Button(slot,item?.Name??"待选",()=>{
                    tier=index;giftPage=0;
                    if(item!=null){gifts.Remove(item.Id);SaveStep(2);}
                });
            }
        }
        var list=form.Blessings.Where(g=>g.Tier==4-tier).ToArray();
        Pager("Blessings",list.Length,8,ref giftPage,d=>giftPage+=d,$"共 {list.Length} 种{Tiers[tier]}祝福","右键查看详情");
        for(int i=0;i<8;i++)
        {
            var gift=list.ElementAtOrDefault(8*giftPage+i);
            string tile="Blessings/Gift"+i;
            sheet.Visible(tile,gift!=null);
            if(gift==null)continue;
            int count=gifts.Count(id=>id==gift.Id);
            sheet.Image(tile,count>0?"CandidateSelected":"Candidate");
            Art(tile+"/Art",ContentKind.Blessing,gift.Id);
            sheet.Text(tile+"/Name",gift.Name);sheet.Text(tile+"/Count",count>0?"已选 ×"+count:"");
            sheet.Text(tile+"/Description",Brief(gift,47));
            Button(tile,gift.Name,()=>{
                if(Chosen(tier)==Limit(tier))Inspect(gift,tile);
                else{gifts.Add(gift.Id);SaveStep(2);}
            });
            Secondary(tile,gift);
        }
    }
    private void Review()
    {
        const string root="Review/";
        Portrait(root+"Origins/Visual/Portrait",492,346,true);
        for(int i=0;i<3;i++)
        {
            int index=i;
            string path=root+Pages[i]+"/Edit";
            sheet.Visible(path,!waiting);
            if(!waiting)Button(path,Labels[i],()=>SaveStep(index));
        }
        sheet.Text(root+"Origins/Heading/Count",points.Values.Sum()+" 点",Green);
        sheet.Text(root+"Deck/Heading/Count",cards.Count+" 张",Green);
        sheet.Text(root+"Blessings/Heading/Count",gifts.Count+" 份",Green);
        for(int i=0;i<4;i++)
        {
            var stat=form.Origins[i];string row=root+"Origins/Row"+i+"/";
            Art(row+"Icon",ContentKind.Blessing,form.Milestones[stat.Name][0].Id);
            sheet.Text(row+"Name",OriginName(stat.Name));sheet.Text(row+"Delta","＋"+points[stat.Name]);
            sheet.Text(row+"Value",$"{stat.Current+points[stat.Name]} / {stat.Maximum}");
            var chosen=gifts.Select(id=>giftIndex[id]).Where(g=>g.Tier==4-i).ToArray();
            for(int j=0;j<Limit(i);j++)
            {
                string slot=root+"Blessings/Tier"+i+"/Slot"+j;
                sheet.Visible(slot,j<chosen.Length);
                if(j>=chosen.Length)continue;
                Art(slot+"/Icon",ContentKind.Blessing,chosen[j].Id);sheet.Text(slot+"/Name",chosen[j].Name);
            }
        }
        var list=cards.GroupBy(id=>id).ToArray();
        for(int i=0;i<11;i++)
        {
            string row=root+"Deck/Row"+i;
            sheet.Visible(row,i<list.Length);
            if(i>=list.Length)continue;
            var card=cardIndex[list[i].Key];
            Art(row+"/Icon",ContentKind.Card,card.Id);
            sheet.Text(row+"/Cost",Cost(card)+" 费");
            sheet.Text(row+"/Name",card.Name);sheet.Text(row+"/Copies","× "+list[i].Count());
        }
    }
}
