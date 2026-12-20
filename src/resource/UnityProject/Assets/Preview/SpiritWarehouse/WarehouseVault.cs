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
        int gearId,gearPart,gearSort,gearFilter,batch,truth,essence,serial,banner;
        string gearSearch,preset;
        readonly HashSet<int> locks=new(),selected=new();
        readonly Dictionary<string,int[]> kits=new();
        readonly int[] goals=new int[3];
        readonly int[] draws=new int[3];
        static readonly string[] GearOrders={"默认顺序","等级降序","品质降序","名称顺序"};
        static readonly string[] GearFilters={"全部装备","未穿戴","已穿戴","已锁定","预设保护"};
        void ResetVault()
        {
            gearId=gearPart=gearSort=gearFilter=batch=banner=0;gearSearch="";truth=640;essence=230;
            serial=data.gear.Max(g=>g.id)+1;
            patterns.Clear();foreach(var g in data.gear.Take(60))patterns.Add((g.set,g.slot),g);
            locks.Clear();locks.UnionWith(demo.locked);
            selected.Clear();kits.Clear();preset="林间晨露";kits[preset]=new[]{25,26,27};
            Array.Clear(goals,0,3);draws[0]=12;draws[1]=3;draws[2]=8;
        }
        int Owner(int id)=>Array.FindIndex(data.spirits,s=>s.equipment.Contains(id));
        string PresetNames(int id)=>string.Join("、",kits.Where(k=>k.Value.Contains(id)).Select(k=>k.Key));
        string Protection(int id)=>Owner(id)>=0?"穿戴中":locks.Contains(id)?"已锁定":PresetNames(id).Length>0?"预设保护":"";
        string LabelOf(int id)=>id<0?"空位":Item(id).name+" +"+Item(id).level;
        readonly Dictionary<(int,int),Gear> patterns=new();
        Gear ItemByPart(int set,int part)=>patterns[(set,part)];
        bool MatchesGear(Gear g)
        {
            int owner=Owner(g.id);
            if(gearPart>0&&gearPart!=g.slot+1)return false;
            if(gearFilter==1&&owner>=0||gearFilter==2&&owner<0||gearFilter==3&&!locks.Contains(g.id)||gearFilter==4&&PresetNames(g.id).Length==0)return false;
            var text=g.name+" "+Parts[g.slot]+" "+data.sets[g.set].name+" "+(owner>=0?NameOf(owner):"");
            return text.IndexOf(gearSearch.Trim(),StringComparison.OrdinalIgnoreCase)>=0;
        }
        void Vault(float position)
        {
            var root=At(window,"Inventory");
            var shelf=At(root,"Shelf");
            var shelfItems=data.gear.Where(MatchesGear);
            var all=(gearSort switch{
                1=>shelfItems.OrderByDescending(g=>g.level),2=>shelfItems.OrderByDescending(g=>g.grade),
                3=>shelfItems.OrderBy(g=>g.name),_=>shelfItems.OrderBy(g=>g.slot)
            }).ThenBy(g=>g.id).ToArray();
            int index=Math.Max(0,Array.FindIndex(all,v=>v.id==gearId)),page=index/24;
            bool any=all.Length>0;
            gearId=any?all[index].id:-1;
            void Filter(){gearId=-1;Paint();}
            Index(shelf,batch==0?"圣遗物仓库":batch==1?"批量分解":"编辑预设",batch==0?all.Length+" 件":"已选 "+selected.Count+" 件",page,(all.Length+23)/24,n=>{gearId=all[24*n].id;Paint();});
            Active(shelf,"Search/Clear",gearSearch.Length>0);
            Click(shelf,"Filter",()=>Choices("穿戴与保护",GearFilters,gearFilter,k=>{gearFilter=k;Filter();}));
            Click(shelf,"Sort",()=>Choices("圣遗物排序",GearOrders,gearSort,k=>{gearSort=k;Filter();}));
            Command(shelf,"Filter",gearFilter>0);Command(shelf,"Sort",gearSort>0);
            for(int i=0;i<6;i++)
            {
                int n=i;Command(shelf,"Part"+i,gearPart==i);
                Click(shelf,"Part"+i,()=>{gearPart=n;Filter();});
            }
            for(int i=0;i<24;i++)
            {
                int k=24*page+i;string key="Item"+i;
                Active(shelf,key,k<all.Length);if(k>=all.Length)continue;
                var g=all[k];var row=At(shelf,key);
                bool mark=batch==0?g.id==gearId:selected.Contains(g.id);
                Select(shelf,key,mark);
                row.GetComponent<Image>().color=mark?Color.white:g.grade switch {3=>Hue("FFD59D"),2=>Hue("DEB4FF"),_=>Hue("AED3FF")};
                int owner=Owner(g.id);
                Show(row,"Icon",Relic(g));Show(row,"Owner",owner>=0?Face(owner):null);
                Show(row,"Seal",owner>=0?Seal():null);
                Active(row,"Mark",mark);Show(row,"Lock",!mark&&locks.Contains(g.id)?Mark(4):null);
                Write(row,"Level","+"+g.level);Write(row,"Grade",new string('★',g.grade));
                Click(shelf,key,()=>{
                    if(batch!=0&&!selected.Remove(g.id)){
                        if(batch==2)selected.RemoveWhere(id=>Item(id).slot==g.slot);
                        selected.Add(g.id);
                    }
                    gearId=g.id;Paint();
                });
            }
            Active(shelf,"Reset",!any);
            Click(shelf,"Reset",()=>{gearSearch="";gearFind.SetTextWithoutNotify("");gearPart=gearFilter=0;Filter();});
            var commands=batch==0?new[]{"祈愿","装备预设","批量分解"}:new[]{"取消","清空选择",batch==1?"分解明细":"保存预设"};
            for(int j=0;j<3;j++){Write(shelf,"Action"+j+"/Label",commands[j]);Command(shelf,"Action"+j,j==(batch==0?0:2));}
            Click(shelf,"Action0",()=>{if(batch==0)Wishes();else{batch=0;selected.Clear();Paint();}});
            Click(shelf,"Action1",()=>{if(batch==0)Presets();else{selected.Clear();Paint();}});
            Click(shelf,"Action2",()=>{if(batch==0){batch=1;selected.Clear();Paint();}else ReviewBatch();},batch==0||selected.Count>0);
            Active(root,"Empty",!any);Active(root,"Relic",any);Active(root,"Info",any);
            if(any)RelicDetails(root,Item(gearId),position);
        }
        void RelicDetails(Transform root,Gear item,float position)
        {
            var stage=At(root,"Relic");var r=At(root,"Info");
            int owner=Owner(item.id);bool protect=locks.Contains(item.id);
            var set=data.sets[item.set];bool fixedStat=item.fixedStat;
            Write(stage,"Badge/Label",Parts[item.slot]+"位");
            Show(stage,"Lock/Icon",Mark(protect?4:5));
            Click(stage,"Lock",()=>Confirm(protect?"解除锁定":"锁定装备",LabelOf(item.id)+"\n\n锁定后可防止误分解。",protect?"解除锁定":"确认锁定",()=>{
                if(!locks.Remove(item.id))locks.Add(item.id);Paint(Position);
            }));
            Show(stage,"Portrait",Relic(item));
            for(int i=0;i<5;i++){Active(stage,"Star"+i,i>0&&i<4);Write(stage,"Star"+i,"★",i<=item.grade?HoneyStar:Hue("71667B"));}
            Write(stage,"Name",LabelOf(item.id));Write(stage,"Set",set.name);
            Show(stage,"Owner/Avatar",owner>=0?Face(owner):null);
            Write(stage,"Owner/Label",owner>=0?NameOf(owner)+"   ›":"未穿戴");
            Click(stage,"Owner",()=>{Locate(owner);Open(0,2);slot=item.slot;Paint();},owner>=0);
            Write(stage,"Equip/Label",owner>=0?"转移 / 互换":"选择穿戴者");
            Click(stage,"Equip",()=>Wearers(false),Owned().Any());
            Click(stage,"Unequip",()=>Confirm("卸下装备",NameOf(owner)+" 将卸下 "+LabelOf(item.id)+"，保留原有锁定和预设。","确认卸下",
                ()=>{data.spirits[owner].equipment[item.slot]=-1;Paint();}),owner>=0);
            string[] balances={"库存  "+data.gear.Length+" / 1000","精粹  "+essence,"真理  "+truth};
            for(int i=0;i<3;i++){Show(r,"Balances/Icon"+i,Mark(new[]{0,10,1}[i]));Write(r,"Balances/Counter"+i,balances[i]);}
            scroll=At(r,"Scroll").GetComponent<ScrollRect>();var b=scroll.content;
            int key=item.rolls[0];
            Write(b,"Main/Title",fixedStat?"固定属性":"主属性");Write(b,"Main/Note",Parts[item.slot]+"位");
            Show(b,"Primary/Icon",key switch{4=>Glyph(0),9=>Glyph(1),5=>Glyph(4),_=>Mark(1)});
            Write(b,"Primary/Name",Keys[key]);Write(b,"Primary/Amount","+"+item.rolls[1]);
            int count=item.rolls.Length/2-1;
            Active(b,"Sub",!fixedStat);Write(b,"Sub/Note",count+" 条");
            for(int i=0;i<4;i++)
            {
                string path="Stat"+i;
                Active(b,path,!fixedStat&&i<Math.Max(1,count));
                if(i>=count){Write(b,path+"/Name","暂无副属性");Write(b,path+"/Amount","");continue;}
                int statKey=item.rolls[2*i+2];
                Write(b,path+"/Name",Keys[statKey]);Write(b,path+"/Amount","+"+item.rolls[2*i+3]+(statKey==7?" 层":""));
            }
            var effects=At(b,"Effects");int y=fixedStat?136:count>2?300:246;Y(effects,y);
            int parts=owner<0?0:data.spirits[owner].equipment.Count(i=>Item(i)?.set==item.set);
            Write(effects,"Heading/Note",parts>0?"已穿戴 "+parts+" 件":"未穿戴");Write(effects,"Set/Name",set.name);
            int bottom=54;
            for(int i=0;i<2;i++)
            {
                string name="Set/Bonus"+i;
                string tip=set.effects[i];
                Active(effects,name,!string.IsNullOrEmpty(tip));Active(effects,"Set/Threshold"+i,!string.IsNullOrEmpty(tip));
                if(string.IsNullOrEmpty(tip))continue;
                int threshold=2+i*2;
                var color=parts>=threshold?Green:Muted;
                Write(effects,"Set/Threshold"+i,threshold+" 件",color);
                Y(At(effects,"Set/Threshold"+i),bottom);
                var t=Write(effects,name,tip.Replace("Buff","状态").Replace("。","。\n").TrimEnd(),color);
                t.resizeTextForBestFit=false;
                t.alignment=TextAnchor.UpperLeft;
                var box=At(effects,name);Y(box,bottom);
                int h=Math.Max(42,Mathf.CeilToInt(t.preferredHeight)+13);Height(box,h);bottom+=h+6;
            }
            Height(At(effects,"Set"),bottom+12);
            Y(At(effects,"Presets"),bottom+114);Y(At(effects,"Saved"),bottom+160);
            string kit=PresetNames(item.id);Write(effects,"Saved",kit.Length==0?"未加入预设":kit);
            Height(b,y+bottom+225);
            int cost=10*item.level;
            Write(r,"Actions/Cost",item.level==5?"强化已达上限":"消耗 "+cost+" 精粹");
            Write(r,"Actions/Enhance/Label",item.level==5?"已满级":essence<cost?"精粹不足":"强化至 +"+(item.level+1));
            Click(r,"Actions/Enhance",()=>Confirm("强化圣遗物",LabelOf(item.id)+" → +"+(item.level+1)+"\n"+(owner<0?"未穿戴":"穿戴者　"+NameOf(owner))+
                "\n"+(fixedStat?"固定属性将提升。":"强化后新增一条副属性。")+"消耗 "+cost+" 精粹，剩余 "+(essence-cost)+"。","确认强化",()=>{
                essence-=cost;item.level++;
                if(fixedStat)item.rolls[1]=item.level*(item.slot==0?8:2);
                else item.rolls=item.rolls.Concat(new[]{(item.level+item.id)%4,item.grade==3?2:1}).ToArray();
                Paint();
            }),item.level<5&&essence>=cost);
            ScrollTo(scroll,position);
        }
    }
}
#endif
