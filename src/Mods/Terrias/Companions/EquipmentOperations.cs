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
            if(!read.IsSuccess)message=read.Error.Message+(uncertain.Length==0?"":"　请核对原单，暂勿重复祈愿。");
            else
            {
                uncertain="";var r=read.Value;
                message=r.State=="Complete"?"已入仓 "+r.ItemIds.Count+" 件　真理 "+r.TruthBefore+" → "+r.TruthAfter:r.Message;
                if(r.State=="Complete")received=r.ItemIds.ToArray();
            }
            nav.Back();
        }
        nav.Sheet(()=>{
            var state=Read(wishes.State());var s=new ArchiveSheet("圣遗物祈愿","定轨与领取");
            s.Right.Text("仓库 "+state.Stored+" / "+state.Capacity+"　距上次三星 "+state.RarityPity+" 抽");
            if(state.TargetGuaranteed)s.Right.Text("下一次三星命中定轨");
            if(state.LastCompleted is string last&&received.Length==0)
            {
                var recent=api.GetReceipt(Collection,last);
                if(recent.IsSuccess)received=recent.Value.ItemIds.ToArray();
                else{s.Right.Text("上笔祈愿回执暂不可读。"+recent.Error.Message);if(state.Pending==null)return s;}
            }
            if(uncertain.Length!=0&&state.Pending==null)
                s.Right.Button("核对原祈愿",()=>nav.Confirm("核对原单","只核对原回执。",()=>Result(uncertain,api.GetReceipt(Collection,uncertain))));
            else if(state.Pending is string pending&&pending.Length>0)
                s.Right.Button("继续原祈愿",()=>nav.Confirm("继续原祈愿","核对原付款与已签发装备。",()=>Result(pending,api.Recover(Collection,pending))));
            else
            {
                foreach(var pool in wishes.Table.Pools)
                {
                    s.Left.Text(pool.Name);
                    foreach(var set in pool.Sets)
                    {
                        bool active=pool.Id==state.Pool&&set.Key==state.Target;
                        if(active)s.Right.Text(pool.Name+"　"+set.Value);
                        s.Left.Button((active?"已选　":"")+set.Value,()=>{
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
                s.Right.Button((state.LastCompleted==null?"":"再次祈愿　")+cost,()=>nav.Confirm("发起新祈愿",cost+"\n当前定轨　"+wishes.SetName(state.Target),()=>{
                    uncertain=op;Result(op,api.Draw(catalog,state.Revision,op));
                }));
            }
            if(message.Length!=0)s.Right.Text(message);
            if(received.Length>0)
            {
                s.Right.Text("最近完成的祈愿　"+received.Length+" 件");
                var live=Vault().Items.ToDictionary(x=>x.Equipment.Id);
                foreach(string id in received)if(live.TryGetValue(id,out var item))s.Right.Button(Label(item),()=>Detail(id,""));
            }
            return s;
        });
    }
    private void SelectItems(string title,EquipmentInventory vault,HashSet<string> selected,Action<ArchiveColumn> actions)
    {
        int page=0;string query="";var items=vault.Items.ToDictionary(x=>x.Equipment.Id);
        nav.Sheet(()=>{
            var s=new ArchiveSheet(title,"已选 "+selected.Count+" 件");
            s.Left.Input(query,v=>query=v);s.Left.Button("按名称或编号检索",()=>{page=0;nav.Refresh();});
            var found=vault.Items.Where(x=>SpiritArchive.Match(Label(x),query.Trim())||SpiritArchive.Match(x.Equipment.Id,query.Trim())).ToArray();
            Pages(s.Left,found,ref page,n=>{page=n;nav.Refresh();},item=>{
                string id=item.Equipment.Id;
                s.Left.Button((selected.Contains(id)?"已选　":"")+Label(item),()=>{if(!selected.Add(id))selected.Remove(id);nav.Refresh();});
                if(item.Locked||item.Equipment.EquippedBy!=null||item.Presets.Count>0||item.UnavailableReason!=null)
                    s.Left.Text((item.Locked?"锁定　":"")+(item.Equipment.EquippedBy!=null?"已穿戴　":"")+
                        (item.Presets.Count>0?"预设保护　":"")+item.UnavailableReason);
            });
            actions(s.Right);
            if(selected.Count>0)s.Right.Button("清空选择",()=>{selected.Clear();nav.Refresh();});
            foreach(string id in selected.Take(24))if(items.TryGetValue(id,out var item))s.Right.Text(Label(item));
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
                var names=vault.Items.ToDictionary(x=>x.Equipment.Id,Label);string op=Intent();
                nav.Sheet(()=>{
                    var s=new ArchiveSheet("分解明细","预计返还");
                    foreach(var line in batch.Lines)s.Left.Text(names[line.EquipmentId]+"　"+(line.BlockedReason??(line.Amount+" "+Cost(line.Material))));
                    if(!batch.CanDismantle){s.Right.Text("有受保护或不可分解的装备。返回调整选择，本次尚未消耗。");return s;}
                    string summary=string.Join("\n",batch.Lines.GroupBy(x=>x.Material).Select(g=>Cost(g.Key)+"　+"+g.Sum(x=>x.Amount)));
                    s.Right.Text(summary);
                    s.Right.Button("分解所选",()=>nav.Confirm("分解","永久移除 "+batch.Lines.Count+" 件装备。\n"+summary,()=>
                        nav.Finish(gear.Dismantle(batch,op),"已分解。"+summary)));
                    return s;
                });
            });
        });
    }
    private void Presets(string target)
    {
        var vault=Vault();var items=vault.Items.ToDictionary(x=>x.Equipment.Id);
        var people=People();string selected=vault.Presets.Keys.FirstOrDefault()??"";
        void Edit(string name,IEnumerable<string> ids)
        {
            var draft=new HashSet<string>(ids,StringComparer.Ordinal);string input=name;
            SelectItems("编辑装备预设",vault,draft,column=>{
                column.Text("预设名称　每个部位至多一件");
                column.Input(input,v=>input=v);
                column.Button("保存预设",()=>{
                    var label=input.Trim();if(label.Length==0||draft.Count==0){nav.Message("请输入名称并选择装备。");return;}
                    string op=Intent();var chosen=draft.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
                    nav.Confirm(vault.Presets.ContainsKey(label)?"覆盖预设":"保存预设",label+"　"+chosen.Length+" 件",()=>
                        nav.Finish(gear.SavePreset(Collection,label,vault.Revision,chosen,op),"预设已保存。"));
                });
            });
        }
        void Apply(string name,CapturedIndividual who)
        {
            string op=Intent();
            string itemsText=string.Join("\n",vault.Presets[name].Select(k=>items.TryGetValue(k,out var item)?Label(item):"来源不可用"));
            nav.Confirm("应用预设",Person(who)+" 将穿戴「"+name+"」。未包含的部位会卸下。已被其他精灵穿戴的装备须先独立转移。\n"+itemsText,
                ()=>nav.Finish(gear.ApplyPreset(Collection,name,who.Id,vault.Revision,op),"预设已应用。",true));
        }
        nav.Sheet(()=>{
            var s=new ArchiveSheet("装备预设","预设详情");
            s.Left.Button("新建预设",()=>Edit("",Array.Empty<string>()));
            if(target.Length!=0&&people.FirstOrDefault(x=>x.Id==target) is {} current)
                s.Left.Button("保存当前穿戴",()=>Edit("",current.Equipment.Values));
            foreach(var key in vault.Presets.Keys)s.Left.Button(key,()=>{selected=key;nav.Refresh();});
            if(!vault.Presets.TryGetValue(selected,out var ids))return s;
            string name=selected;s.Right.Text(name);
            foreach(var id in ids)s.Right.Text(items.TryGetValue(id,out var item)?Label(item):"来源不可用");
            s.Right.Button("编辑预设",()=>Edit(name,ids));
            s.Right.Button("删除预设",()=>{
                string op=Intent();nav.Confirm("删除预设",name+" 将解除对这些装备的预设保护。",()=>
                    nav.Finish(gear.SavePreset(Collection,name,vault.Revision,Array.Empty<string>(),op),"已删除预设。"));
            });
            if(target.Length!=0)s.Right.Button("为当前精灵应用",()=>Apply(name,PersonById(target)));
            else s.Right.Button("选择穿戴者",()=>{
                int page=0;nav.Sheet(()=>{
                    var pick=new ArchiveSheet("选择精灵",name);
                    Pages(pick.Left,people,ref page,n=>{page=n;nav.Refresh();},x=>pick.Left.Button(Person(x),()=>Apply(name,x)));
                    return pick;
                });
            });
            return s;
        });
    }

    internal void Browse(string target,string? slot=null)
    {
        var rules=Read(dev.GetRules(Collection)).ToDictionary(x=>x.Id,x=>x.Rule);
        int page=0;string query="";
        var person=target.Length==0?null:PersonById(target);
        nav.Sheet(()=>{
            var s=new ArchiveSheet(slot==null?"本局换装":"选择同部位装备",person==null?"仓库操作":Person(person));
            s.Left.Input(query,v=>query=v);s.Left.Button("查找装备",()=>{page=0;nav.Refresh();});
            var found=Vault().Items.Where(x=>(slot==null||rules.GetValueOrDefault(x.Equipment.Rule)?.Slot==slot)&&SpiritArchive.Match(Label(x),query.Trim())).ToArray();
            Pages(s.Left,found,ref page,n=>{page=n;nav.Refresh();},item=>s.Left.Button(Label(item)+(item.Equipment.EquippedBy!=null?"　已穿戴":""),
                ()=>Detail(item.Equipment.Id,target)));
            if(slot!=null&&person?.Equipment.TryGetValue(slot,out string worn)==true)s.Right.Button("卸下当前部位",()=>Unequip(worn));
            s.Right.Button("圣遗物祈愿",Wish);
            s.Right.Button("批量分解",()=>Dismantle(null));
            s.Right.Text("点击左侧装备可比较、换装或强化。默认编队、长期培养及预设请到图书馆管理。");
            return s;
        });
    }
}
