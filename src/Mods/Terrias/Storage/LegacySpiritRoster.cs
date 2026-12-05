using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;

namespace Terrias.Storage;

internal static partial class LegacyCollections
{
    private static readonly string[] ArtifactSlots={"flower","plume","sands","goblet","circlet"};
    private static string TypeOf(XElement e)=>(string?)e.Attribute("type")??"";
    private static string? LegacyText(XElement parent,string name)
    {
        var value=parent.Element(name);if(value==null||TypeOf(value)=="null")return null;
        if(TypeOf(value)!="string")throw new InvalidDataException("旧收藏文本字段损坏 "+name);
        return string.IsNullOrWhiteSpace(value.Value)?null:value.Value;
    }
    private static int LegacyNumber(XElement parent,string name,int fallback=0)
    {
        var value=parent.Element(name);if(value==null)return fallback;
        if(TypeOf(value)!="number"||!int.TryParse(value.Value,NumberStyles.Integer,CultureInfo.InvariantCulture,out int number))
            throw new InvalidDataException("旧收藏整数字段损坏 "+name);
        return number;
    }
    private static IEnumerable<XElement> Entries(XElement parent,string name)
    {
        var list=parent.Element(name);if(list==null)return Array.Empty<XElement>();
        if(TypeOf(list)!="array")throw new InvalidDataException("旧收藏列表损坏 "+name);
        return list.Elements();
    }
    private static Dictionary<string,string> Slots(XElement? value)
    {
        var result=new Dictionary<string,string>();if(value==null)return result;
        foreach(string slot in ArtifactSlots)
            if(LegacyText(value,char.ToUpperInvariant(slot[0])+slot.Substring(1)+"ArtifactUid") is string uid)result.Add(slot,uid);
        return result;
    }

