using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Companions;

internal static partial class SpiritProgression
{
    private sealed partial class SpiritSchool
    {
        private const string Content="Scroll/Viewport/Content/";
        private static string Diff(int before,int after)=>before==after?before.ToString():before+" → "+after;
        private static string DeltaColor(int a,int b)=>a==b?Ivory:a<b?Green:Red;
        private void FitList(string root,int height,int visibleHeight,string key)
        {
            panel.Rect((root+Content).TrimEnd('/'),height:height);
            panel.Visible(root+"ScrollBar",height>visibleHeight);panel.Viewport(root+"Scroll",key);
        }
        private void Training(CompanionLoadout current)
        {
            var state=Read(ranks.GetAscension(Collection,Deployment,current.Individual));
            string[] pages={"Growth","Allocation","Ascension"};
            for(int i=0;i<pages.Length;i++)
            {
                int index=i;string path="Training/Tab"+i;
                Command(path,i==lesson);panel.Image(path+"/Icon",i==1?"Glyph5":"Mark1");
                Button(path,"Lesson"+i,new[]{"成长","本源分配","同种归元"}[i],()=>Navigate(1,index));
                panel.Visible("Training/"+pages[i],lesson==i);
            }
            string root="Training/"+pages[lesson]+"/";
            if(lesson==0)Growth(root,current.Abilities!,state);
            else if(lesson==1)Allocation(root,current,state);
            else Ascension(root,current,state);
        }
        private void Growth(string root,CompanionTrainingView model,CompanionAscensionState state)
        {
            string head=root+"Progress/",b=root+Content;
            var thresholds=rules![Deployment].Growth!.Ascension!.Thresholds;
            int rank=state.Rank;var a=state.Allocation;
            panel.Text(head+"Next",rank>=thresholds.Count?"已达最高星级":"距 "+(rank+1)+" 星还需 "+(thresholds[rank]-state.Value)+" 点");
            panel.Text(head+"Value","归元值　"+state.Value+" / "+thresholds.Last());
            ActionButton(head+"More","Allocate","可分配本源  "+(state.PointBudget-a.Magic-a.Spirit-a.Luck-a.Perception)+"  ›",()=>Navigate(1,1));
            var lessons=model.UnlockPlan.OrderBy(x=>x.Stage).ToArray();
            panel.Text(b+"Lessons/Note",lessons.Count(x=>x.Unlocked)+" / "+lessons.Length);
            for(int i=0;i<5;i++)
            {
                string step=head+"Rank"+i+"/",row=b+"Lesson"+i;
                panel.Image(step+"Seal","Medallion");panel.Text(step+"Star","★",i<rank?"FFD77C":"776B8A");
                panel.Text(step+"Threshold",thresholds[i].ToString());
                panel.Visible(row,i<lessons.Length);if(i>=lessons.Length)continue;
                var node=lessons[i];var skill=model.Abilities.FirstOrDefault(v=>v.Id==node.Ability);
                panel.Image(row+"/Seal","Medallion");
                string icon=TypeOf(skill).Icon;
                if(icon.Length>0)panel.Resource(row+"/Icon","Icon/ActionIcon/"+icon);else panel.Image(row+"/Icon","Glyph8");
                panel.Text(row+"/Level","Lv. "+node.RequiredLevel,node.Unlocked?Gold:Muted);
                panel.Text(row+"/Name",skill?.Name??"能力资料暂缺",node.Unlocked?Ivory:Muted);
                panel.Text(row+"/State",node.Unlocked?"已解锁":"待解锁",node.Unlocked?Green:Muted);
            }
            FitList(root,385,385,state.Individual);
            Button(root+"Actions/Right","Merge","同种归元",()=>Navigate(1,2));
        }
        private CompanionLoadout Project(CompanionAscensionState state,CompanionOrigins points,params string[] ids)
        {
            if(ranks is not ICompanionGrowthPreviewApi calculation)throw new InvalidOperationException("当前版本无法预览成长。");
            return Read(calculation.PreviewGrowth(Collection,Deployment,state.Individual,state.IndividualRevision,points,ids));
        }
        private int Differences(string body,CompanionLoadout before,CompanionLoadout after,int top,string same="出战属性保持不变")
        {
            string path=body+"Changes";panel.Rect(path,y:top);
            int n=0;
            foreach(var (label,a,b) in EquipmentBook.Compare(before,after).Take(5).Where(x=>x.Before!=x.After))
            {
                string cell=path+"/Stat"+n++;
                panel.Text(cell+"/Name",label);panel.Text(cell+"/Values",Diff(a,b),DeltaColor(a,b));
            }
            for(int i=0;i<10;i++)panel.Visible(path+"/Stat"+i,i<n);
            panel.Visible(path+"/None",n==0);panel.Text(path+"/None",same);
            return top+54+Math.Max(1,(n+1)/2)*53;
        }
        private void Allocation(string root,CompanionLoadout current,CompanionAscensionState state)
        {
            var a=state.Allocation;int[] baseline={a.Magic,a.Spirit,a.Luck,a.Perception};
            var points=allocation??=baseline.ToArray();
            int free=state.PointBudget-points.Sum(),max=state.MaximumPerOrigin;
            var proposed=new CompanionOrigins(points[0],points[1],points[2],points[3]);
            bool changed=!points.SequenceEqual(baseline);
            var preview=changed?Project(state,proposed):current;
            var before=Origins(current);var after=Origins(preview);
            string b=root+Content;
            panel.Text(root+"Budget/Balance",free+" / "+state.PointBudget);panel.Image(root+"Budget/Gem","Mark10");
            panel.Rect(root+"Budget/Progress",width:564*free/Math.Max(1,state.PointBudget));
            for(int i=0;i<4;i++)
            {
                int k=i;string row=b+"Origin"+i+"/";
                panel.Text(row+"Amount",points[i]+" / "+max);
                panel.Text(row+"Change",Diff(before[i],after[i]),DeltaColor(before[i],after[i]));
                Button(row+"Minus","Reduce"+i,"减少"+OriginNames[i],()=>points[k]--,points[i]>0);
                Button(row+"Plus","Increase"+i,"增加"+OriginNames[i],()=>points[k]++,free>0&&points[i]<max);
            }
            int height=Differences(b,current,preview,350,state.PointBudget==0?"同种归元升星后，可获得本源点。":"出战属性保持不变");
            FitList(root,height,472,state.Individual);
            Button(root+"Actions/Left","ResetPoints","重置",()=>allocation=null,changed);
            string op=Intent();
            ActionButton(root+"Actions/Right","ApplyPoints",state.PointBudget==0?"前往归元":"保存分配",()=>{
                if(state.PointBudget==0){Navigate(1,2);return;}
                Save(()=>ranks.AllocateRankOrigins(Collection,Deployment,state.Individual,state.IndividualRevision,proposed,op),"本源分配已保存。");
            },changed||state.PointBudget==0);
        }
        private string MemberLine(string id)=>NameOf(id)+"　Lv. "+records[id].Level+"　"+records[id].Rank+" 星";
        private string Returns(string id)
        {
            string items=string.Join("、",inventory!.Items.Select(v=>v.Equipment).Where(e=>e.EquippedBy==id).Select(e=>ItemName(e)+" +"+e.Level));
            return items.Length==0?"无穿戴装备":"返还 "+items;
        }
        private void Ascension(string root,CompanionLoadout current,CompanionAscensionState state)
        {
            string id=state.Individual;
            var all=Read(ranks.ListAscensionMaterials(Collection,Deployment,id));
            var ids=donors.OrderBy(d=>d,StringComparer.Ordinal).ToArray();
            var q=ids.Length==0?null:Read(ranks.PreviewAscension(Collection,Deployment,id,ids));
            int cap=rules![Deployment].Growth!.Ascension!.Thresholds.Last(),after=q?.After??state.Value;
            string rank="星级　"+Diff(state.Rank,q?.NewRank??state.Rank)+" 星",value="归元值　"+Diff(state.Value,after),
                budget="本源总点数　"+Diff(state.PointBudget,q?.NewPointBudget??state.PointBudget);
            string head=root+"Outcome/",b=root+Content;
            panel.Text(head+"Rank",rank);panel.Text(head+"Budget",budget);panel.Text(head+"Total",value);
            panel.Text(head+"Max","上限 "+cap);panel.Rect(head+"Progress",width:233*after/cap);
            panel.Text(head+"Gain0","贡献　"+(q?.Offered??0));panel.Text(head+"Gain1","实收　"+(q?.Applied??0),Green);
            panel.Text(head+"Gain2","溢出　"+(q?.Overflow??0),q?.Overflow>0?Red:Muted);
            const int limit=12;
            var options=all.Skip(donorPage*limit).Take(limit).ToArray();
            panel.Text(b+"Heading/Note","已选 "+donors.Count+" / "+all.Count+" 只");
            for(int i=0;i<Math.Max(4,options.Length);i++)
            {
                string path=b+"Item"+i;
                if(i>=4)panel.Repeat(path,b+"Item0",i%2*301,53+i/2*155);
                panel.Visible(path,i<options.Length);if(i>=options.Length)continue;
                var item=options[i];string who=item.Individual;
                bool chosen=donors.Contains(who),can=!item.Locked&&!item.InParty&&state.Value<cap&&records.ContainsKey(who);
                string reason=state.Value>=cap?"目标已满星":item.Locked?"已锁定":TeamIndex(who)>=0?"编队保护":item.InParty?"冒险保护":"资料暂缺";
                Choose(path,chosen);Portrait(path+"/Portrait",who,66,80);
                panel.Text(path+"/Name",NameOf(who),can?Ivory:Muted);panel.Text(path+"/Level","Lv. "+records.GetValueOrDefault(who)?.Level+"　"+item.Rank+" 星");
                panel.Text(path+"/State",can?"贡献 +"+(item.Value+1):reason,can?Gold:Muted);
                panel.Image(path+"/Icon","Mark"+(!can?4:chosen?8:9));
                Button(path,"Donor"+i,NameOf(who),()=>{if(!donors.Add(who))donors.Remove(who);},can);
            }
            int y=59+(options.Length+1)/2*155;
            if(all.Count>limit)
            {
                for(int i=0;i<2;i++)
                {
                    string path=b+"More"+i;int to=donorPage+(i==0?-1:1);
                    panel.Repeat(path,root+"Actions/Left",i*300,y);
                    ActionButton(path,"Materials"+i,i==0?"上一页":"下一页",()=>donorPage=to,to>=0&&to*limit<all.Count);
                }
                y+=68;
            }
            string details=ids.Length==0?all.Count==0?"没有其他同种精灵。":"锁定、编队中或受冒险保护的精灵不可用作材料。":
                string.Join("\n",ids.Select(d=>NameOf(d)+"　"+Returns(d)));
            int h=Math.Max(55,Lines(details,25)*32+12);
            panel.Rect(b+"Context",y:y,height:h);panel.Text(b+"Context",details);
            var preview=q==null?current:Project(state,state.Allocation,ids);
            panel.Text(b+"Changes/Heading/Note","确认归元后生效");
            FitList(root,Differences(b,current,preview,y+h+10),405,id+"/"+donorPage);
            Button(root+"Actions/Left","ClearDonors","清空选择",donors.Clear,ids.Length>0);
            Button(root+"Actions/Right","ReviewMerge","确认归元",()=>{
                string op=Intent();
                string notice="贡献　"+q!.Offered+"　　　　实收　"+q.Applied+"　　　　溢出　"+q.Overflow;
                string list=string.Join("\n",ids.Select(d=>MemberLine(d)+"\n"+Returns(d)));
                Pick("确认归元",text:notice+"\n\n消耗材料与返还装备\n"+list,danger:true,
                    result:"将永久消耗 "+ids.Length+" 只精灵，无法撤销。"+(q.Overflow>0?"溢出的归元值不会保留。":""),
                    summary:(id,"目标　"+MemberLine(id),rank+"　　　"+value+"　　　"+budget),
                    confirm:new Option("确认归元",()=>{
                        Save(()=>ranks.AcceptAscension(q,op),"归元已完成，材料穿戴的装备已返还。");Navigate(1,1);
                    }));
            },q?.Applied>0);
        }
    }
}
