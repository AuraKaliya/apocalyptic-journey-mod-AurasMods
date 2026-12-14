using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Terrias.Presentation;
using static Terrias.Presentation.BookActions;

namespace Terrias.Companions;

internal sealed partial class EquipmentBook
{
    private void Wish()
    {
        var api=wishes.Api;string catalog=wishes.Table.Id;
        string message="";string[] received=Array.Empty<string>();
        string uncertain="";
        void Result(string intent,Result<EquipmentDrawReceipt> read)
        {
            if(!read.IsSuccess)
            {
                var receipt=api.GetReceipt(Collection,intent);
                if(receipt.IsSuccess&&receipt.Value.State!="Prepared")read=receipt;
                else if(!receipt.IsSuccess&&receipt.Error.Code==CoreErrorCode.SourceUnavailable)uncertain="";
            }
            if(!read.IsSuccess)message=read.Error.Message+(uncertain.Length==0?"":"　请先核对上次祈愿的结果。");
            else
            {
                uncertain="";var r=read.Value;
                message=r.State=="Complete"?"已入仓 "+r.ItemIds.Count+" 件　真理 "+r.TruthBefore+" → "+r.TruthAfter:r.Message;
                if(r.State=="Complete")received=r.ItemIds.ToArray();
            }
            nav.Back();
        }
        nav.Sheet(()=>{
            var state=Read(wishes.State());var s=new ArchiveSheet("圣遗物祈愿","定轨、确认与实物结果");
            s.Right.Text("仓库 "+state.Stored+" / "+state.Capacity+"　保底进度：距上次三星已 "+state.RarityPity+" 抽");
            s.Right.Text(state.TargetGuaranteed?"定轨状态：已触发必中，下一次三星命中定轨":"定轨状态：当前定轨 "+wishes.SetName(state.Target));
            if(state.LastCompleted is string last&&received.Length==0)
            {
                var recent=api.GetReceipt(Collection,last);
                if(recent.IsSuccess)received=recent.Value.ItemIds.ToArray();
                else s.Right.Text("上笔祈愿回执暂不可读。"+recent.Error.Message);
            }
            if(uncertain.Length!=0&&state.Pending==null)
            {
                s.Right.Text("上一笔祈愿结果待确认，请先重试核对原单（不重复扣费）。");
                s.Right.Button("重试核对原祈愿（不重复扣费）",()=>nav.Confirm("核对原单","仅查询原祈愿回执并补发结果，不会再次扣除真理。",()=>Result(uncertain,api.GetReceipt(Collection,uncertain))));
            }
            else if(state.Pending is string pending&&pending.Length>0)
            {
                s.Right.Text("存在未完成祈愿，请先继续原祈愿（不重复扣费）。");
                s.Right.Button("继续原祈愿（不重复扣费）",()=>nav.Confirm("继续原祈愿","核对原付款与已签发装备并入仓，不会再次扣除真理。",()=>Result(pending,api.Recover(Collection,pending))));
            }
            else
            {
                foreach(var pool in wishes.Table.Pools)
                {
                    s.Left.Text(pool.Name);
                    foreach(var set in pool.Sets)
                    {
                        bool active=pool.Id==state.Pool&&set.Key==state.Target;
                        if(active)s.Right.Text("已定轨　"+pool.Name+" · "+set.Value);
                        s.Left.Choice(active,set.Value,()=>{
                            if(active)return;
                            string token=Intent();
                            nav.Confirm("更改定轨",pool.Name+"　"+set.Value+"\n保底与定轨记录按原祈愿规则更新。",()=>{
                                var changed=api.SelectTarget(catalog,pool.Id,set.Key,state.Revision,token);
                                message=changed.IsSuccess?"定轨已更新。":changed.Error.Message;nav.Back();
                            });
                        });
                    }
                }
                string op=Intent();
                string cost="消耗 "+state.Cost+" 真理，祈愿 "+state.Count+" 次";
                s.Right.Primary((state.LastCompleted==null?"祈愿　":"再次祈愿　")+cost,()=>nav.Confirm("确认祈愿",
                    cost+"\n当前定轨　"+wishes.SetName(state.Target)+"\n确认后将扣除真理。上次祈愿还没到账时，请先核对结果。",()=>{
                    uncertain=op;Result(op,api.Draw(catalog,state.Revision,op));
                }));
            }
            if(message.Length!=0)s.Right.Text(message);
            if(received.Length>0)
            {
                s.Right.Text("祈愿实物结果（共 "+received.Length+" 件）");
                var vault=Vault();var rules=Rules();
                var dup=DuplicateOrder(vault.Items,rules);var peopleNames=SpiritLabels(People());
                var live=vault.Items.ToDictionary(x=>x.Equipment.Id);
                foreach(string id in received)
                {
                    if(live.TryGetValue(id,out var item))
                    {
                        string title=Name(item.Equipment,rules)+(dup.TryGetValue(id,out int n)?" #"+n:"");
                        Describe(s.Right,item,rules,dup,peopleNames);
                        s.Right.Button("详情与管理　"+title,()=>Detail(id,""));
                        s.Right.Button((item.Locked?"解除锁定　":"锁定　")+title,()=>Lock(id,item.Locked));
                    }
                    else s.Right.Text("该件已不在当前仓库中。");
                }
            }
            return s;
        });
    }
    private void SelectItems(string title,EquipmentInventory vault,HashSet<string> selected,Action<ArchiveColumn> actions)
    {
        int page=0;string query="";
        var rules=Rules();var dup=DuplicateOrder(vault.Items,rules);var peopleNames=SpiritLabels(People());
        var items=vault.Items.ToDictionary(x=>x.Equipment.Id);
        nav.Sheet(()=>{
            var s=new ArchiveSheet(title,"已选 "+selected.Count+" 件");
            s.Left.Input(query,v=>query=v);s.Left.Button("按名称、部位或穿戴者检索",()=>{page=0;nav.Refresh();});
            string needle=query.Trim();
            var found=vault.Items.Where(x=>SpiritArchive.Match(FormatItem(x,rules,dup,peopleNames),needle)||
                SpiritArchive.Match(SetTitle(x.Equipment,rules),needle)).ToArray();
            Pages(s.Left,found,ref page,n=>{page=n;nav.Refresh();},item=>{
                string id=item.Equipment.Id;
                s.Left.Choice(selected.Contains(id),FormatItem(item,rules,dup,peopleNames),()=>{if(!selected.Add(id))selected.Remove(id);nav.Refresh();});
                if(item.Locked||item.Equipment.EquippedBy!=null||item.Presets.Count>0||item.UnavailableReason!=null)
                    s.Left.Text((item.Locked?"锁定　":"")+(item.Equipment.EquippedBy!=null?"已穿戴　":"")+
                        (item.Presets.Count>0?"预设保护　":"")+item.UnavailableReason);
            });
            actions(s.Right);
            if(selected.Count>0)s.Right.Button("清空选择",()=>{selected.Clear();nav.Refresh();});
            foreach(string id in selected.Take(24))if(items.TryGetValue(id,out var item))s.Right.Text(FormatItem(item,rules,dup,peopleNames));
            if(selected.Count>24)s.Right.Text("其余 "+(selected.Count-24)+" 件在列表中标记。");
            return s;
        });
    }
    private void Dismantle(string? first)
    {
        var vault=Vault();var selected=new HashSet<string>(StringComparer.Ordinal);
        if(first!=null&&vault.Items.Any(x=>x.Equipment.Id==first))selected.Add(first);
        SelectItems("批量分解",vault,selected,column=>{
            if(selected.Count==0)return;
            column.Button("查看分解明细",()=>{
                var batch=Read(gear.PreviewDismantle(Collection,selected.OrderBy(x=>x,StringComparer.Ordinal).ToArray()));
                if(batch.Revision.Value!=vault.Revision.Value){nav.ReturnToPage();nav.Message("仓库已改变，请重新选择。");return;}
                var rules=Rules();var dup=DuplicateOrder(vault.Items,rules);var peopleNames=SpiritLabels(People());
                var names=vault.Items.ToDictionary(x=>x.Equipment.Id,x=>FormatItem(x,rules,dup,peopleNames));string op=Intent();
                nav.Sheet(()=>{
                    var s=new ArchiveSheet("分解明细","预计返还");
                    foreach(var line in batch.Lines)s.Left.Text(names.GetValueOrDefault(line.EquipmentId,"圣遗物")+"　"+(line.BlockedReason??(line.Amount+" "+Cost(line.Material))));
                    if(!batch.CanDismantle){s.Right.Text("有受保护或不可分解的装备。返回调整选择，本次尚未消耗。");return s;}
                    string summary=string.Join("\n",batch.Lines.GroupBy(x=>x.Material).Select(g=>Cost(g.Key)+"　+"+g.Sum(x=>x.Amount)));
                    s.Right.Text(summary);
                    s.Right.Danger("分解所选",()=>nav.Confirm("分解","永久移除 "+batch.Lines.Count+" 件装备。\n"+summary,()=>
                        nav.Finish(gear.Dismantle(batch,op),"已分解。"+summary)));
                    return s;
                });
            });
        });
    }
    private void Presets(string target)
    {
        var vault=Vault();var items=vault.Items.ToDictionary(x=>x.Equipment.Id);
        var people=People();var peopleNames=SpiritLabels(people);
        var rules=Rules();var dup=DuplicateOrder(vault.Items,rules);
        string selected=vault.Presets.Keys.FirstOrDefault()??"";
        void DescribeFiveSlots(ArchiveColumn column,IEnumerable<string> ids)
        {
            var resolved=new List<StoredEquipment>();int missing=0;
            foreach(string id in ids)if(items.TryGetValue(id,out var item))resolved.Add(item);else missing++;
            for(int i=0;i<SpiritArchive.Slots.Length;i++)
            {
                string slotKey=SpiritArchive.Slots[i];string part=SpiritArchive.Parts[i];
                var matches=resolved.Where(x=>SlotKey(x.Equipment,rules)==slotKey).ToArray();
                if(matches.Length==0){column.Text(part+"位：空槽");continue;}
                foreach(var item in matches){column.Text(part+"位：");Describe(column,item,rules,dup,peopleNames);}
                if(matches.Length>1)column.Text("提示："+part+"位当前选中 "+matches.Length+" 件，每个部位至多一件。");
            }
            if(missing>0)column.Text("另有 "+missing+" 件来源不可用。");
        }
        string PresetSets(IEnumerable<string> ids)
        {
            var names=new List<string>();
            var resolved=ids.Select(id=>items.GetValueOrDefault(id)).Where(x=>x!=null).Select(x=>x!).ToArray();
            foreach(var group in resolved.Select(x=>wishes.Piece(x.Equipment.Rule)?.Set).Where(x=>x!=null).GroupBy(x=>x))
                foreach(var t in wishes.Table.Thresholds.Where(t=>t.Set==group.Key&&t.Required<=group.Count()))
                    names.Add(wishes.SetName(t.Set)+" "+t.Required+" 件　"+t.Description);
            return names.Count==0?"无":string.Join("\n",names);
        }
        void Edit(string name,IEnumerable<string> ids)
        {
            var draft=new HashSet<string>(ids,StringComparer.Ordinal);string input=name;
            SelectItems("编辑五槽装备预设",vault,draft,column=>{
                column.Text("预设名称（五槽，每个部位至多一件）");
                column.Input(input,v=>input=v);
                column.Primary("保存预设",()=>{
                    var label=input.Trim();if(label.Length==0||draft.Count==0){nav.Message("请输入名称并选择装备。");return;}
                    string op=Intent();var chosen=draft.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
                    nav.Confirm(vault.Presets.ContainsKey(label)?"覆盖预设":"保存预设",label+"　"+chosen.Length+" 件",()=>
                        nav.Finish(gear.SavePreset(Collection,label,vault.Revision,chosen,op),"预设已保存。"));
                });
                DescribeFiveSlots(column,draft);
            });
        }
        void Apply(string name,CapturedIndividual who)
        {
            string op=Intent();
            string whoLabel=peopleNames.GetValueOrDefault(who.Id,SpiritRawName(who));
            var slotLines=new List<string>();
            var presetItems=vault.Presets[name];
            for(int i=0;i<SpiritArchive.Slots.Length;i++)
            {
                string slotKey=SpiritArchive.Slots[i];string part=SpiritArchive.Parts[i];
                var match=presetItems.Select(k=>items.GetValueOrDefault(k)).FirstOrDefault(x=>x!=null&&SlotKey(x.Equipment,rules)==slotKey);
                if(match==null){slotLines.Add(part+"位：空槽（原有装备将卸下）");continue;}
                string extra=match.Equipment.EquippedBy is {Length:>0} ownerId&&ownerId!=who.Id
                    ?"（当前由 "+peopleNames.GetValueOrDefault(ownerId,"其他精灵")+" 穿戴，须先独立转移）":"";
                slotLines.Add(part+"位："+FormatItem(match,rules,dup,peopleNames)+extra);
            }
            nav.Confirm("应用预设",whoLabel+" 将穿戴「"+name+"」。未包含的部位会卸下。已被其他精灵穿戴的装备须先独立转移。\n"+string.Join("\n",slotLines),
                ()=>nav.Finish(gear.ApplyPreset(Collection,name,who.Id,vault.Revision,op),"预设已应用。",true));
        }
        nav.Sheet(()=>{
            var s=new ArchiveSheet("装备预设（五槽）","预设实物与详情");
            s.Left.Button("新建预设",()=>Edit("",Array.Empty<string>()));
            if(target.Length!=0&&people.FirstOrDefault(x=>x.Id==target) is {} current)
                s.Left.Button("保存当前穿戴",()=>Edit("",current.Equipment.Values));
            foreach(var key in vault.Presets.Keys)s.Left.Choice(key==selected,key,()=>{selected=key;nav.Refresh();});
            if(!vault.Presets.TryGetValue(selected,out var ids))return s;
            string name=selected;s.Right.Text("预设名称　"+name);
            DescribeFiveSlots(s.Right,ids);
            s.Right.Text("预计套装效果\n"+PresetSets(ids));
            s.Right.Button("编辑预设",()=>Edit(name,ids));
            s.Right.Danger("删除预设",()=>{
                string op=Intent();nav.Confirm("删除预设",name+" 将解除对这些装备的预设保护。",()=>
                    nav.Finish(gear.SavePreset(Collection,name,vault.Revision,Array.Empty<string>(),op),"已删除预设。"));
            });
            if(target.Length!=0)s.Right.Button("为当前精灵应用",()=>Apply(name,PersonById(target)));
            else s.Right.Button("选择穿戴者",()=>{
                int page=0;nav.Sheet(()=>{
                    var pick=new ArchiveSheet("选择精灵",name);
                    Pages(pick.Left,people,ref page,n=>{page=n;nav.Refresh();},x=>pick.Left.Button(peopleNames.GetValueOrDefault(x.Id,SpiritRawName(x)),()=>Apply(name,x)));
                    return pick;
                });
            });
            return s;
        });
    }

