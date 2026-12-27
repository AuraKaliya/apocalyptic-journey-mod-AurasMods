using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;

namespace Terrias.Companions;

internal static partial class SpiritProgression
{
    private sealed partial class SpiritSchool
    {
        private CompanionRule? Rule(CompanionEquipment item)=>rules!.GetValueOrDefault(item.Rule);
        private string ItemName(CompanionEquipment item)=>wishes.Piece(item.Rule)?.Name??Rule(item)?.Name??"资料不可用";
        private string SetId(CompanionEquipment item)=>wishes.Piece(item.Rule)?.Set??Rule(item)?.Set??"";
        private string SetName(string id)=>id=="Terrias/Tenacity"?"千岩牢固":wishes.SetName(id);
        private List<(int Required,string Description)> SetBonuses(string id)
        {
            var tiers=wishes.Table.Thresholds.Where(s=>s.Set==id).Select(s=>(s.Required,s.Description)).OrderBy(t=>t.Required).ToList();
            if(id=="Terrias/Tenacity"&&rules!.TryGetValue("Terrias/TenacityPair",out var pair))
                tiers.Add((pair.Pieces,SpiritArchive.FixedStats(pair,1)));
            return tiers;
        }
        private static int Opening(CompanionLoadout v)=>v.EquipmentStats?.OpeningStatuses.GetValueOrDefault("buff_extraordinary")??0;
        private string? PieceIcon(CompanionEquipment item)
        {
            var piece=wishes.Piece(item.Rule);
            if(piece==null&&Rule(item) is {ExistingOnly:true,Set:"Terrias/Tenacity"} legacy)
                piece=wishes.Table.Pieces.FirstOrDefault(p=>p.Set=="terrias.artifact.set.tenacity-of-the-millelith"&&p.Slot==legacy.Slot);
            return piece?.IconPath;
        }
        private void Art(string path,CompanionEquipment? item)
        {
            string? icon=item==null?null:PieceIcon(item);
            if(!string.IsNullOrEmpty(icon))panel.Resource(path,icon!);
            else panel.Image(path,item==null?"":"Glyph7");
        }

