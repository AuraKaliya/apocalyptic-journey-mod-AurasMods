using System;
using Aura.Core.Api.GUI;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Companions;

/// <summary>Read the settled index once per collection change. Details resolve only for the selected identity.</summary>
internal static class SpiritArchive
{
    private const string Collection="Terrias/Spirits";
    internal static readonly string[] Slots={"flower","plume","sands","goblet","circlet"};
    internal static readonly string[] Parts={"花","羽","沙","杯","冠"};
    internal static Result<Unit> Register(ICoreSession session,ICompanionDevelopmentApi dev,
        ICompanionEquipmentApi gear,SpiritArtifactWishes pieces)
    {
        var archives=session.GetService<ILibraryArchiveApi>();
        var collection=session.GetService<ICompanionIndexApi>();
        if(!archives.IsSuccess)return Result<Unit>.Failure(archives.Error);
        if(!collection.IsSuccess)return Result<Unit>.Failure(collection.Error);
        var gui=session.GetService<IGuiApi>();
        if(!gui.IsSuccess)return Result<Unit>.Failure(gui.Error);
        var summary=gui.Value.Publish(new GuiComponentSpec("Spirit.SummaryCard",new Version(1,0),ComponentVisibility.Public,
            "spiritarchive.bundle","Assets/Terrias/GUI/LibraryBook/Prefabs/SpiritSummary.prefab","Name","Details"));
        if(!summary.IsSuccess)return Result<Unit>.Failure(summary.Error);
        var shelf=new LibraryArchive("Artifacts","全局仓库","搜索圣遗物",
            new[]{"全部部位"}.Concat(Parts),new[]{"默认顺序","等级降序","品质降序","名称顺序"},
            ()=>Inventory(gear,dev,pieces,collection.Value));
        var book=new ArchiveBook("spiritarchive.bundle","Assets/Terrias/GUI/LibraryBook/Prefabs/SpiritArchive.prefab",
            new[]{"Collection","Training","Inventory","Formation"},order:0)
            .WithPages(nav=>new SpiritPages(nav,session,dev,gear,pieces,shelf),Terrias.Presentation.BookActions.OperationPrefab);
        return archives.Value.Register(new LibraryArchive("Spirits","精灵档案","搜索精灵",
            new[]{"全部精灵","已编队","未编队"},new[]{"默认顺序","等级降序","等级升序","名称顺序","星级降序","资质降序"},()=>
            {
                var read=collection.Value is ICompanionProfileIndexApi profiles?profiles.ReadProfiles(Collection,"Terrias/SpiritForm"):collection.Value.ReadIndex(Collection);
                if(!read.IsSuccess)return Result<ArchiveQuery>.Failure(read.Error);
                var rows=read.Value.Select(c=>new ArchiveLine(c.Id,c.Name,c.Name+"  "+Level(c.Level)+(c.Rank.HasValue?"  "+c.Rank+"★":"")+(c.DefaultSlot.HasValue?"  编队":"")+(c.Locked?" · 锁":""),c.Variant,c.DefaultSlot,null,
                    ()=>Profile(c,dev,pieces)).WithAppearance(
                        new CharacterAppearance(c.Species,ResourceUse.SpiritAvatar,form:c.Variant,animation:c.Animation),
                        new CharacterAppearance(c.Species,ResourceUse.SpiritPortrait,AppearanceMotion.Frames,c.Variant,c.Animation))
                    .WithFacets(new Dictionary<string,string>{
                        ["种族"]=c.Species,["变体"]=c.Variant,["元素"]=Element(c.Element),["星级"]=c.Rank?.ToString()??"—",
                        ["等级"]=c.Level?.ToString()??"—",["资质"]=c.Aptitude?.ToString()??"—",["锁定"]=c.Locked?"已锁定":"未锁定",
                        ["装备"]=c.Equipped?"已穿戴":"未穿戴",["编队"]=c.DefaultSlot.HasValue?"已编队":"未编队"})).ToDictionary(row=>row.Key,StringComparer.Ordinal);
                return Result<ArchiveQuery>.Success((text,filter,sort)=>
                {
                    string key=text.Trim();
                    var matches=read.Value.Where(c=>(filter==0 || (filter==1)==c.DefaultSlot.HasValue) &&
                        (Match(c.Name,key)||Match(c.Species,key)||Match(c.Variant,key)||Match(Element(c.Element),key)||Match(c.Id,key)));
                    var order=sort switch
                    {
                        1=>matches.OrderByDescending(c=>c.Level),
                        2=>matches.OrderBy(c=>c.Level??int.MaxValue),
                        3=>matches.OrderBy(c=>c.Name,StringComparer.CurrentCulture),
                        4=>matches.OrderByDescending(c=>c.Rank),5=>matches.OrderByDescending(c=>c.Aptitude),
                        _=>matches.OrderBy(c=>c.Species,StringComparer.Ordinal)
                    };
                    return order.ThenBy(c=>c.Id,StringComparer.Ordinal).Select(c=>rows[c.Id]).ToArray();
                });
            },book));
    }