    internal void Browse(string target,string? slot=null)
    {
        var rules=Rules();
        int page=0;string query="";
        nav.Sheet(()=>{
            var vault=Vault();var people=People();
            var person=target.Length==0?null:people.FirstOrDefault(x=>x.Id==target)
                ??throw new InvalidOperationException("原精灵已不在收藏中。");
            var peopleNames=SpiritLabels(people);var dup=DuplicateOrder(vault.Items,rules);
            var s=new ArchiveSheet(slot==null?"本局换装":"选择同部位装备",person==null?"仓库操作":peopleNames.GetValueOrDefault(person.Id,SpiritRawName(person)));
            s.Left.Input(query,v=>query=v);s.Left.Button("查找装备",()=>{page=0;nav.Refresh();});
            string needle=query.Trim();
            var found=vault.Items.Where(x=>(slot==null||SlotKey(x.Equipment,rules)==slot)&&
                (SpiritArchive.Match(FormatItem(x,rules,dup,peopleNames),needle)||SpiritArchive.Match(SetTitle(x.Equipment,rules),needle))).ToArray();
            Pages(s.Left,found,ref page,n=>{page=n;nav.Refresh();},item=>s.Left.Button(
                FormatItem(item,rules,dup,peopleNames)+(item.Locked?" · 锁":""),
                ()=>Detail(item.Equipment.Id,target)));
            if(slot!=null&&person?.Equipment.TryGetValue(slot,out string worn)==true)s.Right.Button("卸下当前部位",()=>Unequip(worn));
            s.Right.Button("圣遗物祈愿",Wish);
            s.Right.Button("批量分解",()=>Dismantle(null));
            s.Right.Text("点击左侧装备可比较、换装或强化。默认编队、长期培养及预设请到图书馆管理。");
            return s;
        });
    }
}
