#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    public abstract partial class SpiritDetailPreview
    {
        protected sealed class Values
        {
            public int[] combat,origins;
            public int opening;
            public readonly Dictionary<int,int> counts=new();
        }
        protected Gear Item(int id)=>data.gear.FirstOrDefault(x=>x.id==id);
        // Illustration of the sample species' growth and permanent attributes, not battle simulation.
        protected Values Evaluate(int[] equipment,Spirit subject=null)
        {
            var v=new Values();
            subject??=Current;
            int[] acc=new int[10];
            Array.Copy(subject.attributes,acc,4);
            void Add(int[] entries)
            {
                for(int i=0;i<entries.Length;i+=2)acc[entries[i]]+=entries[i+1];
            }
            foreach(int id in equipment.Where(i=>i>=0))
            {
                var item=Item(id);
                Add(item.rolls);
                v.counts.TryGetValue(item.set,out int n);
                v.counts[item.set]=n+1;
                if(n==1)Add(data.sets[item.set].bonuses);
            }
            static int Stat(double n)=>(int)Math.Round(.9*Math.Round(n,MidpointRounding.AwayFromZero),MidpointRounding.AwayFromZero);
            int m=acc[0],s=acc[1],l=acc[2],p=acc[3];
            int Ranked(double n)=>(int)Math.Round(Stat(n)*(100+20*subject.rank)/100m,MidpointRounding.AwayFromZero);
            v.combat=new[]{Ranked(20+s*2.4+l*.8)+acc[4]+subject.healthBonus,Ranked(3+.8*m+.15*l+.25*p)+acc[9]+subject.attackBonus,Ranked(1+.2*s+.1*l+.55*p)+acc[8],
                Stat(3+.15*m+.1*p)+acc[6],100+acc[5]};
            v.origins=acc.Take(4).ToArray();
            v.opening=acc[7];
            return v;
        }
        static string Amount(int k,int n)=>"+"+n+(k==7?" 层":"");
        static IEnumerable<(int key,int value)> Totals(int[] entries)=>Enumerable.Range(0,entries.Length/2)
            .GroupBy(i=>entries[i*2]).Select(g=>(g.Key,g.Sum(i=>entries[2*i+1])));
        string EquippedCount=>"已穿戴  "+Current.equipment.Count(id=>id>=0)+" / 5";
        void Attributes(RectTransform head,RectTransform body,RectTransform actions)
        {
            var a=Evaluate(Current.equipment);var b=Evaluate(Array.Empty<int>());
            Write(actions,"Count",EquippedCount);
            for(int k=0;k<5;k++)
            {
                int j=k;
                string path="Stat"+j;var cell=At(head,path);
                Select(head,path,stat==j);Show(cell,"Icon",Glyph(j));
                Write(cell,"Name",Names[j]);Write(cell,"Value",a.combat[j],Tones[j]);
                int gain=a.combat[j]-b.combat[j];
                Write(cell,"Gain",gain==0?"装备 —":"装备 +"+gain,gain==0?Muted:Green);
                Click(head,path,()=>{
                    if(stat==j){Back();return;}
                    if(stat<0){restore=Position;keepPosition=true;}
                    returnTo=cell;stat=j;Paint();
                });
            }
            Active(body,"Origins",stat<0);Active(body,"Details",stat>=0);
            var related=stat<0?null:new[]{new[]{1,2,4},new[]{0,2,3,9},new[]{1,2,3,8},new[]{0,3,6},new[]{5}}[stat];
            string Sum(int j)=>b.origins[j]+"  +"+(a.origins[j]-b.origins[j])+"  =  "+a.origins[j];
            var sources=At(body,"Sources");
            if(stat<0)
            {
                radar.Set(a.origins,b.origins);
                var graph=At(body,"Origins");
                for(int i=0;i<4;i++)
                {
                    Write(graph,"Axis"+i,Keys[i]+"  "+a.origins[i]);
                    Write(graph,"Value"+i+"/Key",Keys[i]);Write(graph,"Value"+i+"/Sum",Sum(i));
                }
                Y(sources,444);
            }
            else
            {
                var read=At(body,"Details");
                Write(read,"Heading/Title",Names[stat]+"来源");
                Write(read,"Equation/Value0",b.combat[stat]);Write(read,"Equation/Value1",a.combat[stat]-b.combat[stat]);
                Write(read,"Equation/Value2",a.combat[stat]);
                var attributes=related.Where(k=>k<4).ToArray();
                Active(read,"Related",attributes.Length>0);
                for(int j=0;j<3;j++)
                {
                    Active(read,"Origin"+j,j<attributes.Length);
                    if(j>=attributes.Length)continue;
                    Write(read,"Origin"+j+"/Title",Keys[attributes[j]]);
                    Write(read,"Origin"+j+"/Sum",Sum(attributes[j]));
                }
                Y(sources,attributes.Length==0?180:309);
            }
            Write(sources,"Heading/Note",stat<0?"含已生效的数值加成":stat==4?"个体速度与装备加成相加":"本源按种族规则折算为"+Names[stat]);
            int index=0;
            void Row(string name,Sprite sprite,int[] rolls)
            {
                var terms=Totals(rolls).Where(t=>related==null||related.Contains(t.key));
                string values=string.Join("　",terms.Select(t=>Keys[t.key]+" "+Amount(t.key,t.value)));
                if(values.Length==0)return;
                var row=At(sources,"Item"+index++);
                Show(row,"Art",sprite);Write(row,"Name",name);Write(row,"Values",values);
            }
            foreach(int id in Current.equipment.Where(id=>id>=0))
            {
                var gear=Item(id);Row(gear.name,Relic(gear),gear.rolls);
            }
            foreach(var entry in a.counts.Where(x=>x.Value>=2))
            {
                var set=data.sets[entry.Key];Row(set.name+" · 2 件",chosen,set.bonuses);
            }
            Active(sources,"Empty",index==0);
            Write(sources,"Empty",stat<0?"这只精灵尚未穿戴装备。":"当前装备没有提供相关加成。");
            for(int j=0;j<7;j++)Active(sources,"Item"+j,j<index);
            Height(body,-sources.anchoredPosition.y+50+83*Math.Max(1,index));
        }
        static Color SkillColor(Skill skill)=>skill?.kind switch
        {
            "攻击"=>Hue("FFB28C"),"干扰"=>Hue("DEB1FF"),"支援"=>Green,"防御"=>Hue("9DD7FF"),_=>Gold
        };
        protected Sprite Symbol(Skill skill)=>skill==null?null:string.IsNullOrEmpty(skill.icon)?Glyph(8):
            ImageFile(Path.Combine(Game,"Icon/ActionIcon/"+skill.icon+".png"));
        static string Cost(Skill s)=>string.IsNullOrEmpty(s?.kind)?"":"魔能 "+s.cost+"　 冷却 "+s.delay;
        void Abilities(RectTransform head,RectTransform body,RectTransform actions)
        {
            var passive=data.passives[Current.passive];
            Write(head,"Passive/Name",passive.name);
            Show(head,"Passive/Seal/Icon",Symbol(passive));
            int element=ElementOf(Current);
            Write(head,"Element/Name",Elements[element]+"元素",Hues[element]);
            ShowElement(head,"Element/Icon",Element(element));
            bool canSwap=Current.learnedPassives.Any(id=>id!=Current.passive);
            Write(head,"Passive/Arrow",canSwap?"›":"↓");
            Click(head,"Passive",()=>{
                if(canSwap)Preview("Passive",0,At(head,"Passive"));else Jump(true);
            });
            Write(actions,"Count","已装配意图  "+Current.skills.Count(id=>id>=0)+" / 3");
            for(int n=0;n<3;n++)
            {
                int i=n,id=Current.skills[i];var tile=At(body,"Intent"+i);
                Skill skill=id<0?null:data.intents[id];
                Write(tile,"Index",new[]{"Ⅰ","Ⅱ","Ⅲ"}[i]);
                Write(tile,"Kind",skill?.kind??"空位",SkillColor(skill));
                Write(tile,"Name",skill?.name??"选择意图");
                Write(tile,"Cost",Cost(skill));
                Write(tile,"Effect",skill?.note.Replace("为目标敌人施加","为目标敌人\n施加").Replace("为自身施加","为自身施加\n")
                    .Replace("为自身获得","为自身获得\n").Replace("0.8点护盾","0.8\n点护盾")??"从已学意图中装配");
                Show(tile,"Seal/Icon",Symbol(skill));
                tile.GetComponent<Image>().color=Color.Lerp(Color.white,SkillColor(skill),.53f);
                Click(body,"Intent"+i,()=>Preview("Intent",i,tile));
            }
            var foot=At(body,"Passive");
            Write(foot,"Name",passive.name);
            var note=Write(foot,"Effect",passive.note);
            Show(foot,"Seal/Icon",Symbol(passive));
            Click(body,"Passive",()=>Preview("Passive",0,foot),canSwap);
            float height=Mathf.Max(135,Mathf.Ceil(note.preferredHeight)+63);
            Height(foot,height);Height(At(foot,"Effect"),height-56);Height(body,442+height);
        }
        void Compare(RectTransform head,RectTransform body,RectTransform actions)
        {
            bool intent=mode=="Intent";
            int previous=intent?Current.skills[edit]:Current.passive;
            var label=intent?"意图 "+(edit+1):"被动";
            int[] ids=(intent?Current.learned.Where(i=>i!=previous&&((SwapIntents&&previous>=0)||!Current.skills.Contains(i))):
                Current.learnedPassives.Where(i=>i!=previous)).Distinct().ToArray();
            bool noChoices=ids.Length==0;
            if(noChoices)
            {
                Active(actions,"Apply",false);
                Write(actions,"Back/Label","返回");
                Write(window,"Footer/Hint","已学意图均已装配");
            }
            Skill Get(int i)=>i<0?null:intent?data.intents[i]:data.passives[i];
            Color Tone(int i)=>i<0?Muted:SkillColor(Get(i));
            var compare=At(body,"Compare");
            var old=Get(previous);var after=Get(pick);
            for(int k=0;k<2;k++)
            {
                int id=k==0?previous:pick;Skill s=Get(id);var title=k==0?"当前":"候选";
                var box=At(head,"Skill"+k);
                Select(head,"Skill"+k,k==1&&id>=0);
                Write(box,"Caption",k==1&&noChoices?"装配状态":title+" · "+label+(intent&&s!=null?" · "+s.kind:""));
                Write(box,"Name",s?.name.Replace("·","\n")??(k==0?"空位":noChoices?"暂无其他已学意图":"点选下方候选"),Tone(id));
                Write(box,"Cost",Cost(s));Show(box,"Seal/Icon",Symbol(s));
                var side=At(compare,"Side"+k);
                Write(side,"Label",title+"  "+(s?.name??(k==0?"空位":"待选择")),Tone(id));
                Write(side,"Effect",s?.note.Replace("。每层","。\n每层")??(k==0?"这个位置还未装配意图。":"点选上方候选查看效果。"));
                At(side,"Accent").GetComponent<Image>().color=Tone(id);
            }
            Active(compare,"Side1",!noChoices);
            Write(compare,"Heading/Title",noChoices?"当前效果":"效果对比");
            Write(body,"Heading/Title",intent?"可选意图":"可选被动");Write(body,"Heading/Note",ids.Length+" 项");
            for(int n=0;n<6;n++)
            {
                var key=(intent?"Candidate":"Badge")+n;
                Active(body,"Candidate"+n,intent&&n<ids.Length);
                Active(body,"Badge"+n,!intent&&n<ids.Length);
                if(n>=ids.Length)continue;
                int id=ids[n];var s=Get(id);var tile=At(body,key);
                Select(body,key,pick==id);Active(tile,"Check",id==pick);
                Show(tile,"Seal/Icon",Symbol(s));Write(tile,"Name",s.name,Tone(id));
                int occupied=intent?Array.IndexOf(Current.skills,id):-1;
                Write(tile,"Cost",occupied<0?Cost(s):"与意图 "+(occupied+1)+" 互换");
                Click(body,key,()=>{pick=id;Paint(Position);});
            }
            int start=intent?54+104*((ids.Length+1)/2):54+175*((ids.Length+2)/3);
            Y(compare,start);
            float minimum=intent?(ids.Length>4?170:114):149;
            var height=Mathf.Max(minimum,Mathf.Max(captions[At(compare,"Side0/Effect")].preferredHeight,
                captions[At(compare,"Side1/Effect")].preferredHeight)+61);
            for(int i=0;i<2;i++)
            {
                var side=At(compare,"Side"+i);
                Height(side,height);Height(At(side,"Accent"),height);Height(At(side,"Effect"),Mathf.Max(1,height-50));
            }
            Height(body,start+53+height);
            Write(actions,"Note",noChoices?"":!intent?"可装备 1 项":
                after==null?"尚未选择":old==null?"装配到空位":old.cost==after.cost&&old.delay==after.delay?"魔能与冷却不变":
                $"魔能 {old.cost} → {after.cost}\n冷却 {old.delay} → {after.delay}");
            Write(actions,"Apply/Label",previous<0?"确认装配":intent&&pick>=0&&Current.skills.Contains(pick)?"确认互换":"确认更换");
            Click(actions,"Apply",()=>{
                if(!ids.Contains(pick))return;
                if(intent)
                {
                    int occupied=Array.IndexOf(Current.skills,pick);
                    if(occupied>=0)Current.skills[occupied]=previous;
                    Current.skills[edit]=pick;
                }
                else Current.passive=pick;
                Back();
            },pick>=0);
        }
    }
}
#endif