        private void Equipment(CompanionLoadout current,CompanionLoadout basis)
        {
            var items=inventory!.Items.ToDictionary(x=>x.Equipment.Id,StringComparer.Ordinal);
            StoredEquipment? Worn(int index)=>current.Equipment.TryGetValue(SpiritArchive.Slots[index],out var id)?items.GetValueOrDefault(id):null;
            for(int i=0;i<5;i++)
            {
                int j=i;
                string key="Slot"+i,path=Ring+key;
                var piece=Worn(i);
                panel.Image(path,"Medallion","FFFFFF");
                panel.Image(path+"/Selected","Ring");
                panel.Visible(path+"/Selected",i==slot);
                panel.Visible(path+"/Empty",piece==null);
                panel.Tint(path+"/Tag",i==slot?"855538":"19162F");
                Art(path+"/Art",piece?.Equipment);
                Button(path,"Gear"+i,SpiritArchive.Parts[i],()=>{slot=j;Switch(current.Individual,2);});
            }
            var worn=Worn(slot);
            var pending=quote;
            bool comparing=pending!=null,remove=pending?.Removal==true;
            void Preview(StoredEquipment row,bool takeOff,string source)
            {
                if(!takeOff&&quote is {Removal:false} selectedItem&&selectedItem.Item==row.Equipment.Id){Back();return;}
                var read=Read(takeOff?Changes.PreviewRemoval(Collection,Deployment,current.Individual,row.Equipment.Id):
                    Changes.PreviewEquipment(Collection,Deployment,current.Individual,row.Equipment.Id));
                if(!read.Revision.Equals(roster!.Revision)||read.Before.Fingerprint!=current.Fingerprint||
                   read.Slot!=SpiritArchive.Slots[slot]||read.SourceBefore!=null)
                    throw new InvalidOperationException("穿戴者或装备已改变，请重新比较。");
                Cancel();quote=read;returnPath=source;
            }
            var proposed=pending==null||remove?null:items[pending.Item];
            var oldBox=head+"Gear0";
            panel.Rect(oldBox,width:comparing?292:614);
            panel.Rect(oldBox+"/Primary",comparing?98:302,comparing?83:44,comparing?190:185,comparing?28:37);
            panel.Visible(head+"Gear1",comparing);
            panel.Visible(head+"Arrow",comparing);
            panel.Visible(head+"Remove",!comparing&&worn!=null);
            if(!comparing&&worn!=null)Button(head+"Remove","Remove","卸下",()=>Preview(worn,true,head+"Remove"));
            int rows=1;
            for(int i=0;i<(comparing?2:1);i++)
            {
                var entry=i==0?worn:proposed;
                var item=entry?.Equipment;
                string path=head+"Gear"+i+"/";
                Choose(head+"Gear"+i,i==1);
                panel.Text(path+"Caption",(i==0?"当前":remove?"卸下":"候选")+" · "+SpiritArchive.Parts[slot]);
                panel.Text(path+"Name",item!=null?ItemName(item):i==0?"未穿戴":"卸下后留空");
                panel.Text(path+"Set",item!=null?SetName(SetId(item)):i==0?"点选装备格预览":"装备仍会保留");
                panel.Text(path+"Grade",entry==null?"":new string('★',Math.Clamp(entry.Grade,0,5))+"  +"+item!.Level);
                Art(path+"Art",item);
                string primary="";
                if(item!=null)
                {
                    var main=entry!.Stats.FirstOrDefault();
                    primary=main!=null?StatName(main.Stat)+" "+Amount(main):Rule(item) is {} r?SpiritArchive.FixedStats(r,item.Level):"资料暂缺";
                }
                panel.Text(path+"Primary",primary.Length==0||comparing?primary:"主属性 "+primary);
                rows=Math.Max(rows,Rolls(i,entry,comparing));
            }
            panel.Visible(body+"Rolls/Group1",comparing);

            var candidates=items.Values.Where(row=>row.UnavailableReason==null&&row.Equipment.EquippedBy==null&&
                Rule(row.Equipment)?.Slot==SpiritArchive.Slots[slot]).OrderByDescending(row=>row.Grade)
                .ThenByDescending(row=>row.Equipment.Level).ThenBy(row=>row.Equipment.Id,StringComparer.Ordinal).ToArray();
            int last=Math.Max(0,(candidates.Length-1)/12);
            page=Math.Min(page,last);
            var list=candidates.Skip(page*12).Take(12).ToArray();
            panel.Text(body+"Heading/Note",candidates.Length+" 件");
            panel.Text(body+"Page/Text",(page+1)+" / "+(last+1));
            foreach(string name in new[]{"Previous","Next","Page"})panel.Visible(body+name,last>0);
            if(last>0)
            {
                Button(body+"Previous","Previous","上一页",()=>{page--;Cancel();},page>0);
                Button(body+"Next","Next","下一页",()=>{page++;Cancel();},page<last);
                panel.Tint(body+"Previous/Arrow",page>0?"FFFFFF":"FFFFFF66");
                panel.Tint(body+"Next/Arrow",page<last?"FFFFFF":"FFFFFF66");
            }
            panel.Visible(body+"Empty",list.Length==0);
            for(int i=0;i<12;i++)
            {
                string key="Item"+i,path=body+key;
                panel.Visible(path,i<list.Length);
                if(i>=list.Length)continue;
                var row=list[i];var item=row.Equipment;
                bool active=proposed==row;
                Choose(path,active,active?"FFFFFF":row.Grade switch{3=>"FFD6A2",2=>"E4C0FF",_=>"A7D9FF"});
                panel.Visible(path+"/Mark",active);
                panel.Text(path+"/Grade",new string('★',Math.Clamp(row.Grade,0,5)));
                panel.Text(path+"/Level/Text","+"+item.Level);
                Art(path+"/Icon",item);
                Button(path,key,ItemName(item),()=>Preview(row,false,path));
            }
            int top=list.Length>6?242:143;
            panel.Rect(body+"Rolls",y:top);
            Report(pending?.Before??basis,pending?.After??current,top+54+38*rows);
            if(pending==null)return;
            string label=remove?"确认卸下":worn==null?"确认穿戴":"确认更换";
            panel.Text(actions+"Note","下次出战生效");
            panel.Text(actions+"Apply/Label",label);
            string op=Intent();
            Button(actions+"Apply","Apply",label,()=>{
                Commit(()=>Changes.AcceptEquipment(pending,op),remove?"已卸下，装备已返还。":"穿戴已保存，下次出战生效。");
                page=0;returnPath=Ring+"Slot"+slot;
            });
        }
        private int Rolls(int column,StoredEquipment? entry,bool comparing)
        {
            string group=body+"Rolls/Group"+column+"/";
            var stats=entry?.Stats.Skip(1).ToArray()??Array.Empty<EquipmentStatRoll>();
            panel.Text(group+"Heading/Title",column==0?comparing?"当前副属性":"副属性":entry==null?"卸下后":"候选副属性");
            panel.Text(group+"Heading/Note",stats.Length+" 条");panel.Rect(group+"Heading/Rule",width:30);
            for(int i=0;i<Math.Max(4,stats.Length);i++)
            {
                string path=group+"Roll"+i;
                int x=comparing?0:i%2*301,y=45+38*(comparing?i:i/2);
                if(i>=4)panel.Repeat(path,group+"Roll0",x,y);
                panel.Visible(path,i<Math.Max(1,stats.Length));
                panel.Rect(path,x,y);
                if(i>=stats.Length)
                {
                    panel.Text(path+"/Key",entry==null?"未穿戴":Rule(entry.Equipment)?.ExistingOnly==true?"仅固定属性":"暂无副属性");panel.Text(path+"/Value","");
                    continue;
                }
                var roll=stats[i];
                var total=stats.Where(r=>r.Stat==roll.Stat).Sum(r=>r.Amount);
                bool first=total>roll.Amount&&!stats.Take(i).Any(r=>r.Stat==roll.Stat);
                panel.Text(path+"/Key",StatName(roll.Stat)+(first?" · 合计 "+Signed(total):""));
                panel.Text(path+"/Value",Amount(roll));
            }
            return comparing?stats.Length:(stats.Length+1)/2;
        }
        private void Report(CompanionLoadout before,CompanionLoadout after,int top)
        {
            string report=body+"Report";
            panel.Rect(report,y:top);
            panel.Text(report+"/Heading/Title",quote==null?"装备总加成":quote.Removal?"卸下预览":"穿戴预览");
            int cells=0;
            void Stat(string key,int a,int b)
            {
                if(a==b)return;
                string path=report+"/Stat"+cells++;
                panel.Text(path+"/Key",key);
                panel.Text(path+"/Change",quote==null?Signed(b-a):a+" → "+b,a>b?Red:Green);
            }
            foreach(var (label,a,b) in SpiritArchive.Compare(before,after))Stat(label=="能量"?"意图能量":label,a,b);
            Stat("开场超凡",Opening(before),Opening(after));
            for(int i=0;i<10;i++)panel.Visible(report+"/Stat"+i,i<cells);
            panel.Text(report+"/Heading/Note",cells==0?"出战数值保持不变":quote==null?"含已生效的套装":"下次出战生效");
            string sets=report+"/Sets";
            int start=50+(cells+1)/2*54;
            panel.Rect(sets,y:start);
            int index=0,y=50;
            void Row(string id,string title,string note,string tone)
            {
                string key="Set"+index++,path=sets+"/"+key;
                int height=Math.Max(48,Lines(note,27)*26+8);
                panel.Visible(path,true);panel.Rect(path,y:y,height:height+46);
                panel.Text(path+"/Name",title,tone);
                panel.Text(path+"/Description",note.Replace("Buff","状态"));
                panel.Rect(path+"/Description",height:height);
                y+=height+51;
                if(quote==null)Button(path,key,title,()=>{expanded=expanded==id?"":id;returnPath=path;});
            }
            int Count(CompanionLoadout view,string id)=>view.WornInstances.Count(i=>SetId(i)==id);
            foreach(string id in before.WornInstances.Concat(after.WornInstances).Select(SetId).Where(s=>s.Length!=0).Distinct())
            {
                int a=Count(before,id),b=Count(after,id);
                var tiers=SetBonuses(id);
                if(tiers.Count==0)continue;
                if(quote==null)
                {
                    var active=tiers.LastOrDefault(t=>b>=t.Required);
                    var chosen=active.Required>0?active:tiers[0];
                    string Text((int Required,string Description) t)=>t.Required+" 件　"+t.Description;
                    Row(id,SetName(id)+"　"+b+" 件　"+(expanded==id?"收起":"详情"),
                        expanded==id?string.Join("\n",tiers.Select(Text)):Text(chosen),active.Required>0?Green:Muted);
                }
                else foreach(var t in tiers.Where(t=>(a>=t.Required)!=(b>=t.Required)))
                    Row(id,(a>b?"失去　":"激活　")+SetName(id)+" · "+t.Required+" 件",t.Description,a>b?Red:Green);
            }
            for(int n=index;n<5;n++)panel.Visible(sets+"/Set"+n,false);
            panel.Text(sets+"/Heading/Note",index==0?Comparing?"套装效果保持不变":"尚未组成套装":Comparing?"变化 "+index+" 项":"点选查看完整效果");
            Scroll(Comparing?"查看穿戴变化":"查看套装与加成",top,top+start+y+4,Comparing?"preview":"gear");
        }
    }
}
