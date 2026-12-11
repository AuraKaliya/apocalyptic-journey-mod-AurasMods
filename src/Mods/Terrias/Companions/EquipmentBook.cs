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
    private static string Short(string id)=>id.Substring(0,Math.Min(id.Length,8));
    private static string Person(CapturedIndividual c)=>(c.OriginalForm?.Name??c.Definition)+" · "+Short(c.Id);
    private CapturedIndividual[] People()=>Read(owners.GetCollection(Collection)).Individuals.Where(x=>x.IsSettled).ToArray();
    private CapturedIndividual PersonById(string id)=>People().FirstOrDefault(x=>x.Id==id)??throw new InvalidOperationException("原精灵已不在收藏中。");
    private EquipmentInventory Vault()=>Read(gear.GetInventory(Collection));
    private StoredEquipment Item(string id)=>Vault().Items.FirstOrDefault(x=>x.Equipment.Id==id)??throw new InvalidOperationException("原装备已不在仓库中。");
    private string Name(CompanionEquipment e)=>wishes.Piece(e.Rule)?.Name??(e.Rule switch{"Terrias/TenacityFlower"=>"勋绩之花","Terrias/TenacityPlume"=>"昭武翎羽",_=>e.Rule});
    private string Label(StoredEquipment item)=>Name(item.Equipment)+"　"+item.Grade+"★ +"+item.Equipment.Level+" · "+Short(item.Equipment.Id);
    private static string Cost(string? material)=>material=="Terrias/Essence"?"精粹":material??"材料";
    internal Dictionary<string,string> Returns()=>Vault().Items.Where(x=>x.Equipment.EquippedBy!=null)
        .GroupBy(x=>x.Equipment.EquippedBy!).ToDictionary(x=>x.Key,x=>"返还 "+string.Join("、",x.Select(Label)));
    internal void Bind(ArchiveSpread p)
    {
        var row=p.Selected;string target=p.Context;
        p.Text("Left/Count","仓库　"+p.Records.Count+" 件");
        var person=target.Length==0?null:People().FirstOrDefault(x=>x.Id==target);
        p.Text("Right/Context",target.Length==0?"全局仓库":person==null?"原精灵已失效，请返回收藏。":"为 "+Person(person)+" 更换装备");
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
        var people=People();int page=0;string query="";
        nav.Sheet(()=>{
            var s=new ArchiveSheet("选择穿戴者","当前圣遗物");
            s.Left.Input(query,v=>query=v);s.Left.Button("查找精灵",()=>{page=0;nav.Refresh();});
            Pages(s.Left,people.Where(x=>SpiritArchive.Match(Person(x),query.Trim())).ToArray(),ref page,n=>{page=n;nav.Refresh();},
                x=>s.Left.Button(Person(x),()=>CompareFor(id,x.Id)));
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
        names.AddRange(view.ActiveSets);
        return names.Count==0?"无":string.Join("\n",names);
    }
    private string Difference(CompanionLoadout a,CompanionLoadout b)
        =>string.Join("\n",Compare(a,b).Select(x=>x.Label+"　"+x.Before+" → "+x.After))+"\n原套装　"+Sets(a)+"\n调整后　"+Sets(b);
    private void CompareFor(string id,string target)
    {
        var changes=dev as IEquipmentChangeApi??throw new InvalidOperationException("当前版本不支持换装预览。");
        var before=Item(id);
        if(before.Equipment.EquippedBy==target){nav.Message("已穿戴此件，可从装备详情卸下。");return;}
        var move=Read(changes.PreviewEquipment(Collection,Deployment,target,id));
        var swap=move.SourceBefore!=null&&move.Before.Equipment.ContainsKey(move.Slot)?
            Read(changes.PreviewEquipment(Collection,Deployment,target,id,true)):null;
        var people=People().ToDictionary(x=>x.Id,Person);
        var old=move.Before.WornInstances.FirstOrDefault(x=>move.Before.Equipment.GetValueOrDefault(move.Slot)==x.Id);
        string Details(EquipmentChange q)=>people[target]+"\n"+Difference(q.Before,q.After)+
            (q.SourceBefore!=null?"\n原穿戴者　"+people[q.SourceBefore.Individual]+"\n"+Difference(q.SourceBefore,q.SourceAfter!):"");
        void Accept(EquipmentChange q)
        {
            string op=Intent();
            string action=q.Swap?"交换":q.SourceBefore==null?"穿戴":"转移";
            string note=old==null?"":q.Swap?"\n"+Name(old)+" 交给原穿戴者。":"\n"+Name(old)+" 退回仓库。";
            nav.Confirm(action,Label(before)+note+"\n"+Details(q),()=>nav.Finish(changes.AcceptEquipment(q,op),"装备已更新。",true));
        }
        nav.Sheet(()=>{
            var s=new ArchiveSheet("当前装备与候选","下次出战变化");
            if(old!=null)Describe(s.Left,Item(old.Id));else s.Left.Text("当前部位为空");
            s.Left.Text("拟穿戴");Describe(s.Left,before);
            s.Right.Text(Details(move));s.Right.Button(move.SourceBefore==null?"穿戴此件":"转移并卸回原装备",()=>Accept(move));
            if(swap!=null){s.Right.Text("交换时\n"+Details(swap));s.Right.Button("交换两件装备",()=>Accept(swap));}
            return s;
        });
    }
    private void Describe(ArchiveColumn column,StoredEquipment item)
    {
        var piece=wishes.Piece(item.Equipment.Rule);
        if(piece!=null)column.Image(piece.IconPath,piece.Name);
        column.Text(Label(item)+(item.Locked?"　已锁定":""));
        if(item.Stats.Count==0)
        {
            var rule=Read(dev.GetRules(Collection)).FirstOrDefault(x=>x.Id==item.Equipment.Rule)?.Rule;
            if(rule!=null)column.Text(SpiritArchive.FixedStats(rule,item.Equipment.Level));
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
        nav.Confirm(locked?"解锁":"锁定",Label(item),()=>nav.Finish(gear.SetLocked(Collection,id,item.Equipment.Revision,!locked,op),"已保存锁定状态。"));
    }
    private void Unequip(string id)
    {
        var item=Item(id);var wearer=PersonById(item.Equipment.EquippedBy??throw new InvalidOperationException("当前未穿戴。"));
        string slot=wearer.Equipment.Single(x=>x.Value==id).Key,op=Intent();
        nav.Confirm("卸下",Person(wearer)+" 将卸下 "+Label(item),()=>nav.Finish(dev.Unequip(Collection,wearer.Id,wearer.Revision,slot,op),"已退回仓库。"));
    }
    private void Enhance(string id)
    {
        var vault=Vault();var item=vault.Items.Single(x=>x.Equipment.Id==id);
        if(item.NextUpgradeCost is not int cost){nav.Message(item.UnavailableReason??"已达到强化上限。");return;}
        string op=Intent();
        nav.Confirm("强化",Label(item)+" → +"+(item.Equipment.Level+1)+"\n消耗 "+cost+" "+Cost(item.Material)+
            "　持有 "+vault.Materials.GetValueOrDefault(item.Material??""),()=>nav.Finish(dev.Enhance(Collection,id,item.Equipment.Revision,op),"强化完成。"));
    }
}
