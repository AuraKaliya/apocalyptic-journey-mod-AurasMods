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
    private const string Collection=SpiritPages.Collection,Deployment=SpiritPages.Deployment;
    private readonly IArchiveOperations nav;
    private readonly ICompanionCollectionApi owners;
    private readonly ICompanionDevelopmentApi dev;
    private readonly ICompanionEquipmentApi gear;
    private readonly SpiritArtifactWishes wishes;
    internal EquipmentBook(IArchiveOperations nav,ICompanionCollectionApi owners,ICompanionDevelopmentApi dev,ICompanionEquipmentApi gear,SpiritArtifactWishes wishes)
    {this.nav=nav;this.owners=owners;this.dev=dev;this.gear=gear;this.wishes=wishes;}
    private static string SpiritRawName(CapturedIndividual c)
        =>string.IsNullOrWhiteSpace(c.OriginalForm?.Name)?"未知精灵":c.OriginalForm!.Name;
    internal static Dictionary<string,string> SpiritLabels(IEnumerable<CapturedIndividual> people)
    {
        var result=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var group in people.GroupBy(SpiritRawName,StringComparer.Ordinal))
        {
            var ordered=group.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray();
            if(ordered.Length==1)result[ordered[0].Id]=group.Key;
            else for(int i=0;i<ordered.Length;i++)result[ordered[i].Id]=group.Key+" #"+(i+1);
        }
        return result;
    }
    private CapturedIndividual[] People()=>Read(owners.GetCollection(Collection)).Individuals.Where(x=>x.IsSettled).ToArray();
    private CapturedIndividual PersonById(string id)=>People().FirstOrDefault(x=>x.Id==id)??throw new InvalidOperationException("原精灵已不在收藏中。");
    private string Person(CapturedIndividual c)=>SpiritLabels(People()).GetValueOrDefault(c.Id,SpiritRawName(c));
    private EquipmentInventory Vault()=>Read(gear.GetInventory(Collection));
    private Dictionary<string,CompanionRule> Rules()=>Read(dev.GetRules(Collection)).ToDictionary(x=>x.Id,x=>x.Rule);
    private StoredEquipment Item(string id)=>Vault().Items.FirstOrDefault(x=>x.Equipment.Id==id)??throw new InvalidOperationException("原装备已不在仓库中。");
    private string Name(CompanionEquipment e,IReadOnlyDictionary<string,CompanionRule>? rules=null)
        =>wishes.Piece(e.Rule)?.Name
        ??(e.Rule switch{"Terrias/TenacityFlower"=>"勋绩之花","Terrias/TenacityPlume"=>"昭武翎羽",_=>null})
        ??(rules!=null&&rules.TryGetValue(e.Rule,out var r)?r.Name:null)
        ??"未知圣遗物";
    private string SlotKey(CompanionEquipment e,IReadOnlyDictionary<string,CompanionRule>? rules=null)
        =>wishes.Piece(e.Rule)?.Slot
        ??(e.Rule switch{"Terrias/TenacityFlower"=>"flower","Terrias/TenacityPlume"=>"plume",_=>null})
        ??(rules!=null&&rules.TryGetValue(e.Rule,out var r)?r.Slot:null)
        ??"";
    private string PartName(CompanionEquipment e,IReadOnlyDictionary<string,CompanionRule>? rules=null)
    {
        int idx=Array.IndexOf(SpiritArchive.Slots,SlotKey(e,rules));
        return idx>=0?SpiritArchive.Parts[idx]:"未知部位";
    }
    private string SetTitle(CompanionEquipment e,IReadOnlyDictionary<string,CompanionRule>? rules=null)
    {
        if(wishes.Piece(e.Rule) is {} piece)return wishes.SetName(piece.Set);
        string? set=rules!=null&&rules.TryGetValue(e.Rule,out var r)?r.Set:null;
        return set=="Terrias/Tenacity"?"千岩牢固":"—";
    }
    private Dictionary<string,int> DuplicateOrder(IEnumerable<StoredEquipment> items,IReadOnlyDictionary<string,CompanionRule> rules)
    {
        var order=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var group in items.GroupBy(x=>Name(x.Equipment,rules),StringComparer.Ordinal))
        {
            var sorted=group.OrderBy(x=>x.Equipment.Id,StringComparer.Ordinal).ToArray();
            if(sorted.Length<=1)continue;
            for(int i=0;i<sorted.Length;i++)order[sorted[i].Equipment.Id]=i+1;
        }
        return order;
    }
    private string FormatItem(StoredEquipment item,IReadOnlyDictionary<string,CompanionRule> rules,
        IReadOnlyDictionary<string,int> dupOrder,IReadOnlyDictionary<string,string> peopleNames)
    {
        string baseName=Name(item.Equipment,rules);
        string dup=dupOrder.TryGetValue(item.Equipment.Id,out int n)?" #"+n:"";
        string part=PartName(item.Equipment,rules);
        string wearer=item.Equipment.EquippedBy is {Length:>0} ownerId
            ?" · 穿戴："+peopleNames.GetValueOrDefault(ownerId,"未知精灵")
            :" · 未穿戴";
        return baseName+dup+" · "+part+" · "+item.Grade+"★ +"+item.Equipment.Level+wearer;
    }
    private string Label(StoredEquipment item)
    {
        var vault=Vault();var rules=Rules();
        return FormatItem(item,rules,DuplicateOrder(vault.Items,rules),SpiritLabels(People()));
    }
    private static string Cost(string? material)=>material=="Terrias/Essence"?"精粹":"材料";
    internal Dictionary<string,string> Returns()
    {
        var vault=Vault();var rules=Rules();
        var dup=DuplicateOrder(vault.Items,rules);var peopleNames=SpiritLabels(People());
        return vault.Items.Where(x=>x.Equipment.EquippedBy!=null)
            .GroupBy(x=>x.Equipment.EquippedBy!)
            .ToDictionary(x=>x.Key,x=>"返还 "+string.Join("、",x.Select(item=>FormatItem(item,rules,dup,peopleNames))));
    }
    internal void Bind(ArchiveSpread p)
    {
        var row=p.Selected;string target=p.Context;
        p.Text("Left/Count","仓库　"+p.Records.Count+" 件");
        var people=People();
        var person=target.Length==0?null:people.FirstOrDefault(x=>x.Id==target);
        var peopleNames=SpiritLabels(people);
        p.Text("Right/Context",target.Length==0?"全局仓库":person==null?"原精灵已失效，请返回收藏。":"为 "+peopleNames.GetValueOrDefault(person.Id,SpiritRawName(person))+" 更换装备");
        p.Text("Right/Name",row?.Name??"");p.Portrait("Right/Mount/Icon",row);
        p.Text("Right/Mount/Fallback",row?.Name??"");p.Fallback("Right/Mount/Icon","Right/Mount/Fallback");
        foreach(string key in "Quality Wearer Primary Extra0 Extra1 Extra2 Extra3 Set Preset".Split(' '))
            p.Text("Right/"+key,p.Details?.Fields.GetValueOrDefault(key,"")??"");
        p.Button("Left/Command0",Wish);
        p.Button("Left/Command1",()=>Presets(target));
        p.Button("Left/Command2",()=>Dismantle(row?.Key));
        p.Button("Right/Enhance",row==null?null:()=>Enhance(row.Key),"强化");
        p.Button("Right/Equip",row==null||target.Length!=0&&person==null?null:()=>ChooseTarget(row.Key,target),target.Length==0?"穿戴":"比较与更换");
        if(row==null)return;
        p.Tool("装备详情",()=>Detail(row.Key,target));
        p.Tool(row.Facets["锁定"]=="已锁定"?"解除锁定":"锁定装备",()=>Lock(row.Key,row.Facets["锁定"]=="已锁定"));
        if(row.Facets["穿戴"]=="已穿戴")p.Tool("卸下装备",()=>Unequip(row.Key));
        p.Tool("套装效果",()=>SetDetails(row.Key));
    }
    private void ChooseTarget(string id,string target)
    {
        if(target.Length!=0){CompareFor(id,target);return;}
        var people=People();var peopleNames=SpiritLabels(people);int page=0;string query="";
        nav.Sheet(()=>{
            var s=new ArchiveSheet("选择穿戴者","当前圣遗物");
            s.Left.Input(query,v=>query=v);s.Left.Button("查找精灵",()=>{page=0;nav.Refresh();});
            Pages(s.Left,people.Where(x=>SpiritArchive.Match(peopleNames.GetValueOrDefault(x.Id,SpiritRawName(x)),query.Trim())).ToArray(),ref page,n=>{page=n;nav.Refresh();},
                x=>s.Left.Button(peopleNames.GetValueOrDefault(x.Id,SpiritRawName(x)),()=>CompareFor(id,x.Id)));
            Describe(s.Right,Item(id));return s;
        });
    }
    internal static IEnumerable<(string Label,int Before,int After)> Compare(CompanionLoadout a,CompanionLoadout b)
    {
        yield return ("生命",a.Attributes.Health,b.Attributes.Health);
        yield return ("攻击",a.Attributes.Attack,b.Attributes.Attack);
        yield return ("护甲",a.Attributes.Defense,b.Attributes.Defense);
        int Energy(CompanionLoadout x)=>(x.Growth?.IntentEnergy??0)+(x.EquipmentStats?.IntentEnergy??0);
        yield return ("能量",Energy(a),Energy(b));
        yield return ("速度",(a.Abilities?.Speed??100)+(a.EquipmentStats?.Initiative??0),(b.Abilities?.Speed??100)+(b.EquipmentStats?.Initiative??0));
        if(a.Growth is {} x&&b.Growth is {} y)
        {
            yield return ("魔力",x.Origins.Magic,y.Origins.Magic);yield return ("精神",x.Origins.Spirit,y.Origins.Spirit);
            yield return ("幸运",x.Origins.Luck,y.Origins.Luck);yield return ("感知",x.Origins.Perception,y.Origins.Perception);
        }
    }
    internal string Sets(CompanionLoadout view)
    {
        var names=new List<string>();
        foreach(var group in view.WornInstances.Select(x=>wishes.Piece(x.Rule)?.Set).Where(x=>x!=null).GroupBy(x=>x))
            foreach(var threshold in wishes.Table.Thresholds.Where(t=>t.Set==group.Key&&t.Required<=group.Count()))
                names.Add(wishes.SetName(threshold.Set)+" "+threshold.Required+" 件　"+threshold.Description);
        if(view.ActiveSets.Count>0)
        {
            var rules=Rules();
            foreach(string id in view.ActiveSets)names.Add(rules.TryGetValue(id,out var set)?set.Name:"套装资料暂缺");
        }
        return names.Count==0?"无":string.Join("\n",names);
    }
    private string Difference(CompanionLoadout a,CompanionLoadout b)
        =>string.Join("\n",Compare(a,b).Select(x=>x.Label+"　"+x.Before+" → "+x.After))+"\n原套装　"+Sets(a)+"\n调整后　"+Sets(b);
    private void CompareFor(string id,string target)
    {
        var changes=dev as IEquipmentChangeApi??throw new InvalidOperationException("当前版本不支持换装预览。");
        var vault=Vault();var rules=Rules();var dup=DuplicateOrder(vault.Items,rules);
        var before=vault.Items.FirstOrDefault(x=>x.Equipment.Id==id)??throw new InvalidOperationException("原装备已不在仓库中。");
        if(before.Equipment.EquippedBy==target){nav.Message("已穿戴此件，可从装备详情卸下。");return;}
        var move=Read(changes.PreviewEquipment(Collection,Deployment,target,id));
        var swap=move.SourceBefore!=null&&move.Before.Equipment.ContainsKey(move.Slot)?
            Read(changes.PreviewEquipment(Collection,Deployment,target,id,true)):null;
        var people=SpiritLabels(People());
        var old=move.Before.WornInstances.FirstOrDefault(x=>move.Before.Equipment.GetValueOrDefault(move.Slot)==x.Id);
        var oldItem=old!=null?vault.Items.FirstOrDefault(x=>x.Equipment.Id==old.Id):null;
        string beforeLabel=FormatItem(before,rules,dup,people);
        string Details(EquipmentChange q)=>"受影响对象　"+people.GetValueOrDefault(target,"未知精灵")+"\n"+Difference(q.Before,q.After)+
            (q.SourceBefore!=null?"\n受影响原穿戴者　"+people.GetValueOrDefault(q.SourceBefore.Individual,"未知精灵")+"\n"+Difference(q.SourceBefore,q.SourceAfter!):"");
        void Accept(EquipmentChange q)
        {
            string op=Intent();
            string action=q.Swap?"交换":q.SourceBefore==null?"穿戴":"转移";
            string note=old==null?"":q.Swap?"\n"+Name(old,rules)+" 交给原穿戴者。":"\n"+Name(old,rules)+" 退回仓库。";
            nav.Confirm(action,beforeLabel+(before.Locked?"（已锁定）":"")+note+"\n"+Details(q),()=>nav.Finish(changes.AcceptEquipment(q,op),"装备已更新。",true));
        }
        nav.Sheet(()=>{
            var s=new ArchiveSheet("当前装备与候选（现值）","换装预期结果与受影响对象");
            if(oldItem!=null)Describe(s.Left,oldItem,rules,dup,people);else s.Left.Text("当前部位为空");
            s.Left.Text("拟穿戴候选");Describe(s.Left,before,rules,dup,people);
            if(move.SourceBefore!=null)s.Left.Text("提示　候选装备正由 "+people.GetValueOrDefault(move.SourceBefore.Individual,"其他精灵")+" 穿戴，本次操作会影响两位精灵。");
            s.Right.Text(Details(move));s.Right.Primary(move.SourceBefore==null?"穿戴此件":"转移并卸回原装备",()=>Accept(move));
            if(swap!=null){s.Right.Text("交换时\n"+Details(swap));s.Right.Primary("交换两件装备",()=>Accept(swap));}
            return s;
        });
    }
    private void Describe(ArchiveColumn column,StoredEquipment item)
    {
        var vault=Vault();var rules=Rules();
        Describe(column,item,rules,DuplicateOrder(vault.Items,rules),SpiritLabels(People()));
    }
    private void Describe(ArchiveColumn column,StoredEquipment item,IReadOnlyDictionary<string,CompanionRule> rules,
        IReadOnlyDictionary<string,int> dupOrder,IReadOnlyDictionary<string,string> peopleNames)
    {
        var piece=wishes.Piece(item.Equipment.Rule);
        if(piece!=null)column.Image(piece.IconPath,piece.Name);
        column.Text(FormatItem(item,rules,dupOrder,peopleNames)+(item.Locked?" · 已锁定":" · 未锁定"));
        column.Text("套装　"+SetTitle(item.Equipment,rules));
        if(item.Stats.Count==0)
        {
            if(rules.TryGetValue(item.Equipment.Rule,out var rule))column.Text(SpiritArchive.FixedStats(rule,item.Equipment.Level));
        }
        else SpiritArtifactWishes.ShowStats(item.Stats,column.Text);
        if(item.UnavailableReason!=null)column.Text(item.UnavailableReason);
        if(item.Presets.Count>0)column.Text("预设　"+string.Join("、",item.Presets));
    }
    private void SetDetails(string id)=>nav.Sheet(()=>{
        var item=Item(id);string? set=wishes.Piece(item.Equipment.Rule)?.Set;
        var s=new ArchiveSheet("套装构成",set==null?"套装详情":wishes.SetName(set));
        if(set==null)
        {
            var rules=Read(dev.GetRules(Collection));var group=rules.FirstOrDefault(x=>x.Id==item.Equipment.Rule)?.Rule.Set;
            if(group==null)s.Right.Text("没有可查的套装效果。");
            else foreach(var rule in rules.Select(x=>x.Rule).Where(x=>x.Set==group))
            {
                if(rule.Kind==CompanionRuleKind.Equipment)s.Left.Text(rule.Name);
                if(rule.Kind==CompanionRuleKind.EquipmentSet)s.Right.Text(rule.Name+"　"+SpiritArchive.FixedStats(rule,1));
            }
        }
        foreach(var p in wishes.Table.Pieces.Where(x=>x.Set==set))s.Left.Text(p.Name);
        foreach(var t in wishes.Table.Thresholds.Where(x=>x.Set==set))s.Right.Text(t.Required+" 件　"+t.Description);
        return s;
    });
    private void Detail(string id,string target)=>nav.Sheet(()=>{
        var item=Item(id);var s=new ArchiveSheet("装备详情","管理");
        Describe(s.Left,item);
        if(item.Equipment.EquippedBy is string wearer)
        {
            s.Left.Text("穿戴者　"+Person(PersonById(wearer)));s.Right.Button("卸下",()=>Unequip(id));
        }
        s.Right.Button("比较与穿戴",()=>ChooseTarget(id,target));
        s.Right.Button("强化",()=>Enhance(id));
        s.Right.Button(item.Locked?"解除锁定":"锁定",()=>Lock(id,item.Locked));
        s.Right.Button("套装效果",()=>SetDetails(id));
        return s;
    });
    private void Lock(string id,bool locked)
    {
        var item=Item(id);
        if(item.Locked!=locked){nav.ReturnToPage();nav.Message("锁定状态已变化。");return;}
        string op=Intent();
        nav.Confirm(locked?"解锁":"锁定",Label(item)+"\n"+(locked?"解锁后允许作为分解材料。":"锁定后可防止误分解。"),
            ()=>nav.Finish(gear.SetLocked(Collection,id,item.Equipment.Revision,!locked,op),"已保存锁定状态。"));
    }
    private void Unequip(string id)
    {
        var item=Item(id);var wearer=PersonById(item.Equipment.EquippedBy??throw new InvalidOperationException("当前未穿戴。"));
        string slot=wearer.Equipment.Single(x=>x.Value==id).Key,op=Intent();
        nav.Confirm("卸下",Person(wearer)+" 将卸下 "+Label(item)+"\n卸下后退回仓库，保留原有锁定与预设标记。",
            ()=>nav.Finish(dev.Unequip(Collection,wearer.Id,wearer.Revision,slot,op),"已退回仓库。"));
    }
    private void Enhance(string id)
    {
        var vault=Vault();
        var item=vault.Items.FirstOrDefault(x=>x.Equipment.Id==id)??throw new InvalidOperationException("原装备已不在仓库中。");
        if(item.NextUpgradeCost is not int cost){nav.Message(item.UnavailableReason??"已达到强化上限。");return;}
        var rules=Rules();var dup=DuplicateOrder(vault.Items,rules);var peopleNames=SpiritLabels(People());
        string label=FormatItem(item,rules,dup,peopleNames);
        string mat=Cost(item.Material);
        long held=vault.Materials.GetValueOrDefault(item.Material??"");
        long afterMat=held-cost;
        string lockNote=item.Locked?"已锁定（强化后保持锁定）":"未锁定";
        string ownerNote=item.Equipment.EquippedBy is {Length:>0} ownerId
            ?peopleNames.GetValueOrDefault(ownerId,"未知精灵")+"（强化后属性同步生效于该精灵）"
            :"未穿戴（强化后保留在仓库）";
        string op=Intent();
        nav.Sheet(()=>{
            var s=new ArchiveSheet("强化现值与消耗","强化预期与影响");
            Describe(s.Left,item,rules,dup,peopleNames);
            s.Left.Text("锁定状态　"+lockNote);
            s.Left.Text("材料消耗　"+cost+" "+mat+"（持有 "+held+"）");
            s.Right.Text("强化等级　+"+item.Equipment.Level+" → +"+(item.Equipment.Level+1));
            s.Right.Text(afterMat>=0?"消耗后余量　"+afterMat+" "+mat:"材料不足，还差 "+(-afterMat)+" "+mat);
            s.Right.Text("受影响对象　"+ownerNote);
            s.Right.Text("锁定状态　"+lockNote);
            if(item.Stats.Count>0)
                s.Right.Text("当前主词条　"+SpiritArtifactWishes.StatName(item.Stats[0].Stat)+" +"+item.Stats[0].Amount+"（强化后数值以实际入仓为准）");
            if(afterMat>=0)
                s.Right.Primary("确认强化",()=>nav.Confirm("强化",
                    label+"\n+"+item.Equipment.Level+" → +"+(item.Equipment.Level+1)+
                    "\n消耗 "+cost+" "+mat+"（持有 "+held+" → 剩余 "+afterMat+"）"+
                    "\n受影响对象　"+ownerNote+"\n锁定状态　"+lockNote,
                    ()=>nav.Finish(dev.Enhance(Collection,id,item.Equipment.Revision,op),"强化完成。")),true);
            return s;
        });
    }
}
