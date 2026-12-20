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
        private static readonly string[] GearOrders={"默认顺序","等级降序","品质降序","名称顺序"};
        private static readonly string[] GearFilters={"全部装备","未穿戴","已穿戴","已锁定","预设保护"};
        private int gearPart,gearSort,gearFilter,batch;
        private string gearSearch="",preset="";
        private string? relicId;
        private readonly HashSet<string> marked=new(StringComparer.Ordinal);
        private EquipmentDrawReceipt? reception;
        private bool playing;

        private void ResetInventory()
        {
            gearPart=gearSort=gearFilter=batch=0;
            gearSearch=preset="";relicId=null;marked.Clear();reception=null;playing=false;
        }
        private int PartOf(CompanionEquipment e)=>Array.IndexOf(SpiritArchive.Slots,Rule(e)?.Slot??"");
        private string SlotName(CompanionEquipment e)=>PartOf(e) is int i&&i>=0?SpiritArchive.Parts[i]+"位":"部位暂缺";
        private string LabelOf(CompanionEquipment e)=>ItemName(e)+" +"+e.Level;
        private bool Matches(StoredEquipment row)
        {
            var e=row.Equipment;
            if(gearPart>0&&gearPart!=PartOf(e)+1)return false;
            if(gearFilter==1&&e.EquippedBy!=null||gearFilter==2&&e.EquippedBy==null||gearFilter==3&&!row.Locked||gearFilter==4&&row.Presets.Count==0)return false;
            return SpiritArchive.Match(ItemName(e)+" "+SlotName(e)+" "+SetName(SetId(e))+" "+(e.EquippedBy==null?"":NameOf(e.EquippedBy)),gearSearch.Trim());
        }
        private void Vault()
        {
            const string shelf="Inventory/Shelf/",info="Inventory/Info/";
            var vault=inventory!;
            var request=wishes.State();
            var drawState=request.IsSuccess?request.Value:null;
            var entries=vault.Items.Where(Matches);
            var list=(gearSort switch{
                1=>entries.OrderByDescending(g=>g.Equipment.Level),2=>entries.OrderByDescending(g=>g.Grade),
                3=>entries.OrderBy(g=>ItemName(g.Equipment)),_=>entries
            }).ToArray();
            int at=Math.Max(0,Array.FindIndex(list,g=>g.Equipment.Id==relicId)),current=at/24;
            var active=list.ElementAtOrDefault(at);
            relicId=active?.Equipment.Id;
            Pager(shelf+"Index/",batch==0?"圣遗物仓库":(batch==1?"分解":"预设")+" · 已选 "+marked.Count,list.Length,24,current,
                n=>relicId=list[n*24].Equipment.Id,"件");
            Lookup(shelf+"Search","FindGear",gearSearch,"名称、套装或穿戴者",v=>{gearSearch=v;relicId=null;});
            Command(shelf+"Filter",gearFilter!=0);Command(shelf+"Sort",gearSort!=0);
            panel.Image(shelf+"Filter/Icon","Mark6");panel.Image(shelf+"Sort/Icon","Mark7");
            Button(shelf+"Filter","FilterGear","筛选",()=>Choices("穿戴与保护",GearFilters,gearFilter,k=>{gearFilter=k;relicId=null;}));
            Button(shelf+"Sort","SortGear","排序",()=>Choices("圣遗物排序",GearOrders,gearSort,k=>{gearSort=k;relicId=null;}));
            for(int i=0;i<6;i++)
            {
                int part=i;Command(shelf+"Part"+i,gearPart==i);
                Button(shelf+"Part"+i,"Part"+i,i==0?"全部":SpiritArchive.Parts[i-1],()=>{gearPart=part;relicId=null;});
            }
            for(int i=0;i<24;i++)
            {
                string path=shelf+"Item"+i;
                var entry=list.ElementAtOrDefault(current*24+i);
                panel.Visible(path,entry!=null);if(entry==null)continue;
                var e=entry.Equipment;
                Choose(path,e.Id==relicId||marked.Contains(e.Id));Art(path+"/Icon",e);
                panel.Text(path+"/Grade",new string('★',Math.Clamp(entry.Grade,0,5)));panel.Text(path+"/Level","+"+e.Level);
                panel.Image(path+"/Seal",e.EquippedBy!=null?"Medallion":"");Portrait(path+"/Owner",e.EquippedBy,33,33);
                panel.Image(path+"/Lock",entry.Locked&&!marked.Contains(e.Id)?"Mark4":"");
                panel.Visible(path+"/Mark",marked.Contains(e.Id));
                Button(path,"Relic"+i,LabelOf(e),()=>{
                    relicId=e.Id;if(batch==0||marked.Remove(e.Id))return;
                    if(batch==2)
                    {
                        if(PartOf(e)<0){message="该件部位不可用。";return;}
                        foreach(var old in vault.Items.Where(g=>PartOf(g.Equipment)==PartOf(e)))marked.Remove(old.Equipment.Id);
                    }
                    marked.Add(e.Id);
                });
            }
            bool clear=active==null&&(gearSearch.Length+gearPart+gearFilter>0);
            panel.Visible(shelf+"Reset",clear);Button(shelf+"Reset","ResetGear","清空条件",()=>{gearSearch="";gearPart=gearFilter=0;},clear);
            panel.Visible("Inventory/Empty",active==null);
            panel.Text("Inventory/Empty",vault.Items.Count==0?"还没有圣遗物，可从左下角进入祈愿":"没有匹配的圣遗物");
            panel.Visible("Inventory/Relic",active!=null);
            foreach(string key in new[]{"Scroll","ScrollBar","Actions"})panel.Visible(info+key,active!=null);
            string[] captions=batch==0?new[]{"祈愿","装备预设","批量分解"}:new[]{"取消","清空选择",batch==1?"分解预览":"保存预设"};
            for(int i=0;i<3;i++)Command(shelf+"Action"+i,i==(batch==0?0:2));
            ActionButton(shelf+"Action0","Wishes",captions[0],()=>{
                if(batch!=0){batch=0;marked.Clear();return;}
                Wishes(Read(wishes.State()));
            });
            ActionButton(shelf+"Action1","Presets",captions[1],()=>{if(batch==0)Presets();else marked.Clear();});
            ActionButton(shelf+"Action2","Batch",captions[2],()=>{
                if(batch==0){batch=1;marked.Clear();}else ReviewBatch();
            },batch==0?vault.Items.Count>0:marked.Count>0);
            long essence=vault.Materials.GetValueOrDefault("Terrias/Essence");
            string[] balances={"库存  "+vault.Items.Count+" / "+(drawState?.Capacity.ToString()??"—"),"精粹  "+essence,"真理  "+(drawState?.Truth?.ToString()??"—")};
            for(int i=0;i<3;i++)
            {
                panel.Image(info+"Balances/Icon"+i,"Mark"+new[]{0,10,1}[i]);panel.Text(info+"Balances/Counter"+i,balances[i]);
            }
            if(active!=null)RelicDetails(active,essence);
        }
        private void RelicDetails(StoredEquipment row,long essence)
        {
            const string stage="Inventory/Relic/",info="Inventory/Info/",b=info+Content;
            var e=row.Equipment;string? owner=e.EquippedBy;
            bool valid=row.UnavailableReason==null&&PartOf(e)>=0;
            string label=LabelOf(e),op=Intent();
            panel.Text(stage+"Badge/Label",SlotName(e));panel.Image(stage+"Lock/Icon",row.Locked?"Mark4":"Mark5");
            string title=row.Locked?"解除锁定":"锁定装备";
            Button(stage+"Lock","GearLock",title,()=>Confirm(title,label+"\n锁定后可防止误分解。",title,
                ()=>Save(()=>gear.SetLocked(Collection,e.Id,e.Revision,!row.Locked,op),"锁定状态已保存。")),batch==0);
            Art(stage+"Portrait",e);
            for(int i=0;i<5;i++)
            {
                panel.Visible(stage+"Star"+i,i>0&&i<4);
                panel.Text(stage+"Star"+i,"★",i<=row.Grade?"FFD77C":"71667B");
            }
            panel.Text(stage+"Name",label);panel.Text(stage+"Set",SetName(SetId(e)));
            Portrait(stage+"Owner/Avatar",owner,57,50);
            ActionButton(stage+"Owner","Owner",owner==null?"未穿戴":NameOf(owner)+"   ›",()=>{
                SelectMember(owner!);Navigate(0,2);slot=Math.Max(0,PartOf(e));
            },owner!=null&&records.ContainsKey(owner)&&batch==0);
            ActionButton(stage+"Equip","Equip",owner==null?"选择穿戴者":"转移 / 互换",()=>Wearers(e),valid&&batch==0&&records.Keys.Any(x=>x!=owner));
            ActionButton(stage+"Unequip","Unequip","卸下",()=>Transfer(e,owner!,true),owner!=null&&valid&&batch==0);
            bool fixedStat=row.Stats.Count==0;
            var main=fixedStat?Fixed(Rule(e),e.Level).FirstOrDefault():row.Stats[0];
            panel.Text(b+"Main/Title",fixedStat?"固定属性":"主属性");panel.Text(b+"Main/Note",SlotName(e));
            panel.Image(b+"Primary/Icon",main?.Stat switch{"life"=>"Glyph0","attack"=>"Glyph1","speed"=>"Glyph4",_=>"Mark1"});
            panel.Text(b+"Primary/Name",main==null?"属性暂不可用":StatName(main.Stat));
            panel.Text(b+"Primary/Amount",main==null?"":Amount(main));
            int count=Math.Max(0,row.Stats.Count-1);
            panel.Visible(b+"Sub",!fixedStat);panel.Text(b+"Sub/Note",count+" 条");
            for(int i=0;i<4;i++)
            {
                string path=b+"Stat"+i;
                panel.Visible(path,!fixedStat&&i<Math.Max(1,count));
                var stat=row.Stats.ElementAtOrDefault(i+1);
                panel.Text(path+"/Name",stat==null?"暂无副属性":StatName(stat.Stat));panel.Text(path+"/Amount",stat==null?"":Amount(stat));
            }
            int y=fixedStat?136:count>2?300:246;
            FitList(info,RelicEffects(row,b+"Effects/",y),580,e.Id);
            int? cost=row.NextUpgradeCost;
            panel.Text(info+"Actions/Cost",!valid?"装备资料暂缺":cost.HasValue?"消耗 "+cost+" 精粹":"强化已达上限");
            ActionButton(info+"Actions/Enhance","Enhance",!valid?"不可强化":cost==null?"已满级":essence<cost?"精粹不足":"强化至 +"+(e.Level+1),
                ()=>Confirm("强化圣遗物",label+" → +"+(e.Level+1)+"\n"+(owner==null?"未穿戴":"穿戴者　"+NameOf(owner))+
                    "\n\n消耗 "+cost+" 精粹，剩余 "+(essence-cost)+"。","确认强化",
                    ()=>Save(()=>dev.Enhance(Collection,e.Id,e.Revision,op),"强化已完成。")),batch==0&&valid&&cost<=essence);
        }
        private int RelicEffects(StoredEquipment row,string root,int y)
        {
            var e=row.Equipment;string set=SetId(e);
            int parts=e.EquippedBy==null?0:inventory!.Items.Count(x=>x.Equipment.EquippedBy==e.EquippedBy&&SetId(x.Equipment)==set);
            panel.Rect(root.TrimEnd('/'),y:y);
            panel.Text(root+"Heading/Note",parts==0?"未穿戴":"已穿戴 "+parts+" 件");
            panel.Text(root+"Set/Name",SetName(set));
            var bonuses=SetBonuses(set);
            int bottom=54;
            for(int i=0;i<2;i++)
            {
                string key=root+"Set/Threshold"+i,tip=root+"Set/Bonus"+i;
                panel.Visible(key,i<bonuses.Count);panel.Visible(tip,i<bonuses.Count);if(i>=bonuses.Count)continue;
                var (required,description)=bonuses[i];string tint=parts>=required?Green:Muted;
                string text=SpiritPanelText.Description(description).Replace("Buff","状态").Replace("。","。\n").TrimEnd();
                int h=Lines(text,20)*32+12;
                panel.Rect(key,y:bottom);panel.Text(key,required+" 件",tint);
                panel.Rect(tip,y:bottom,height:h);panel.Text(tip,text,tint);bottom+=h+6;
            }
            panel.Rect(root+"Set",height:bottom+10);panel.Rect(root+"Presets",y:bottom+76);
            string kit=row.Presets.Count>0?string.Join("、",row.Presets):"未加入预设";
            int height=32*Lines(kit,26)+12;
            panel.Rect(root+"Saved",y:bottom+123,height:height);panel.Text(root+"Saved",kit);
            return y+bottom+133+height;
        }
    }
}
