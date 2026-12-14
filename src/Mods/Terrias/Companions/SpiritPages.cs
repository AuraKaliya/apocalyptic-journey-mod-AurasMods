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

internal sealed partial class SpiritPages:ArchivePages
{
    internal const string Collection="Terrias/Spirits",Deployment="Terrias/SpiritForm";
    private readonly IArchiveNavigation nav;
    private readonly LibraryArchive inventory;
    private readonly ICompanionDevelopmentApi dev;
    private readonly ICompanionCollectionApi owners;
    private readonly ICompanionCarryApi carry;
    private readonly ICompanionTrainingApi training;
    private readonly ICompanionAscensionApi ranks;
    private readonly EquipmentBook equipment;
    internal SpiritPages(IArchiveNavigation nav,ICoreSession session,ICompanionDevelopmentApi dev,ICompanionEquipmentApi gear,
        SpiritArtifactWishes pieces,LibraryArchive inventory)
    {
        this.nav=nav;this.dev=dev;this.inventory=inventory;
        owners=Read(session.GetService<ICompanionCollectionApi>());carry=Read(session.GetService<ICompanionCarryApi>());
        training=Read(session.GetService<ICompanionTrainingApi>());ranks=Read(session.GetService<ICompanionAscensionApi>());
        equipment=new EquipmentBook(nav,owners,dev,gear,pieces);
    }
    private Dictionary<string,string> SpiritNames(IReadOnlyList<ArchiveLine>? fallback=null)
    {
        var read=owners.GetCollection(Collection);
        if(read.IsSuccess)return EquipmentBook.SpiritLabels(read.Value.Individuals.Where(x=>x.IsSettled));
        var map=new Dictionary<string,string>(StringComparer.Ordinal);
        if(fallback==null)return map;
        foreach(var group in fallback.GroupBy(x=>string.IsNullOrWhiteSpace(x.Name)?"未知精灵":x.Name,StringComparer.Ordinal))
        {
            var ordered=group.OrderBy(x=>x.Key,StringComparer.Ordinal).ToArray();
            if(ordered.Length==1)map[ordered[0].Key]=group.Key;
            else for(int i=0;i<ordered.Length;i++)map[ordered[i].Key]=group.Key+" #"+(i+1);
        }
        return map;
    }
    private string SpiritDisplay(ArchiveLine row,IReadOnlyList<ArchiveLine>? fallback=null)
    {
        if(SpiritNames(fallback).TryGetValue(row.Key,out var name)&&!name.StartsWith("未知精灵",StringComparison.Ordinal))
            return name;
        return string.IsNullOrWhiteSpace(row.Name)?"未知精灵":row.Name;
    }
    public override LibraryArchive Source(string id,LibraryArchive primary)=>id=="Inventory"?inventory:primary;
    public override void Bind(ArchiveSpread page)
    {
        bool warehouse=page.Chapter=="Inventory";
        var filters=page.Filters;
        page.Tool(filters.Count==0?"组合筛选":"筛选 · "+filters.Count,()=>Filters(page.Records,filters));
        if(warehouse){equipment.Bind(page);return;}
        var row=page.Selected;
        string displayName=row==null?"":SpiritDisplay(row,page.Records);
        string Field(string key)=>page.Details?.Fields.GetValueOrDefault(key,"—")??"—";
        page.Text("Right/Name",displayName);
        page.Text("Right/Level",row==null?"":"Lv. "+row.Facets["等级"]+"　"+row.Facets["星级"]+" 星");
        if(page.Chapter!="Collection")
        {
            page.Text("Left/Focus",displayName);page.Text("Left/Count","共 "+page.Records.Count+" 只");
        }
        if(page.Chapter!="Formation")page.Portrait("Right/Showcase/Body",row,true);
        if(page.Chapter=="Training")
        {
            foreach(string field in "Experience Aptitude Origin0 Origin1 Origin2 Origin3 Skill0/Name Skill1/Name Skill2/Name Passive Element".Split(' '))
                page.Text("Right/"+field,Field(field));
            page.Button("Right/Manage",row==null?null:()=>Train(row),"成长与装配");
            page.Button("Right/Ascend",row==null?null:()=>Ascend(row,page.Records));
            if(row!=null){page.Tool("本源分配",()=>Origins(row));page.Tool("意图与被动",()=>Abilities(nav,training,row.Key,displayName,row.Facets.GetValueOrDefault("锁定","未锁定")));}
        }
        else
        {
            foreach(string field in new[]{"Health","Attack","Armor"})page.Text("Right/"+field,Field(field));
            Roster(page);
            if(page.Chapter=="Collection")
            {
                page.Button("Right/Train",row==null?null:()=>nav.Open("Training",shortcut:true));
                page.Button("Right/Change",row==null?null:()=>nav.Open("Inventory",row.Key,0,true));
                for(int i=0;i<SpiritArchive.Slots.Length;i++)
                {
                    int part=i+1;string path="Right/Worn/Part"+i;
                    var icon=page.Details?.Icons.ElementAtOrDefault(i);
                    page.Text(path+"/Symbol",page.Details?.Fields.GetValueOrDefault("Worn"+i,SpiritArchive.Parts[i])??SpiritArchive.Parts[i]);
                    page.Image(path+"/Icon",icon);page.Fallback(path+"/Icon",path+"/Symbol");
                    page.Button(path,row==null?null:()=>nav.Open("Inventory",row.Key,part,true));
                }
                if(row!=null)
                {
                    page.Tool("详细属性",()=>Profile(row));
                    page.Tool("调整编队",()=>nav.Open("Formation",shortcut:true));
                    var hint=new HoverTable(displayName,new[]{"属性","未穿戴","装备影响","出战值"},
                        new[]{"生命","攻击","护甲","速度","能量","魔力","精神","幸运","感知"}.Where(k=>Field(k+".total")!="—")
                            .Select(k=>new[]{k,Field(k+".base"),Field(k+".gear"),Field(k+".total")}));
                    foreach(string key in new[]{"Health","Attack","Armor"})page.Hint("Right/"+key,hint);
                    page.Hint("Right/Name",hint);
                }
            }
        }
        if(row!=null&&page.Chapter!="Formation")
            page.Tool(row.Facets["锁定"]=="已锁定"?"解除锁定":"锁定个体",()=>ToggleLock(row));
    }
    private void Filters(IReadOnlyList<ArchiveLine> rows,IReadOnlyDictionary<string,string> current)
    {
        var draft=new Dictionary<string,string>(current);
        var fields=rows.SelectMany(r=>r.Facets.Keys).Distinct().ToArray();
        string key=fields.FirstOrDefault()??"";int page=0;
        nav.Sheet(()=>{
            var s=new ArchiveSheet("组合筛选","选择条件");
            s.Left.Button("应用筛选",()=>nav.Refine(draft));
            s.Left.Button("清空组合条件",()=>{draft.Clear();nav.Refresh();});
            foreach(var k in fields)s.Left.Button(k+"　"+draft.GetValueOrDefault(k,"全部"),()=>{key=k;page=0;nav.Refresh();});
            s.Right.Text(key);
            s.Right.Button("全部",()=>{draft.Remove(key);nav.Refresh();});
            var values=rows.Select(r=>r.Facets.GetValueOrDefault(key,"")).Where(x=>x.Length!=0).Distinct()
                .OrderBy(x=>int.TryParse(x,out var n)?n:int.MaxValue).ThenBy(x=>x).ToArray();
            Pages(s.Right,values,ref page,n=>{page=n;nav.Refresh();},v=>s.Right.Button(v,()=>{draft[key]=v;nav.Refresh();}));
            return s;
        });
    }
    private void Roster(ArchiveSpread p)
    {
        bool formation=p.Chapter=="Formation";
        var result=carry.GetRoster(Collection,null);
        var roster=result.IsSuccess?result.Value:null;
        var rawSlots=roster?.Slots;
        var slots=rawSlots?.ToArray()??Array.Empty<string?>();
        string? selected=p.Selected?.Key;
        var names=SpiritNames(p.Records);
        string Name(string? key)=>key==null?"空位":names.GetValueOrDefault(key,"来源不可用");
        void Save(string?[] updated)=>nav.Finish(carry.SetRoster(Collection,null,roster!.Revision,updated,Intent()),"默认编队已保存，已有冒险的携带队保持不变。");
        void Place(string key,int to)
        {
            if(roster==null||to>=slots.Length)return;
            var updated=slots.ToArray();int from=Array.IndexOf(updated,key);
            if(from>=0)updated[from]=updated[to];
            updated[to]=key;Save(updated);
        }
        for(int i=0;i<6;i++)
        {
            int slot=i;string? id=slots.ElementAtOrDefault(i);var member=p.Records.FirstOrDefault(x=>x.Key==id);
            string path=formation?"Right/Roster/Position"+i+"/Slot":"Left/Roster/Slot"+i;
            p.Show(path+"/Empty",id==null);p.Show(path+"/Filled",id!=null);
            p.Portrait(path+"/Filled/Portrait",member);p.Text(path+"/Filled/Fallback",Name(id));p.Fallback(path+"/Filled/Portrait",path+"/Filled/Fallback");
            if(formation)
            {
                p.Text("Right/Roster/Position"+i+"/Name",(i+1)+"　"+Name(id));
                p.Drag(path,"default",id??"",key=>{if(key.Length!=0)Place(key,slot);});
            }
            p.Button(path,id!=null?()=>nav.Select(id):formation&&selected!=null&&roster!=null&&slot<slots.Length?()=>Place(selected,slot):null,write:id==null);
        }
        if(!formation)return;
        int pos=Array.IndexOf(slots,selected);
        p.Text("Right/Capacity",slots.Count(x=>x!=null)+" / "+slots.Length);
        p.Text("Right/Position",!result.IsSuccess?result.Error.Message:selected==null?"":pos<0?"未加入默认编队":"第 "+(pos+1)+" 位　·　可拖动交换");
        p.Button("Right/Swap",selected==null||roster==null?null:()=>nav.Sheet(()=>{
            var s=new ArchiveSheet("默认编队",Name(selected));
            s.Right.Text("选择目标位置。队内成员交换位置，从仓库加入会替换原成员。已有冒险不受影响。");
            for(int i=0;i<slots.Length;i++){int index=i;s.Left.Button((i+1)+"　"+Name(slots[i]),()=>Place(selected,index),true);}
            return s;
        }),pos<0?"加入编队":"调整位置");
        p.Button("Right/Leave",selected==null||pos<0?null:()=>Save(slots.Select(x=>x==selected?null:x).ToArray()),write:true);
    }
}