    internal static Result<RosterTransfer> DecodeRoster(string original,Func<string,bool> paid)
    {
        try
        {
            var doc=Read(original);int version=LegacyNumber(doc,"Version");
            if(version<0||version>Current)return Result<RosterTransfer>.Failure(CoreErrorCode.UnsupportedVersion,"未知的精灵收藏版本 "+version);
            if(doc.Element("Instances")==null&&doc.Element("ArtifactInventory")==null&&doc.Element("ProcessedCaptureTokens")==null)
                throw new InvalidDataException("旧文件没有精灵收藏的历史字段。");
            if(version!=Current){var migrated=Migrate(original,version);if(!migrated.IsSuccess)return Result<RosterTransfer>.Failure(migrated.Error);doc=Read(migrated.Value);}
            if(doc.Element("Instances")==null)doc.Add(Value("Instances","array"));
            var valid=Validate(Write(doc));if(!valid.IsSuccess)return Result<RosterTransfer>.Failure(valid.Error);
            var transfer=new RosterTransfer{GrantVersion=LegacyNumber(doc,"InitialRosterGrantVersion"),Active=LegacyText(doc,"DefaultActiveSpiritUid")};
            foreach(var slot in Entries(doc,"DefaultPartySlots"))
            {
                if(TypeOf(slot)!="string"&&TypeOf(slot)!="null")throw new InvalidDataException("旧队位身份无效。");
                transfer.DefaultSlots.Add(string.IsNullOrWhiteSpace(slot.Value)?null:slot.Value);
            }
            foreach(var source in Entries(doc,"Instances"))
            {
                string uid=LegacyText(source.Element("Identity")!,"SpiritUid")!;
                var captured=source.Element("Source")!.Element("Capture")!;
                string enemy=LegacyText(captured,"EnemyId")!;
                string provider=LegacyText(captured,"SourceModId")??(enemy.StartsWith("enemy_",StringComparison.Ordinal)?"BaseGame":enemy.Split('_')[0]);
                if(string.Equals(provider,"base-game",StringComparison.OrdinalIgnoreCase))provider="BaseGame";
                var cards=Entries(captured,"SourceEnemyCardIds").Select(e=>TypeOf(e)=="string"?e.Value:throw new InvalidDataException("旧原敌卡类型无效。"));
                var growth=source.Element("Growth")!;
                var component=new XElement(source){Name="root"};
                var member=new RosterMember{Uid=uid,Level=LegacyNumber(growth,"Level",1),Experience=LegacyNumber(growth,"Experience"),Aptitude=LegacyNumber(growth,"Aptitude",60),
                    ComponentJson=Write(component),Form=new CapturedForm(provider,enemy,LegacyText(captured,"VariantId")??enemy,LegacyText(captured,"InstanceId")??("legacy/"+uid),
                        LegacyText(captured,"DisplayName")??enemy,LegacyText(captured,"Description")??"",LegacyText(captured,"AnimationPath")??"",
                        LegacyNumber(captured,"BaseHp"),LegacyNumber(captured,"BaseAttack"),LegacyNumber(captured,"BaseArmor"),LegacyNumber(captured,"Rarity"),cards)};
                foreach(var slot in Slots(source.Element("Equipment")?.Element("ArtifactLoadout")))member.Equipped.Add(slot.Key,slot.Value);
                transfer.Members.Add(member);
            }
            var gear=doc.Element("ArtifactInventory");
            if(gear!=null&&TypeOf(gear)!="null")
            {
                if(TypeOf(gear)!="object"||LegacyNumber(gear,"Version",1)!=1)throw new InvalidDataException("未知精灵装备仓库结构。");
                transfer.MaterialBalance=LegacyNumber(gear,"Essence");transfer.Pool=LegacyText(gear,"SelectedPoolId");transfer.TargetSet=LegacyText(gear,"TargetSetId");
                transfer.Pity=LegacyNumber(gear,"RarityPity");transfer.Guarantee=Fate(gear,"TargetFate");
                foreach(var piece in Entries(gear,"Artifacts"))transfer.Equipment.Add(Equipment(piece));
                foreach(var preset in Entries(gear,"Presets"))
                {
                    string name=LegacyText(preset,"Name")??LegacyText(preset,"PresetUid")??throw new InvalidDataException("旧装备预设缺少身份。");
                    if(transfer.Presets.ContainsKey(name))name+=" ("+(LegacyText(preset,"PresetUid")??throw new InvalidDataException("同名预设缺少原编号。"))+")";
                    transfer.Presets.Add(name,Slots(preset).Values.ToArray());
                }
                var pending=gear.Element("PreparedDraw");
                if(pending!=null&&TypeOf(pending)!="null")
                {
                    string token=LegacyText(pending,"Token")??throw new InvalidDataException("旧祈愿缺少原操作号。");
                    if(!Entries(gear,"ProcessedDrawTokens").Any(e=>e.Value==token))
                    {
                        var results=Entries(pending,"Results").Select(Equipment).ToArray();
                        if(results.Length!=10||LegacyNumber(pending,"TruthCost")!=160)throw new InvalidDataException("旧祈愿缺少十件原物或原价格不一致。");
                        transfer.PreparedDraw=new DeferredRosterDraw{Token=token,PreparationPath=new[]{"ArtifactInventory","PreparedDraw"},RevisionField="Revision",Pool=LegacyText(pending,"PoolId"),TargetSet=LegacyText(pending,"TargetSetId"),
                            Pity=LegacyNumber(pending,"ResultingRarityPity"),Guarantee=Fate(pending,"ResultingTargetFate")};
                        transfer.PreparedDraw.Equipment.AddRange(results);
                    }
                }
            }
            return Result<RosterTransfer>.Success(transfer);
        }
        catch(Exception ex){return Result<RosterTransfer>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
    }
    private static bool Fate(XElement source,string name)=>LegacyNumber(source,name) switch{0=>false,1=>true,_=>throw new InvalidDataException("旧祈愿定轨状态无效。")};
    private static RosterEquipment Equipment(XElement item)
    {
        if(TypeOf(item)!="object")throw new InvalidDataException("旧装备记录损坏。");
        var locked=item.Element("Locked");
        if(locked!=null&&TypeOf(locked)!="boolean")throw new InvalidDataException("旧装备锁定字段无效。");
        var piece=new RosterEquipment{Uid=LegacyText(item,"ArtifactUid")??"",Definition=LegacyText(item,"PieceId")??"",Slot=LegacyText(item,"SlotId")??"",
            Grade=LegacyNumber(item,"Rarity",1),Level=LegacyNumber(item,"Level",1),Invested=LegacyNumber(item,"InvestedEssence"),Locked=locked!=null&&bool.Parse(locked.Value)};
        var main=item.Element("MainStat")??throw new InvalidDataException("旧装备缺少主词条。");
        foreach(var roll in new[]{main}.Concat(Entries(item,"SubStatRolls")))
            piece.Rolls.Add(new EquipmentStatRoll(LegacyText(roll,"StatId")??"",LegacyNumber(roll,"Value")));
        return piece;
    }
}