    internal static bool Match(string value,string key)=>value.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0;
    private static string Level(int? n)=>n.HasValue?"Lv. "+n:"资料暂缺";
    internal static string Element(string key)=>key switch
    {"pyro"=>"火","cryo"=>"冰","hydro"=>"水","anemo"=>"风","geo"=>"岩","dendro"=>"草","electro"=>"雷",_=>"—"};

    private static ArchiveDetails Profile(CompanionIndexEntry row,ICompanionDevelopmentApi dev,SpiritArtifactWishes pieces)
    {
        var values=new Dictionary<string,string>();
        var icons=new string?[5];
        var next=dev.PreviewLoadout(Collection,row.Id,"Terrias/SpiritForm");
        if(!next.IsSuccess)
        {
            values["Experience"]="培养资料暂缺";
            return new ArchiveDetails(values,icons);
        }
        var view=next.Value;
        values["Health"]=view.Attributes.Health.ToString();
        values["Attack"]=view.Attributes.Attack.ToString();
        values["Armor"]=view.Attributes.Defense.ToString();
        if(view.Growth is CompanionGrowthSnapshot g)
        {
            values["Experience"]="经验    "+(g.NextLevelExperience==0?"已满":g.Experience+" / "+g.NextLevelExperience);
            values["Aptitude"]="资质    "+g.Aptitude;
            values["Origin0"]="魔力   "+g.Origins.Magic;
            values["Origin1"]="精神   "+g.Origins.Spirit;
            values["Origin2"]="幸运   "+g.Origins.Luck;
            values["Origin3"]="感知   "+g.Origins.Perception;
        }
        if(view.Abilities is CompanionTrainingView a)
        {
            string Label(string key)=>a.Abilities.FirstOrDefault(x=>x.Id==key)?.Name??"—";
            values["Element"]="元素    "+Element(a.Element);
            values["Passive"]="被动    "+Label(a.Passive);
            for(int n=0;n<3;n++)values["Skill"+n+"/Name"]=n<a.EquippedIntents.Count?Label(a.EquippedIntents[n]):"空位";
        }
        if(dev is IEquipmentChangeApi changes)
        {
            var basis=changes.PreviewUnequipped(Collection,"Terrias/SpiritForm",row.Id);
            if(basis.IsSuccess)foreach(var (label,before,b) in EquipmentBook.Compare(basis.Value,view))
            {
                values[label+".base"]=before.ToString();values[label+".gear"]=(b-before).ToString("+0;-0;0");values[label+".total"]=b.ToString();
            }
        }
        var rules=dev.GetRules(Collection);
        foreach(var equip in view.WornInstances)
        {
            var piece=pieces.Piece(equip.Rule);
            var rule=rules.IsSuccess?rules.Value.FirstOrDefault(x=>x.Id==equip.Rule)?.Rule:null;
            int n=Array.IndexOf(Slots,piece?.Slot??rule?.Slot??"");
            if(n<0)continue;
            icons[n]=piece?.IconPath;
            values["Worn"+n]=(piece?.Name??rule?.Name??"已穿戴")+"\n+"+equip.Level;
        }
        return new ArchiveDetails(values,icons);
    }

