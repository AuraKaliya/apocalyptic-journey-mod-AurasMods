#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using static AuraTools.Opening.OpeningSession;

namespace AuraTools.Opening
{
    public sealed partial class OpeningEditor
    {
        // Mutate only the edited slot. The inherited list is always copied, even on a first +/-.
        void Edit(Action<List<string>> mutate,bool confirmed=false)
        {
            if(!confirmed&&Current.Mode(Deck)!="replace"&&Current.List(Deck).Count>0)
            {
                Ask(L("自定义"),L("将替换这一栏的自定义清单。"),()=>Edit(mutate,true));
                return;
            }
            var load=Draft.Get(role,true);
            var copy=new List<string>(Raw(Draft,load,Deck));
            mutate(copy);
            var target=load.List(Deck);target.Clear();target.AddRange(copy);
            load.Set(Deck,copy.Count==0?"empty":"replace");
            Change();pending="";
        }
        void SwitchMode(string mode)
        {
            if(mode==Current.Mode(Deck))return;
            void Set()
            {
                var load=Draft.Get(role,true);
                if(mode=="replace"&&load.List(Deck).Count==0&&load.Mode(Deck)=="inherit")
                    load.List(Deck).AddRange(Raw(Draft,load,Deck));
                load.Set(Deck,mode);pending="";Filter.Side=0;Change();
            }
            if(mode=="empty")Ask(L("留空"),L("启程时将清空这一栏。切回自定义可恢复原有清单。"),Set);
            else Set();
        }
        void Accept(string kind,string id,Action accepted)
        {
            string key=Identity(kind,id);
            if(!Draft.Missing.TryGetValue(key,out string problem)){accepted();return;}
            Ask(L("确认新来源"),Name(Draft,kind,id)+" · "+problem,()=>{
                Command("accept",Draft,id,kind);Draft.Missing.Remove(key);Change();accepted();
            });
        }
        void Clear()=>Ask(L(Deck?"删除卡组清单":"删除遗物清单"),L("将移除这份自定义清单，并将本栏设为留空。"),()=>Edit(list=>list.Clear(),true));
        void Remove(string id,List<string> raw)
        {
            void Drop()=>Edit(list=>list.RemoveAll(v=>v==id),raw.All(v=>v==id));
            if(raw.All(v=>v==id))Ask(L("留空"),L("移除最后一项会将本栏设为留空。"),Drop);
            else Drop();
        }
        void Clean(List<string> raw,OpeningEquipment result)
        {
            var omitted=new HashSet<int>(result.OmittedIndices);
            string text=string.Join("、",omitted.Take(5).Select(i=>Name(Draft,Kind,raw[i])));
            Ask(L("清理无效项"),text+"    "+L("共 ")+omitted.Count+L(" 项")+
                (result.Fallback?" · "+L("清理后使用游戏默认"):""),()=>{
                Edit(list=>{list.Clear();list.AddRange(result.Items);},true);
                if(result.Fallback)Current.Set(Deck,"native");
            });
        }
        void Reorder(string target,string source)
        {
            if(source==""||source==target){pending=source==""?target:"";return;}
            Edit(list=>{
                if(!Deck)
                {
                    if(!list.Contains(source)||!list.Contains(target))return;
                    for(int i=0;i<list.Count;i++)
                        list[i]=list[i]==source?target:list[i]==target?source:list[i];
                    return;
                }
                var groups=list.Distinct().ToList();
                int to=groups.IndexOf(target);
                if(to<0||!groups.Remove(source))return;
                int copies=list.RemoveAll(id=>id==source);
                int next=to<groups.Count?list.IndexOf(groups[to]):list.Count;
                list.InsertRange(next,Enumerable.Repeat(source,copies));
            });
        }
        readonly Dictionary<string,string> moveTargets=new();
        void MoveControl(string key,string id)
        {
            moveTargets[key]=id;
            actions[key]=from=>{
                if(from!=""&&!moveTargets.ContainsKey(from))return;
                Filter.Focus=id;
                Reorder(id,from==""?pending:moveTargets[from]);
            };
        }
        void DeckList(List<string> raw,OpeningEquipment result)
        {
            var f=Filter;
            Section("Current",1108,116,292,L("当前卡组"));
            Put("Count",1428,116,234,42,result.Items.Count+" / 150"+L(" 张"),"Right");
            var bins=new int[4];
            foreach(var id in result.Items)
            {
                var c=Find("Card",id);
                if(int.TryParse(c.Cost,out int cost)&&cost>=0)bins[Math.Min(cost,3)]++;
            }
            Put("Costs",1110,164,105,58,L("费用分布"),"Muted","Text",18);
            for(int j=0;j<4;j++)
            {
                int h=Math.Max(2,(int)Math.Round(38.0*bins[j]/Math.Max(1,bins.Max())));
                int x=1214+j*104;
                Put("Bin."+j,x,226-h,62,h,"","Bar");
                Put("BinValue."+j,x,201-h,62,25,bins[j].ToString(),"Center","Text",17);
                Put("BinTitle."+j,x-8,228,78,28,j+(j==3?"+":"")+L(" 费"),"Center","Text",17);
            }
            bool invalid=result.OmittedIndices.Count>0;
            string[] ids=raw.Distinct().ToArray();
            int per=invalid||ids.Length>7?6:7;
            f.Side=Math.Max(0,Math.Min(f.Side,(ids.Length-1)/per));
            int row=0;
            foreach(var id in ids.Skip(f.Side*per).Take(per))
            {
                int y=266+row*66;
                string key="Move."+row;
                var item=Find("Card",id);
                bool valid=Valid(Draft,"Card",id);
                string title=Name(Draft,"Card",id);
                var face=Button(key,1108,y,360,64,(valid?Cost(item)+L(" 费")+"   ":"⚠  ")+title,()=>{},"Line",pending==id||id==f.Focus);
                if(valid)Art(face,"Card",item);
                face.Identity=id;face.DragGroup="Deck";MoveControl(key,id);
                int count=raw.Count(v=>v==id);
                void CountTo(int n)
                {
                    if(n<0||n>Limit||raw.Count-count+n>Limit){s.Notice=L("每栏最多 150 项");return;}
                    if(n==count||n>count&&!valid)return;
                    if(n==0){Remove(id,raw);return;}
                    Edit(list=>{
                        if(n>count)list.InsertRange(list.LastIndexOf(id)+1,Enumerable.Repeat(id,n-count));
                        else for(int v=n;v<count;v++)list.RemoveAt(list.LastIndexOf(id));
                    });
                }
                Button("Minus."+row,1482,y+6,48,52,"−",()=>CountTo(count-1),"Less");
                Field("Count."+row,1530,y+6,74,52,count.ToString(),title,v=>{
                    if(int.TryParse(v,out int n))CountTo(n);else s.Notice=L("请填写数量");
                },"ConfirmedInput");
                Button("Plus."+row,1604,y+6,48,52,"+",()=>CountTo(count+1),"More",false,valid&&raw.Count<Limit);
                foreach(var control in page.Cells.Skip(page.Cells.Count-3))control.Identity=id;
                row++;
            }
            if(ids.Length==0)EmptyCard();
            else if(pending==""&&page.Status=="")page.Status=L("可直接输入数量，设为 0 移除该牌");
            if(invalid)Button("Clean",1108,670,238,53,L("清理无效项")+" "+result.OmittedIndices.Count,()=>Clean(raw,result));
            if(ids.Length>per)Pager("List",1372,671,f.Side,(ids.Length+per-1)/per,n=>f.Side=n);
            if(pending!="")page.Status=L("请选择移入位置，排序不影响洗牌");
            Button("BaseDeck",1110,754,266,52,L("复制基础卡组"),()=>{
                void Copy()=>Edit(list=>{list.Clear();list.AddRange(s.BaseDeck);},true);
                if(raw.Count>0||Current.Cards.Count>0)Ask(L("复制基础卡组"),L("将替换当前卡组。仅复制基础卡牌，不含属性奖励。"),Copy);
                else Copy();
            },"",false,s.BaseDeck.Count>0);
            if(raw.Count!=0)Button("Clear",1392,754,264,52,L("删除卡组清单"),Clear,"Danger");
        }
        void EmptyCard()
        {
            var source=Source(Draft,Current,true);
            string text=source.CardsMode switch{"native"=>"游戏默认","empty"=>"留空",_=>"请添加条目或选择留空"};
            Put("Empty",1120,347,518,82,L(text),"Center");
        }
        void RelicList(List<string> raw,OpeningEquipment result)
        {
            const int slots=OpeningEquipment.EquippedSlots;
            var f=Filter;
            Section("Equipped",1108,116,310,L("已装备"));
            Put("Count",1462,116,190,42,result.EquippedCount+" / "+slots,"Right");
            for(int n=0;n<slots;n++)
            {
                int x=1110+n%3*182,y=175+n/3*186;
                if(n<result.EquippedCount)
                {
                    string id=result.Items[n],key="Slot."+n;
                    var c=Button(key,x,y,168,172,Name(Draft,"Relic",id),()=>{},"Slot",pending==id);
                    Art(c,"Relic",Find("Relic",id));c.Identity=id;c.DragGroup="Relics";MoveControl(key,id);
                    Button("Drop."+n,x+126,y,42,42,"×",()=>Remove(id,raw),"Link").Identity=id;
                }
                else Put("Unused."+n,x,y,168,172,L("空位"),"Vacant");
                Put("Position."+n,x+3,y+2,36,36,(n+1).ToString(),"Center","Text",18);
            }
            var reserve=result.Items.Skip(slots).ToList();
            Section("Reserve",1108,551,350,L("备用遗物"));
            Put("BenchCount",1492,551,158,42,reserve.Count+L(" 件"),"Right");
            f.Side=Math.Max(0,Math.Min(f.Side,reserve.Count-1));
            if(reserve.Count!=0)
            {
                string id=reserve[f.Side],key="Reserve.0";
                var tile=Button(key,1110,611,544,104,Name(Draft,"Relic",id),()=>{},"Bench",pending==id);
                Art(tile,"Relic",Find("Relic",id));tile.Identity=id;tile.DragGroup="Relics";MoveControl(key,id);
                Button("Swap",1366,637,226,52,L(pending==id?"取消":"选择换下的遗物"),()=>Reorder(id,pending)).Identity=id;
                Button("Remove.0",1596,637,52,52,"×",()=>Remove(id,raw),"Link").Identity=id;
            }
            else Put("EmptyBench",1110,611,544,100,L("暂无备用遗物"),"Muted");
            if(pending!="")page.Status=L("请选择交换位置");
            if(reserve.Count>1)Pager("Bench",1110,747,f.Side,reserve.Count,n=>f.Side=n);
            else Put("Total",1110,748,246,52,L("共 ")+result.Items.Count+" / 150"+L(" 件"),"Muted");
            if(result.OmittedIndices.Count>0)
                Button("Clean",1412,748,244,52,L("清理无效项")+" "+result.OmittedIndices.Count,()=>Clean(raw,result),"Danger");
            else if(raw.Count!=0)Button("Clear",1446,748,208,52,L("删除遗物清单"),Clear,"Danger");
        }
    }
}
