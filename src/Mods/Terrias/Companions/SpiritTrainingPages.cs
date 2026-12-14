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

internal sealed partial class SpiritPages
{
    private string SpiritSummary(ArchiveLine row,IReadOnlyList<ArchiveLine>? fallback=null)
        =>SpiritDisplay(row,fallback)+" · Lv."+row.Facets.GetValueOrDefault("等级","—")+" · "+row.Facets.GetValueOrDefault("星级","—")+"★";
    private void Profile(ArchiveLine row)
    {
        var view=Read(dev.PreviewLoadout(Collection,row.Key,Deployment));
        var basis=Read(((IEquipmentChangeApi)dev).PreviewUnequipped(Collection,Deployment,row.Key));
        string title=SpiritDisplay(row);
        nav.Sheet(()=>{
            var s=new ArchiveSheet(title+" · 出战资料","意图与被动");
            s.Left.Text(SpiritSummary(row)+" · "+row.Facets.GetValueOrDefault("锁定","未锁定")+" · "+row.Facets.GetValueOrDefault("编队","未编队")
                +(string.IsNullOrEmpty(row.Note)?"":"　"+row.Note));
            s.Left.Text("上阵前按当前成长和装配计算。\n属性　　　未穿戴　　装备影响　　出战值");
            foreach(var (label,a,b) in EquipmentBook.Compare(basis,view))
                s.Left.Text(label+"　　 "+a+"　　 "+(b-a).ToString("+0;-0;0")+"　　 "+b);
            s.Left.Text("生效套装　"+equipment.Sets(view));
            if(view.Abilities is {} skills)
            {
                s.Right.Text("元素　"+SpiritArchive.Element(skills.Element));
                foreach(string key in skills.EquippedIntents.Append(skills.Passive))
                {
                    var a=skills.Abilities.FirstOrDefault(x=>x.Id==key);
                    if(a!=null)s.Right.Text(a.Name+"　魔能 "+a.Cost+"　冷却 "+a.Cooldown+"\n"+a.Description);
                }
            }
            return s;
        });
    }
    private void Train(ArchiveLine row)
    {
        string display=SpiritDisplay(row);
        string lockStatus=row.Facets.GetValueOrDefault("锁定","未锁定");
        string partyStatus=row.Facets.GetValueOrDefault("编队","未编队");
        nav.Sheet(()=>{
            var member=Read(owners.GetCollection(Collection)).Individuals.FirstOrDefault(x=>x.Id==row.Key)
                ??throw new InvalidOperationException("原精灵已不在收藏中。");
            var skills=Read(training.GetTraining(Collection,row.Key));
            var view=Read(dev.PreviewLoadout(Collection,row.Key,Deployment));
            var rules=Read(dev.GetRules(Collection)).ToDictionary(x=>x.Id,x=>x.Rule);
            var s=new ArchiveSheet(display+" · 基础成长","训练效果与能力解锁");
            s.Left.Text("受影响对象　"+display+" · Lv."+skills.Level+" · 资质 "+row.Facets.GetValueOrDefault("资质","—")+" · "+row.Facets.GetValueOrDefault("星级","—")+"★");
            s.Left.Text("状态　"+lockStatus+" · "+partyStatus);
            s.Left.Text("当前出战属性　生命 "+view.Attributes.Health+"　攻击 "+view.Attributes.Attack+"　护甲 "+view.Attributes.Defense);
            s.Right.Text("训练现值与预期变化");
            foreach(var (ruleKey,title) in new[]{("Vitality","耐力"),("Strength","攻击")})
            {
                string key="Terrias/"+ruleKey;
                int count=member.Training.GetValueOrDefault(key);
                var rule=rules.GetValueOrDefault(key);
                string delta=rule!=null?SpiritArchive.FixedStats(rule,1):"";
                string effect=rule==null?"":string.Join("　",new[]{
                    ("生命",view.Attributes.Health,rule.Attributes.Health),
                    ("攻击",view.Attributes.Attack,rule.Attributes.Attack),
                    ("护甲",view.Attributes.Defense,rule.Attributes.Defense)}
                    .Where(x=>x.Item3!=0).Select(x=>x.Item1+" "+x.Item2+" → "+(x.Item2+x.Item3)));
                s.Left.Button(title+"训练　"+count+" → "+(count+1)+(delta.Length==0?"":"（"+delta+"）"),()=>
                    nav.Finish(dev.Train(Collection,member.Id,member.Revision,key,Intent()),"训练已保存。"),true);
                s.Right.Text(title+"训练　次数 "+count+" → "+(count+1)+(effect.Length==0?"":"　"+effect));
            }
            s.Left.Button("调整意图、被动和元素",()=>Abilities(nav,training,row.Key,display,lockStatus));
            s.Left.Button("分配本源",()=>Origins(row));
            s.Left.Text("捕获赠礼　每只精灵各领取一次（不占用训练次数）");
            foreach(var (key,label,part) in new[]{("TenacityFlower","勋绩之花","花"),("TenacityPlume","昭武翎羽","羽")})
                s.Left.Button("领取"+label+"（"+part+"位）",()=>nav.Finish(dev.GrantEquipment(Collection,"Terrias/"+key,"capture-kit/"+member.OriginalCapture+"/"+key),"赠礼已入仓，同一原件只发放一次。"),true);
            s.Right.Text("能力解锁进度");
            foreach(var node in skills.UnlockPlan.OrderBy(x=>x.Stage))
                s.Right.Text("Lv."+node.RequiredLevel+"　"+(skills.Abilities.FirstOrDefault(a=>a.Id==node.Ability)?.Name??"未知能力")
                    +(node.Unlocked?"　已解锁":"　待解锁"));
            return s;
        });
    }
    internal static void Abilities(IArchiveOperations nav,ICompanionTrainingApi training,string id,string? displayTitle=null,string? lockLabel=null)
    {
        var model=Read(training.GetTraining(Collection,id));
        var byId=model.Abilities.ToDictionary(x=>x.Id);
        string Name(string key)=>string.IsNullOrEmpty(key)?"空位":byId.TryGetValue(key,out var skill)?skill.Name:"未知能力";
        int slot=0;string op=Intent();
        string ownerName=displayTitle??model.DisplayName;
        nav.Sheet(()=>{
            var s=new ArchiveSheet(ownerName+" · 装配",slot<0?slot==-1?"选择被动（对比现值）":"选择元素（对比现值）":"选择第 "+(slot+1)+" 个意图（对比现值）");
            s.Left.Text("受影响对象　"+ownerName+" · Lv."+model.Level+(lockLabel==null?"":" · "+lockLabel));
            void Select(int i){slot=i;nav.Refresh();}
            for(int n=0;n<Math.Min(3,model.EquippedIntents.Count+1);n++)
            {
                int i=n;
                s.Left.Button("意图 "+(n+1)+"　"+(n<model.EquippedIntents.Count?Name(model.EquippedIntents[n]):"空位"),()=>Select(i));
            }
            s.Left.Button("被动　"+Name(model.Passive),()=>Select(-1));
            s.Left.Button("元素　"+SpiritArchive.Element(model.Element),()=>Select(-2));
            s.Left.Text("修改用于下次符合条件的出战。");
            if(slot==-2)
            {
                s.Right.Text("当前元素　"+SpiritArchive.Element(model.Element));
                foreach(string e in model.AvailableElements)s.Right.Choice(e==model.Element,SpiritArchive.Element(e),()=>
                    nav.Finish(training.SetElement(Collection,id,model.Revision,e,op),"元素已保存。"),true);
            }
            else
            {
                int position=slot;
                string? currentKey=position<0?model.Passive:position<model.EquippedIntents.Count?model.EquippedIntents[position]:null;
                if(!string.IsNullOrEmpty(currentKey)&&byId.TryGetValue(currentKey,out var current))
                    s.Right.Text("当前装配　"+current.Name+(position<0?"":"　魔能 "+current.Cost+"　冷却 "+current.Cooldown)+"\n"+current.Description);
                else s.Right.Text("当前装配　空位");
                foreach(string key in position<0?model.LearnedPassives:model.LearnedIntents)
                {
                    if(!byId.TryGetValue(key,out var ability)||!ability.Available){s.Right.Text(Name(key)+"　来源不可用");continue;}
                    s.Right.Choice(key==currentKey,ability.Name+(position<0?"":"　魔能 "+ability.Cost+"　冷却 "+ability.Cooldown),()=>
                        nav.Finish(position<0?training.EquipPassive(Collection,id,model.Revision,key,op):
                            training.EquipIntent(Collection,id,model.Revision,position,key,op),"装配已保存。"),true);
                    s.Right.Text(ability.Description);
                }
            }
            return s;
        });
    }
    private void ToggleLock(ArchiveLine row)
    {
        var original=Read(ranks.GetAscension(Collection,Deployment,row.Key));
        if(original.Locked!=(row.Facets["锁定"]=="已锁定")){nav.Refresh();nav.Message("锁定状态已变化。");return;}
        string op=Intent();
        nav.Confirm(original.Locked?"解除锁定":"锁定个体",
            SpiritSummary(row)+"\n当前状态："+(original.Locked?"已锁定":"未锁定")+" · "+row.Facets.GetValueOrDefault("编队","未编队")+"\n锁定后不能作为归元材料。",
            ()=>nav.Finish(ranks.SetIndividualLocked(Collection,row.Key,original.IndividualRevision,!original.Locked,op),"锁定状态已保存。"));
    }
    private void Origins(ArchiveLine row)
    {
        var state=Read(ranks.GetAscension(Collection,Deployment,row.Key));var a=state.Allocation;
        var original=new[]{a.Magic,a.Spirit,a.Luck,a.Perception};var draft=original.ToArray();
        string[] names={"魔力","精神","幸运","感知"};string op=Intent();int selected=0;
        string display=SpiritDisplay(row);
        nav.Sheet(()=>{
            var s=new ArchiveSheet(display+" · 本源分配","点券消耗与调整对比");
            s.Left.Text("受影响对象　"+SpiritSummary(row)+" · "+row.Facets.GetValueOrDefault("锁定","未锁定"));
            for(int i=0;i<4;i++)
            {
                int index=i;int delta=draft[i]-original[i];
                s.Left.Button(names[i]+"　现值 "+original[i]+" → "+draft[i]+(delta==0?"":" ("+delta.ToString("+0;-0;0")+")"),
                    ()=>{selected=index;nav.Refresh();});
            }
            int used=draft.Sum(),prevUsed=original.Sum();
            s.Right.Text("点数消耗　"+prevUsed+" → "+used+" / "+state.PointBudget+"（剩余 "+(state.PointBudget-used)+"）　单项上限 "+state.MaximumPerOrigin);
            s.Right.Text("调整目标　"+names[selected]+"　"+original[selected]+" → "+draft[selected]);
            if(used<state.PointBudget&&draft[selected]<state.MaximumPerOrigin)s.Right.Button("增加一点",()=>{draft[selected]++;nav.Refresh();});
            if(draft[selected]>0)s.Right.Button("减少一点",()=>{draft[selected]--;nav.Refresh();});
            s.Left.Button("重置调整",()=>{draft=original.ToArray();nav.Refresh();});
            s.Right.Button("保存分配",()=>nav.Finish(ranks.AllocateRankOrigins(Collection,Deployment,row.Key,state.IndividualRevision,
                new CompanionOrigins(draft[0],draft[1],draft[2],draft[3]),op),"本源已分配。"),true);
            return s;
        });
    }
    private void Ascend(ArchiveLine row,IReadOnlyList<ArchiveLine> records)
    {
        var target=Read(ranks.GetAscension(Collection,Deployment,row.Key));
        var candidates=Read(ranks.ListAscensionMaterials(Collection,Deployment,row.Key));
        var byId=records.ToDictionary(x=>x.Key,StringComparer.Ordinal);
        var names=SpiritNames(records);
        var chosen=new HashSet<string>(StringComparer.Ordinal);int page=0;
        string Label(string id)
        {
            string n=names.GetValueOrDefault(id,"未知精灵");
            if(byId.TryGetValue(id,out var r))
                return n+" · Lv."+r.Facets.GetValueOrDefault("等级","—")+" · "+r.Facets.GetValueOrDefault("星级","—")+"★";
            return n;
        }
        var returns=equipment.Returns();
        nav.Sheet(()=>{
            var s=new ArchiveSheet("同种归元材料",Label(row.Key));
            s.Left.Text("目标个体　"+Label(row.Key)+" · "+(target.Locked?"已锁定":"未锁定"));
            s.Left.Text("锁定或编队中的个体受到保护，不可作为归元材料。");
            Pages(s.Left,candidates,ref page,n=>{page=n;nav.Refresh();},x=>{
                string name=Label(x.Individual)+"　贡献 +"+(x.Value+1);
                if(x.Locked||x.InParty)s.Left.Text(name+(x.Locked?"　已锁定保护":"　编队保护中"));
                else s.Left.Choice(chosen.Contains(x.Individual),name,()=>{
                    if(!chosen.Add(x.Individual))chosen.Remove(x.Individual);nav.Refresh();
                });
            });
            s.Right.Text("当前归元值 "+target.Value+"　星级 "+target.Rank+"★　已选材料 "+chosen.Count+" 只");
            if(chosen.Count==0)return s;
            var read=ranks.PreviewAscension(Collection,Deployment,row.Key,chosen.OrderBy(x=>x,StringComparer.Ordinal).ToArray());
            if(!read.IsSuccess){s.Right.Text(read.Error.Message);return s;}
            var q=read.Value;
            if(q.Target.CollectionRevision.Value!=target.CollectionRevision.Value){s.Right.Text("收藏已变化，请返回重新选择材料。");return s;}
            string summary="受影响目标　"+Label(row.Key)+(target.Locked?"（已锁定）":"")+
                "\n星级 "+q.Target.Rank+"★ → "+q.NewRank+"★　归元值 "+q.Target.Value+" → "+q.After+"　本源预算 "+q.Target.PointBudget+" → "+q.NewPointBudget+
                "\n贡献 "+q.Offered+"　实收 "+q.Applied+"　溢出 "+q.Overflow+
                "\n永久消耗 "+q.Donors.Count+" 只：\n"+string.Join("\n",q.Donors.Select(x=>Label(x.Individual)+"　"+returns.GetValueOrDefault(x.Individual,"无穿戴装备")));
            s.Right.Text(summary);string op=Intent();
            s.Right.Button("查看并确认归元",()=>nav.Confirm("归元",summary,()=>nav.Finish(ranks.AcceptAscension(q,op),"归元已完成，材料所穿装备已返还。")));
            return s;
        });
    }
}
