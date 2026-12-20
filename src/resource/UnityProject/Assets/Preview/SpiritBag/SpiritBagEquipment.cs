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
        int[] Available()
        {
            var equipped=new HashSet<int>(data.spirits.SelectMany(s=>s.equipment));
            return data.gear.Where(x=>x.slot==slot&&!equipped.Contains(x.id)).OrderByDescending(x=>x.grade)
                .ThenByDescending(x=>x.level).ThenBy(x=>x.id).Select(x=>x.id).ToArray();
        }
        void Equipment(RectTransform head,RectTransform body,RectTransform actions)
        {
            var ring=At(window,"Stage/Equipment");
            bool comparing=mode=="Gear";
            for(int n=0;n<5;n++)
            {
                int j=n;
                var socket=At(ring,"Slot"+j);int id=Current.equipment[j];
                Show(socket,"Art",Relic(Item(id)));
                Active(socket,"Selected",j==slot);Active(socket,"Empty",id<0);
                At(socket,"Tag").GetComponent<Image>().color=j==slot?Hue("855538"):Hue("19162F");
                Click(ring,"Slot"+j,()=>{slot=j;Switch(member,2);});
            }
            var old=Item(Current.equipment[slot]);
            var change=Item(pick);
            for(int n=0;n<2;n++)
            {
                var item=n==0?old:change;
                var panel=At(head,"Gear"+n);
                if(n==0)
                {
                    var main=At(panel,"Primary");
                    main.anchoredPosition=comparing?new Vector2(98,-83):new Vector2(320,-44);
                    main.sizeDelta=new Vector2(comparing?190:170,comparing?28:37);
                }
                panel.gameObject.SetActive(comparing||n==0);
                panel.sizeDelta=new Vector2(comparing?292:614,117);
                Select(head,"Gear"+n,n==1);
                Write(panel,"Caption",(n==0?"当前":pick<0?"卸下":"候选")+" · "+Parts[slot]);
                Write(panel,"Name",item?.name??(n==0?"未穿戴":"卸下后留空"));
                Write(panel,"Set",item!=null?data.sets[item.set].name:n==0?"点选装备格预览":"装备仍会保留");
                Write(panel,"Primary",item==null?"":(comparing?"":item.fixedStat?"固定  ":"主属性  ")+Keys[item.rolls[0]]+" +"+item.rolls[1]);
                Show(panel,"Art",Relic(item));
                Write(panel,"Grade",item==null?"":new string('★',item.grade)+"  +"+item.level);
            }
            Active(head,"Arrow",comparing);Active(head,"Remove",!comparing&&old!=null);
            Click(head,"Remove",()=>Preview("Gear",slot,At(head,"Remove")));
            int[] available=Available();
            int last=Math.Max(0,(available.Length-1)/12);
            sheet=Math.Min(sheet,last);
            var ids=available.Skip(12*sheet).Take(12).ToArray();
            Write(body,"Heading/Note",available.Length+" 件");
            Write(body,"Page/Text",(sheet+1)+" / "+(last+1));
            Active(body,"Empty",ids.Length==0);
            foreach(var name in new[]{"Previous","Next","Page"})Active(body,name,last>0);
            Click(body,"Previous",()=>{sheet--;ResetPreview();Paint();},sheet>0);
            Click(body,"Next",()=>{sheet++;ResetPreview();Paint();},sheet<last);
            var dim=new Color(1,1,1,.45f);
            At(body,"Previous/Arrow").GetComponent<Image>().color=sheet>0?Color.white:dim;
            At(body,"Next/Arrow").GetComponent<Image>().color=sheet<last?Color.white:dim;
            for(int n=0;n<12;n++)
            {
                string key="Item"+n;
                Active(body,key,n<ids.Length);
                if(n>=ids.Length)continue;
                int id=ids[n];var item=Item(id);var tile=At(body,key);
                Show(tile,"Icon",Relic(item));
                Select(body,key,id==pick);
                tile.GetComponent<Image>().color=id==pick?Color.white:item.grade switch
                    {3=>Hue("FFD6A2"),2=>Hue("E4C0FF"),_=>Hue("A7D9FF")};
                Active(tile,"Mark",id==pick);Write(tile,"Grade",new string('★',item.grade));
                Write(tile,"Level/Text","+"+item.level);
                Click(body,key,()=>{if(mode=="Gear"&&pick==id)Back();else Preview("Gear",slot,tile,id);});
            }
            int top=ids.Length>6?242:143;
            var rolls=At(body,"Rolls");Y(rolls,top);
            int rows=1;
            for(int n=0;n<2;n++)
            {
                var item=n==0?old:change;
                var col=At(rolls,"Group"+n);
                col.gameObject.SetActive(n==0||comparing);
                int count=Math.Max(0,(item?.rolls.Length??0)/2-1);
                if(n==0||comparing)rows=Math.Max(rows,count);
                Write(col,"Heading/Note",count+" 条");
                At(col,"Heading/Rule").sizeDelta=new Vector2(30,1);
                Write(col,"Heading/Title",n==0?comparing?"当前副属性":"副属性":pick<0?"卸下后":"候选副属性");
                for(int j=0;j<4;j++)
                {
                    var line=At(col,"Roll"+j);
                    line.gameObject.SetActive(j<Math.Max(1,count));
                    if(j>=count)
                    {
                        Write(line,"Key",item==null?"未穿戴":item.fixedStat?"仅固定属性":"暂无副属性");Write(line,"Value","");continue;
                    }
                    int k=item.rolls[2*j+2],v=item.rolls[2*j+3];
                    var stats=item.rolls.Skip(2).ToArray();
                    int total=Totals(stats).First(t=>t.key==k).value;
                    bool combined=total>v&&!Enumerable.Range(0,j).Any(i=>stats[i*2]==k);
                    Write(line,"Key",Keys[k]+(combined?" · 合计 +"+total:""));
                    Write(line,"Value",Amount(k,v));
                }
            }
            if(!comparing)
            {
                var group=At(rolls,"Group0");Write(group,"Heading/Title","副属性");
                for(int i=0;i<4;i++)At(group,"Roll"+i).anchoredPosition=new Vector2(i%2*301,-45-38*(i/2));
                rows=(rows+1)/2;
            }
            else for(int i=0;i<4;i++)At(rolls,"Group0/Roll"+i).anchoredPosition=new Vector2(0,-45-36*i);
            var report=At(body,"Report");
            int offset=top+54+rows*37;Y(report,offset);
            var pending=(int[])Current.equipment.Clone();
            if(comparing)pending[slot]=pick;
            Values before=Evaluate(comparing?Current.equipment:Array.Empty<int>()),after=Evaluate(pending);
            Write(report,"Heading/Title",!comparing?"装备总加成":pick<0?"卸下预览":"穿戴预览");
            Write(report,"Heading/Note",comparing?"下次出战生效":"含已生效的套装");
            int cells=0;
            void Stat(string name,int a,int b)
            {
                if(a==b)return;
                var cell=At(report,"Stat"+cells++);
                Write(cell,"Key",name);Write(cell,"Change",(comparing?a+" → "+b:"+"+(b-a))+(name=="开场超凡"?" 层":""),a>b?Red:Green);
            }
            for(int i=0;i<5;i++)Stat(Names[i],before.combat[i],after.combat[i]);
            for(int i=0;i<4;i++)Stat(Keys[i],before.origins[i],after.origins[i]);
            Stat("开场超凡",before.opening,after.opening);
            for(int i=0;i<10;i++)Active(report,"Stat"+i,i<cells);
            if(cells==0)Write(report,"Heading/Note","出战数值保持不变");
            var sets=At(report,"Sets");
            int start=50+(cells+1)/2*52;
            Y(sets,start);
            int lineY=50,index=0;
            void Entry(int setId,string caption,string note,Color color)
            {
                string key="Set"+index++;var row=At(sets,key);row.gameObject.SetActive(true);var description=At(row,"Description");
                Write(row,"Name",caption,color);
                var text=Write(row,"Description",note.Replace("Buff","状态"));
                float h=Mathf.Max(48,Mathf.Ceil(text.preferredHeight)+4);
                Height(description,h);Height(row,h+46);Y(row,lineY);
                lineY+=Mathf.CeilToInt(h)+51;
                Click(sets,key,()=>{expanded=expanded==setId?-1:setId;Paint(Position);},!comparing);
            }
            for(int i=0;i<data.sets.Length;i++)
            {
                before.counts.TryGetValue(i,out int a);after.counts.TryGetValue(i,out int b);
                var set=data.sets[i];
                if(!comparing&&b>0)
                {
                    string note=expanded==i&&!string.IsNullOrEmpty(set.effects[1])?"2 件　"+set.effects[0]+"\n4 件　"+set.effects[1]:
                        (b>=4?"4 件　":"2 件　")+set.effects[b>=4?1:0];
                    Entry(i,set.name+"　"+b+" 件　"+(expanded==i?"收起":"详情"),note,b>=2?Green:Muted);
                }
                if(comparing)foreach(int t in new[]{2,4})if((a>=t)!=(b>=t))
                    Entry(i,(a>=t?"失去　":"激活　")+set.name+" · "+t+" 件",set.effects[t/2-1],a>=t?Red:Green);
            }
            Write(sets,"Heading/Note",index==0?comparing?"套装效果保持不变":"尚未组成套装":comparing?"变化 "+index+" 项":"点选查看完整效果");
            for(int n=index;n<5;n++)Active(sets,"Set"+n,false);
            Height(body,offset+start+lineY+3);
            Write(actions,"Count",EquippedCount);
            Write(actions,"Note","下次出战生效");
            Write(actions,"Apply/Label",pick<0?"确认卸下":old==null?"确认穿戴":"确认更换");
            Click(actions,"Apply",()=>{
                if(pick>=0&&!Available().Contains(pick))return;
                Current.equipment[slot]=pick;sheet=0;ResetPreview();Paint();
            },comparing);
        }
    }
}
#endif
