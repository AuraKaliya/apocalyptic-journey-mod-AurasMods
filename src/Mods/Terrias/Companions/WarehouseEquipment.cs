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
        private void Wearers(CompanionEquipment? item)
        {
            var options=records.Keys.OrderBy(id=>DisplayName(records[id])=="未命名精灵").ThenBy(NameOf).Select(id=>new Option(NameOf(id)+"\nLv. "+records[id].Level+"　"+records[id].Rank+" 星",
                item?.EquippedBy==id?null:()=>{if(item==null)ApplyKit(id);else Transfer(item,id,false);},item?.EquippedBy==id,id)).ToArray();
            Pick("选择穿戴者",options,text:item==null?"装备预设　"+preset:LabelOf(item));
        }
        private string ChangesText(CompanionLoadout before,CompanionLoadout after)
        {
            var values=EquipmentBook.Compare(before,after).Append((Label:"开场超凡",Before:Opening(before),After:Opening(after)))
                .Where(x=>x.Before!=x.After).Select(x=>x.Label+" "+Diff(x.Before,x.After)).ToList();
            foreach(string id in before.WornInstances.Concat(after.WornInstances).Select(SetId).Distinct())
            {
                int a=before.WornInstances.Count(e=>SetId(e)==id),b=after.WornInstances.Count(e=>SetId(e)==id);
                foreach(var tier in SetBonuses(id).Where(t=>(a>=t.Required)!=(b>=t.Required)))
                    values.Add("\n"+(a>b?"失去":"激活")+"　"+SetName(id)+" · "+tier.Required+" 件　"+SpiritPanelText.Description(tier.Description));
            }
            return values.Count==0?"出战属性和套装效果保持不变":string.Join("　",values).Trim();
        }
        private void Transfer(CompanionEquipment item,string target,bool remove,bool swap=false)
        {
            var move=Read(remove?Changes.PreviewRemoval(Collection,Deployment,target,item.Id):Changes.PreviewEquipment(Collection,Deployment,target,item.Id,swap));
            if(!move.Revision.Equals(inventory!.Revision))throw new InvalidOperationException("仓库已变化，请重新选择穿戴者。");
            string? old=move.Before.Equipment.GetValueOrDefault(move.Slot);
            string op=Intent(),name=remove?"卸下":swap?"互换":move.SourceBefore==null?"穿戴":"转移";
            string note=LabelOf(item)+"\n\n"+MemberLine(target)+"\n"+ChangesText(move.Before,move.After);
            if(move.SourceBefore is {} from)note+="\n\n原穿戴者　"+MemberLine(from.Individual)+"\n"+ChangesText(from,move.SourceAfter!);
            string change=old==null?"":LabelOf(inventory.Items.Single(i=>i.Equipment.Id==old).Equipment)+
                (swap?" 将交给 "+NameOf(move.SourceBefore!.Individual)+"。":" 将卸下并返还仓库。");
            Pick(name+"预览",text:note,result:change+"确认后下次出战生效。",
                back:remove?null:()=>Wearers(item),
                extra:move.SourceBefore!=null&&old!=null?new Option(swap?"仅转移":"改为互换",()=>Transfer(item,target,false,!swap)):null,
                confirm:new Option("确认"+name,()=>Save(()=>Changes.AcceptEquipment(move,op),"已"+name+"，下次出战生效。")));
        }
        private string KitText(IEnumerable<string> ids)
        {
            var equipped=inventory!.Items.Select(i=>i.Equipment).Where(e=>ids.Contains(e.Id)).ToArray();
            return string.Join("\n",SpiritArchive.Parts.Select((part,i)=>{
                var row=equipped.FirstOrDefault(e=>PartOf(e)==i);
                return part+"　"+(row==null?"空位":LabelOf(row)+(row.EquippedBy==null?"":"　"+NameOf(row.EquippedBy)));
            }));
        }
        private void Presets()
        {
            var kits=inventory!.Presets;
            var list=kits.Keys.OrderBy(x=>x).ToArray();
            if(!kits.ContainsKey(preset))preset=list.FirstOrDefault()??"";
            bool known=kits.TryGetValue(preset,out var ids);
            void Edit(bool create)
            {
                marked.Clear();batch=2;dialog=null;
                input=create?"":preset;
                if(!create)marked.UnionWith(ids!);
            }
            Pick("装备预设",list.Select(s=>new Option(s,()=>{preset=s;Presets();},s==preset)).ToArray(),
                text:known?"选择一套装备查看五个部位。":"暂无预设。选取装备后可保存为常用搭配。",
                result:known?KitText(ids!):"",extra:new Option("新建预设",inventory.Items.Count>0?()=>Edit(true):null),
                second:known?new Option("编辑预设",()=>Edit(false)):null,
                confirm:known&&records.Count>0?new Option("应用预设",()=>Wearers(null)):null);
        }
        private void ApplyKit(string id)
        {
            if(gear is not IEquipmentPresetPreviewApi comparison)throw new InvalidOperationException("当前版本无法预览装备预设。");
            var revision=inventory!.Revision;
            var test=comparison.PreviewPreset(Collection,Deployment,id,preset,revision);
            if(!test.IsSuccess){Pick("暂时无法应用",text:test.Error.Message,back:()=>Wearers(null));return;}
            var before=Read(dev.PreviewLoadout(Collection,id,Deployment));
            string op=Intent();
            Confirm("应用装备预设",NameOf(id)+" 将穿戴「"+preset+"」。未包含的部位会卸下。\n\n"+KitText(inventory.Presets[preset])+
                "\n\n"+ChangesText(before,test.Value),"确认应用",
                ()=>Save(()=>gear.ApplyPreset(Collection,preset,id,revision,op),"预设已应用。"),()=>Wearers(null));
        }
        private void ReviewBatch()
        {
            var vault=inventory!;var ids=marked.OrderBy(i=>i,StringComparer.Ordinal).ToArray();
            string op=Intent();
            if(batch==2)
            {
                string kit=KitText(ids);
                void Edit()
                {
                    string name=input.Trim();bool known=vault.Presets.ContainsKey(name);
                    Pick("保存装备预设",text:kit,editName:true,
                        extra:known?new Option("删除预设",()=>Confirm("删除预设","删除「"+name+"」会解除对这些装备的预设保护。","确认删除",
                            ()=>Save(()=>gear.SavePreset(Collection,name,vault.Revision,Array.Empty<string>(),op),"预设已删除。"),Edit,true)):null,
                        confirm:new Option(known?"覆盖预设":"保存预设",name.Length==0?null:()=>Confirm(known?"覆盖预设":"保存预设",name+"　"+ids.Length+" 件\n"+kit,"确认保存",()=>{
                            Save(()=>gear.SavePreset(Collection,name,vault.Revision,ids,op),"装备预设已保存。");preset=name;
                        },Edit,known)),editChanged:v=>{input=v;Edit();});
                }
                Edit();return;
            }
            var breakdown=Read(gear.PreviewDismantle(Collection,ids));
            var items=vault.Items.ToDictionary(i=>i.Equipment.Id,i=>i.Equipment);
            string lines=string.Join("\n",breakdown.Lines.Select(line=>
                LabelOf(items[line.EquipmentId])+"　"+(line.BlockedReason??"精粹 +"+line.Amount)));
            if(!breakdown.CanDismantle)
            {
                Pick("有受保护的装备",text:lines,result:"整批保留。请取消选择受保护的装备后再试。");return;
            }
            Pick("确认分解",text:lines,result:"将永久移除以上 "+ids.Length+" 件圣遗物，返还 "+breakdown.Lines.Sum(l=>l.Amount)+" 精粹。",
                danger:true,confirm:new Option("确认分解",()=>Save(()=>gear.Dismantle(breakdown,op),"分解已完成，精粹已入库。")));
        }
    }
}
