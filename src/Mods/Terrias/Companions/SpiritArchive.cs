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
        SpiritArtifactWishes pieces,Func<Result<Unit>> open,Func<bool> shown,Action dismiss)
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
        var book=new ArchiveBook("spiritwarehouse.bundle","Assets/Terrias/GUI/SpiritWarehouse/SpiritWarehouse.prefab",
            new[]{"Collection","Training","Inventory","Formation"})
            .WithHousePanel(open,shown,dismiss).AtHouse(CompanionEntrances.Keeper);
        return archives.Value.Register(new LibraryArchive("Spirits",CompanionEntrances.Warehouse,"搜索精灵",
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
            if(basis.IsSuccess)foreach(var (label,before,b) in SpiritArchive.Compare(basis.Value,view))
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

    internal static string FixedStats(CompanionRule rule,int level)
    {
        var a=rule.Attributes;
        return string.Join("　",new[]{("生命",a.Health),("攻击",a.Attack),("护甲",a.Defense),("行动",a.Actions)}
            .Where(x=>x.Item2!=0).Select(x=>x.Item1+" +"+x.Item2*level));
    }
}