    internal static string FixedStats(CompanionRule rule,int level)
    {
        var a=rule.Attributes;
        return string.Join("　",new[]{("生命",a.Health),("攻击",a.Attack),("护甲",a.Defense),("行动",a.Actions)}
            .Where(x=>x.Item2!=0).Select(x=>x.Item1+" +"+x.Item2*level));
    }
    private static Result<ArchiveQuery> Inventory(ICompanionEquipmentApi gear,ICompanionDevelopmentApi dev,
        SpiritArtifactWishes pieces,ICompanionIndexApi collection)
    {
        var store=gear.GetInventory(Collection);
        if(!store.IsSuccess)return Result<ArchiveQuery>.Failure(store.Error);
        var index=collection.ReadIndex(Collection);
        var wearers=index.IsSuccess?index.Value.ToDictionary(c=>c.Id,c=>c.Name):new Dictionary<string,string>();
        var rules=dev.GetRules(Collection);
        var equipment=rules.IsSuccess?rules.Value.Where(r=>r.Rule.Kind==CompanionRuleKind.Equipment)
            .ToDictionary(r=>r.Id,r=>r.Rule):new Dictionary<string,CompanionRule>();
        var entries=store.Value.Items.Select(item=>
        {
            var e=item.Equipment;
            var piece=pieces.Piece(e.Rule);
            equipment.TryGetValue(e.Rule,out var rule);
            string ownerName=e.EquippedBy!=null&&wearers.TryGetValue(e.EquippedBy,out var owner)?owner:"";
            string name=piece?.Name??rule?.Name??"失去来源的圣遗物";
            int part=Array.IndexOf(Slots,piece?.Slot??rule?.Slot??"");
            string set=piece!=null?pieces.SetName(piece.Set):rule?.Set=="Terrias/Tenacity"?"千岩牢固":"—";
            ArchiveDetails Describe()
            {
                var values=new Dictionary<string,string>();
                values["Quality"]=(part>=0?Parts[part]:"—")+"    ·    "+item.Grade+" 星    ·    "+Level(e.Level);
                values["Wearer"]="穿戴者    "+(string.IsNullOrEmpty(e.EquippedBy)?"未穿戴":
                    wearers.TryGetValue(e.EquippedBy!,out var wearer)?wearer:"资料暂缺");
                values["Set"]=set;
                values["Preset"]=item.Presets.Count==0?"未加入预设":string.Join("、",item.Presets);
                for(int i=0;i<Math.Min(5,item.Stats.Count);i++)
                {
                    var stat=item.Stats[i];
                    values[i==0?"Primary":"Extra"+(i-1)]=SpiritArtifactWishes.StatName(stat.Stat)+"    + "+stat.Amount;
                }
                if(item.Stats.Count==0&&rule!=null)values["Primary"]=FixedStats(rule,e.Level);
                if(item.UnavailableReason!=null)values["Primary"]="资料暂缺";
                return new ArchiveDetails(values);
            }
            var line=new ArchiveLine(e.Id,name,item.Grade+"★  +"+e.Level+(item.Locked?" · 锁":"")+(e.EquippedBy==null?"":" · "+ownerName),
                part>=0?Parts[part]:"",null,piece?.IconPath,Describe).WithFacets(new Dictionary<string,string>{
                    ["套装"]=set,["部位"]=part>=0?Parts[part]:"—",["品质"]=item.Grade.ToString(),["等级"]=e.Level.ToString(),
                    ["锁定"]=item.Locked?"已锁定":"未锁定",["穿戴"]=e.EquippedBy==null?"未穿戴":"已穿戴",["穿戴者"]=ownerName});
            return (line,part,e.Level,item.Grade,set);
        }).ToArray();
        return Result<ArchiveQuery>.Success((text,filter,sort)=>
        {
            var key=text.Trim();
            var matches=entries.Where(x=>(filter==0||x.part==filter-1) &&
                (Match(x.line.Name,key)||Match(x.line.Key,key)||Match(x.set,key)||Match(x.line.Note,key)||Match(x.line.Facets["穿戴者"],key)));
            var ordered=sort switch
            {
                1=>matches.OrderByDescending(x=>x.Level),
                2=>matches.OrderByDescending(x=>x.Grade),
                3=>matches.OrderBy(x=>x.line.Name,StringComparer.CurrentCulture),
                _=>matches.OrderBy(x=>x.part)
            };
            return ordered.ThenBy(x=>x.line.Key,StringComparer.Ordinal).Select(x=>x.line).ToArray();
        });
    }
}
