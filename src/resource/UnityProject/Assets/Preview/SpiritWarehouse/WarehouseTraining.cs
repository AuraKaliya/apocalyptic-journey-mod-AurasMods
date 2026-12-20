#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    public sealed partial class SpiritWarehousePreview
    {
        static readonly string[] TrainingPages={"Growth","Allocation","Ascension"};
        void Training(float position)
        {
            var root=At(window,"Training");
            for(int i=0;i<3;i++)
            {
                int index=i;
                string key="Tab"+i;
                Command(root,key,i==lesson);Click(root,key,()=>Open(1,index));
                Show(root,key+"/Icon",i==1?Glyph(5):Mark(1));
                Active(root,TrainingPages[i],i==lesson);
            }
            var page=At(root,TrainingPages[lesson]);
            scroll=At(page,"Scroll").GetComponent<ScrollRect>();
            var body=scroll.content;
            if(lesson==0)Growth(page,body);
            else if(lesson==1)Allocation(page,body);
            else Ascension(page,body);
            ScrollTo(scroll,position);
        }
        void Growth(RectTransform r,RectTransform b)
        {
            var s=Current;var e=Entry;
            var head=At(r,"Progress");
            Write(head,"Next",s.rank>=5?"已达最高星级":"距 "+(s.rank+1)+" 星还需 "+(Ranks[s.rank]-e.value)+" 点");
            Write(head,"Value","归元值　"+e.value+" / 16");
            Write(head,"More/Label","可分配本源  "+(Budget[s.rank]-e.allocation.Sum())+"  ›");
            Click(head,"More",()=>Open(1,1));
            for(int i=0;i<5;i++)Write(head,"Rank"+i+"/Star","★",i<s.rank?HoneyStar:Hue("776B8A"));
            int[] levels={8,16,25,36,45};
            Write(b,"Lessons/Note",levels.Count(x=>x<=s.level)+" / 5");
            for(int i=0;i<levels.Length;i++)
            {
                bool learned=s.level>=levels[i];
                var row=At(b,"Lesson"+i);
                Show(row,"Seal",Seal());
                var skill=(i==2?data.passives:data.intents)[e.lessons[i]];
                Write(row,"Level","Lv. "+levels[i],learned?Gold:Muted);
                Write(row,"Name",skill.name,learned?Ivory:Muted);
                Write(row,"State",learned?"已解锁":"待解锁",learned?Green:Muted);
                Show(row,"Icon",Symbol(skill));
            }
            Click(r,"Actions/Right",()=>Open(1,2));
        }
        static string Diff(int before,int after)=>before==after?before.ToString():before+" → "+after;
        Values Proposed(int[] points,int rank)
        {
            var s=Current;
            return Evaluate(s.equipment,new Spirit{
                rank=rank,healthBonus=s.healthBonus,attackBonus=s.attackBonus,
                attributes=Enumerable.Range(0,4).Select(i=>s.attributes[i]-Entry.allocation[i]+points[i]).ToArray()
            });
        }
        void ShowChanges(RectTransform b,Values before,Values after,int top)
        {
            var block=At(b,"Changes");Y(block,top);int i=0;
            for(int j=0;j<5;j++)
            {
                int v=before.combat[j],w=after.combat[j];if(v==w)continue;
                string key="Stat"+i++;
                Write(block,key+"/Name",Names[j]);Write(block,key+"/Values",Diff(v,w),v<w?Green:Red);
            }
            for(int j=0;j<10;j++)Active(block,"Stat"+j,j<i);
            Active(block,"None",i==0);
            Height(b,top+54+Math.Max(1,(i+1)/2)*53);
        }
        void Allocation(RectTransform r,RectTransform b)
        {
            int cap=Budget[Current.rank],free=cap-growthDraft.Sum();
            Write(r,"Budget/Balance",free+" / "+cap);
            Show(r,"Budget/Gem",Mark(10));
            At(r,"Budget/Progress").sizeDelta=new Vector2(564f*free/Math.Max(1,cap),8);
            var before=Evaluate(Current.equipment);var after=Proposed(growthDraft,Current.rank);
            for(int i=0;i<4;i++)
            {
                var row=At(b,"Origin"+i);int k=i;
                Write(row,"Amount",growthDraft[i]+" / 10");
                Write(row,"Change",Diff(before.origins[i],after.origins[i]),before.origins[i]==after.origins[i]?Ivory:after.origins[i]>before.origins[i]?Green:Red);
                Click(row,"Minus",()=>{growthDraft[k]--;Paint(Position);},growthDraft[k]>0);
                Click(row,"Plus",()=>{growthDraft[k]++;Paint(Position);},free>0&&growthDraft[k]<10);
            }
            ShowChanges(b,before,after,350);
            bool changed=!growthDraft.SequenceEqual(Entry.allocation);
            Click(r,"Actions/Left",()=>{ResetEdit();Paint();},changed);
            Write(r,"Actions/Right/Label",cap==0?"前往归元":"保存分配");
            Click(r,"Actions/Right",()=>{
                if(cap==0){Open(1,2);return;}
                for(int i=0;i<4;i++)Current.attributes[i]+=growthDraft[i]-Entry.allocation[i];
                Entry.allocation=growthDraft.ToArray();Paint();
            },cap==0||changed);
            if(cap==0)Write(b,"Changes/None","同种归元升星后，可获得本源点。");
            else Write(b,"Changes/None","出战属性保持不变");
        }
        string Protected(int id)=>demo.entries[id].locked?"已锁定":PositionOf(id)>=0?"编队保护":demo.entries[id].protectedInRun?"冒险保护":"";
        int Contribution=>materials.Sum(id=>demo.entries[id].value+1);
        int Received=>Math.Min(16-Entry.value,Contribution);
        int ResultRank=>Rank(Entry.value+Received);
        string Returns(int id)
        {
            string gear=string.Join("、",data.spirits[id].equipment.Where(i=>i>=0).Select(i=>Item(i).name+" +"+Item(i).level));
            return gear.Length==0?"无穿戴装备":"返还 "+gear;
        }
        void Ascension(RectTransform r,RectTransform b)
        {
            int rank=ResultRank;
            var head=At(r,"Outcome");
            Write(head,"Rank","星级　"+Diff(Current.rank,rank)+" 星");
            Write(head,"Budget","本源总点数　"+Diff(Budget[Current.rank],Budget[rank]));
            Write(head,"Total","归元值　"+Diff(Entry.value,Entry.value+Received));
            At(head,"Progress").sizeDelta=new Vector2(233f*(Entry.value+Received)/16,10);
            Write(head,"Gain0","贡献　"+Contribution);Write(head,"Gain1","实收　"+Received,Green);
            Write(head,"Gain2","溢出　"+(Contribution-Received),Contribution>Received?Red:Muted);
            var donors=Owned().Where(i=>i!=member&&data.spirits[i].nativeEnemyId==Current.nativeEnemyId).ToArray();
            Write(b,"Heading/Note","已选 "+materials.Count+" 只");
            for(int i=0;i<4;i++)
            {
                string key="Item"+i;
                Active(b,key,i<donors.Length);
                if(i>=donors.Length)continue;
                int id=donors[i];var s=data.spirits[id];var row=At(b,key);
                bool chosen=materials.Contains(id);
                var reason=Protected(id);bool can=reason.Length==0&&Current.rank<5;
                Write(row,"Name",NameOf(id),can?Ivory:Muted);
                Write(row,"Level","Lv. "+s.level+"　"+s.rank+" 星");
                Write(row,"State",can?"贡献 +"+(demo.entries[id].value+1):Current.rank==5?"目标已满星":reason,can?Gold:Muted);
                Show(row,"Portrait",Face(id)).color=can?Color.white:Hue("9994AD");
                Show(row,"Icon",Mark(!can?4:chosen?8:9));
                Select(b,key,chosen);
                Click(b,key,()=>{if(!materials.Add(id))materials.Remove(id);Paint(Position);},can);
            }
            int info=donors.Length>2?411:59+(donors.Length+1)/2*155;
            var context=At(b,"Context");Y(context,info);
            var text=Write(b,"Context",materials.Count==0?(donors.Length==0?"没有其他同种精灵。":"锁定、编队中或受冒险保护的精灵不可用作材料。"):
                string.Join("\n",materials.Select(i=>NameOf(i)+"　"+Returns(i))));
            int h=Mathf.Max(55,Mathf.CeilToInt(text.preferredHeight)+12);Height(context,h);
            ShowChanges(b,Evaluate(Current.equipment),Proposed(Entry.allocation,rank),info+h+10);
            Write(b,"Changes/Heading/Note","确认归元后生效");
            Click(r,"Actions/Left",()=>{materials.Clear();Paint();},materials.Count>0);
            Click(r,"Actions/Right",ReviewMerge,Received>0);
        }
        void ReviewMerge()
        {
            var target=Entry;
            var ids=materials.OrderBy(id=>id).ToArray();
            int received=Received;
            string note="星级　"+Diff(Current.rank,ResultRank)+" 星　　　归元值　"+Diff(Entry.value,Entry.value+received)+
                "　　　本源总点数　"+Diff(Budget[Current.rank],Budget[ResultRank]);
            string body="贡献　"+Contribution+"　　　　实收　"+received+"　　　　溢出　"+(Contribution-received)+
                "\n\n消耗材料与返还装备\n"+string.Join("\n",ids.Select(i=>MemberLine(i)+"\n"+Returns(i)));
            Sheet("确认归元",body,result:"将永久消耗 "+ids.Length+" 只精灵，无法撤销。"+(received<Contribution?"溢出的归元值不会保留。":""),
                danger:true,summary:(Face(member),"目标　"+MemberLine(member),note),action:new Option("确认归元",()=>{
                    Dismiss();
                    if(target!=Entry||ids.Any(i=>Protected(i).Length>0||demo.entries[i].consumed))return;
                    Entry.value+=received;
                    foreach(int id in ids){demo.entries[id].consumed=true;Array.Fill(data.spirits[id].equipment,-1);}
                    Sync(member);Open(1,1);
                }));
        }
        void ConfigureDrag()
        {
            for(int i=0;i<6;i++)
            {
                var drag=At(window,"Formation/Seat"+i).gameObject.AddComponent<WarehouseSeatDrag>();
                drag.index=i;drag.swap=(from,to)=>{
                    if(Team[from]<0||from==to)return;
                    Locate(Team[from]);seat=to;Paint();
                };
            }
        }
        void Formation()
        {
            var r=At(window,"Formation");
            Write(r,"Heading/Note",Team.Count(x=>x>=0)+" / 6");
            int origin=PositionOf(member),free=Array.IndexOf(Team,-1);
            for(int i=0;i<6;i++)
            {
                int id=Team[i],index=i;string key="Seat"+i;
                var row=At(r,key);
                Write(row,"Badge/Number",i+1);
                Select(r,key,i==seat);Show(row,"Portrait",id<0?null:Face(id));
                Write(row,"Name",id<0?"空位":NameOf(id));Active(row,"Empty",id<0);
                Write(row,"Level",id<0?"":"Lv. "+data.spirits[id].level+"　"+data.spirits[id].rank+" 星");
                Click(r,key,()=>{seat=index==origin?-1:index;Paint();});
            }
            int target=seat<0?-1:Team[seat];
            bool pending=seat>=0&&seat!=origin;
            string op=target<0?origin<0?"加入":"移动":origin<0?"替换":"交换";
            Write(r,"Hint/Info",pending?NameOf(member)+"　"+op+(target<0?"至第 "+(seat+1)+" 位":"　"+NameOf(target)):
                origin<0?"选择一个位置加入编队，也可替换现有成员。":"当前在第 "+(origin+1)+" 位。选择空位移动，选择队友交换。");
            Write(r,"Hint/Note",pending&&target>=0&&origin<0?"原成员会留在仓库。":"支持拖动队内成员预览换位。");
            Write(r,"Actions/Left/Label",pending?"取消":"移出编队");
            Write(r,"Actions/Right/Label",pending?"确认"+op:origin<0?"加入空位":"移至空位");
            Click(r,"Actions/Left",()=>{if(!pending)Team[origin]=-1;seat=-1;Paint();},pending||origin>=0);
            Click(r,"Actions/Right",()=>{
                if(!pending){seat=free;Paint();return;}
                if(origin>=0)Team[origin]=Team[seat];
                Team[seat]=member;seat=-1;Paint();
            },pending||free>=0);
        }
    }
}
#endif
