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
    private static string Short(string key)=>key.Substring(0,Math.Min(8,key.Length));
    private void Profile(ArchiveLine row)
    {
        var view=Read(dev.PreviewLoadout(Collection,row.Key,Deployment));
        var basis=Read(((IEquipmentChangeApi)dev).PreviewUnequipped(Collection,Deployment,row.Key));
        nav.Sheet(()=>{
            var s=new ArchiveSheet(row.Name+" · 出战资料","意图与被动");
            s.Left.Text("个体　"+Short(row.Key)+"　"+row.Note);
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
        var member=Read(owners.GetCollection(Collection)).Individuals.Single(x=>x.Id==row.Key);
        var skills=Read(training.GetTraining(Collection,row.Key));
        nav.Sheet(()=>{
            var s=new ArchiveSheet(row.Name+" · 基础成长","能力解锁");
            s.Left.Text("等级 "+skills.Level+"　资质 "+row.Facets["资质"]+"　星级 "+row.Facets["星级"]);
            foreach(var (rule,title) in new[]{("Vitality","耐力"),("Strength","攻击")})
            {
                string key="Terrias/"+rule;
                s.Left.Button(title+"训练　当前 "+member.Training.GetValueOrDefault(key),()=>
                    nav.Finish(dev.Train(Collection,member.Id,member.Revision,key,Intent()),"训练已保存。"),true);
            }
            s.Left.Button("调整意图、被动和元素",()=>Abilities(nav,training,row.Key));
            s.Left.Button("分配本源",()=>Origins(row));
            s.Left.Text("捕获赠礼　每只精灵各领取一次");
            foreach(var (key,label) in new[]{("TenacityFlower","勋绩之花"),("TenacityPlume","昭武翎羽")})
                s.Left.Button("领取"+label,()=>nav.Finish(dev.GrantEquipment(Collection,"Terrias/"+key,"capture-kit/"+member.OriginalCapture+"/"+key),"赠礼已入仓，同一原件只发放一次。"),true);
            foreach(var node in skills.UnlockPlan.OrderBy(x=>x.Stage))
                s.Right.Text("Lv."+node.RequiredLevel+"　"+(skills.Abilities.FirstOrDefault(a=>a.Id==node.Ability)?.Name??node.Ability)
                    +(node.Unlocked?"　已解锁":"　待解锁"));
            return s;
        });
    }
    internal static void Abilities(IArchiveOperations nav,ICompanionTrainingApi training,string id)
    {
        var model=Read(training.GetTraining(Collection,id));
        var byId=model.Abilities.ToDictionary(x=>x.Id);
        string Name(string key)=>byId.TryGetValue(key,out var skill)?skill.Name:key;
        int slot=0;string op=Intent();
        nav.Sheet(()=>{
            var s=new ArchiveSheet(model.DisplayName+" · 装配",slot<0?slot==-1?"选择被动":"选择元素":"选择第 "+(slot+1)+" 个意图");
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
                foreach(string e in model.AvailableElements)s.Right.Button(SpiritArchive.Element(e),()=>
                    nav.Finish(training.SetElement(Collection,id,model.Revision,e,op),"元素已保存。"),true);
            }
            else
            {
                int position=slot;
                foreach(string key in position<0?model.LearnedPassives:model.LearnedIntents)
                {
                    if(!byId.TryGetValue(key,out var ability)||!ability.Available){s.Right.Text(Name(key)+"　来源不可用");continue;}
                    s.Right.Button(ability.Name+(position<0?"":"　魔能 "+ability.Cost+"　冷却 "+ability.Cooldown),()=>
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
        nav.Confirm(original.Locked?"解除锁定":"锁定个体",row.Name+"　"+Short(row.Key)+"\n锁定后不能作为归元材料。",()=>
            nav.Finish(ranks.SetIndividualLocked(Collection,row.Key,original.IndividualRevision,!original.Locked,op),"锁定状态已保存。"));
    }
    private void Origins(ArchiveLine row)
    {
        var state=Read(ranks.GetAscension(Collection,Deployment,row.Key));var a=state.Allocation;
        var original=new[]{a.Magic,a.Spirit,a.Luck,a.Perception};var draft=original.ToArray();
        string[] names={"魔力","精神","幸运","感知"};string op=Intent();int selected=0;
        nav.Sheet(()=>{
            var s=new ArchiveSheet(row.Name+" · 本源分配",names[selected]);
            for(int i=0;i<4;i++)
            {
                int index=i;s.Left.Button(names[i]+"　"+original[i]+" → "+draft[i],()=>{selected=index;nav.Refresh();});
            }
            s.Right.Text("剩余 "+(state.PointBudget-draft.Sum())+" / "+state.PointBudget+"　单项上限 "+state.MaximumPerOrigin);
            if(draft.Sum()<state.PointBudget&&draft[selected]<state.MaximumPerOrigin)s.Right.Button("增加一点",()=>{draft[selected]++;nav.Refresh();});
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
        var names=records.ToDictionary(x=>x.Key,x=>x.Name);
        var chosen=new HashSet<string>(StringComparer.Ordinal);int page=0;
        string Label(string id)=>names.GetValueOrDefault(id,"精灵")+" · "+Short(id);
        var returns=equipment.Returns();
        nav.Sheet(()=>{
            var s=new ArchiveSheet("同种归元材料",Label(row.Key));
            s.Left.Text("锁定、编队或正在使用的个体受到保护。");
            Pages(s.Left,candidates,ref page,n=>{page=n;nav.Refresh();},x=>{
                string name=Label(x.Individual)+"　贡献 "+(x.Value+1);
                if(x.Locked||x.InParty)s.Left.Text(name+(x.Locked?"　已锁定":"　编队保护"));
                else s.Left.Button((chosen.Contains(x.Individual)?"已选　":"")+name,()=>{
                    if(!chosen.Add(x.Individual))chosen.Remove(x.Individual);nav.Refresh();
                });
            });
            s.Right.Text("归元值 "+target.Value+"　星级 "+target.Rank+"　已选 "+chosen.Count+" 只");
            if(chosen.Count==0)return s;
            var read=ranks.PreviewAscension(Collection,Deployment,row.Key,chosen.OrderBy(x=>x,StringComparer.Ordinal).ToArray());
            if(!read.IsSuccess){s.Right.Text(read.Error.Message);return s;}
            var q=read.Value;
            if(q.Target.CollectionRevision.Value!=target.CollectionRevision.Value){s.Right.Text("收藏已变化，请返回重新选择材料。");return s;}
            string summary="归元值 "+q.Target.Value+" → "+q.After+"　星级 "+q.Target.Rank+" → "+q.NewRank+"　可分配总点数 "+q.Target.PointBudget+" → "+q.NewPointBudget+
                "\n贡献 "+q.Offered+"　实收 "+q.Applied+"　溢出 "+q.Overflow+
                "\n永久消耗 "+q.Donors.Count+" 只\n"+string.Join("\n",q.Donors.Select(x=>Label(x.Individual)+"　"+returns.GetValueOrDefault(x.Individual,"无装备")));
            s.Right.Text(summary);string op=Intent();
            s.Right.Button("查看并确认归元",()=>nav.Confirm("归元",summary,()=>nav.Finish(ranks.AcceptAscension(q,op),"归元已完成，材料所穿装备已返还。")));
            return s;
        });
    }
}
