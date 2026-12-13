using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Companions.Collection;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private void ApplyRosterTransfer(CompanionCollectionFile.Development d,CompanionRosterBootstrap r,CompanionRuleRegistration rule,string player,RosterTransfer x)
    {
        int capacity=collections!.CarryCapacity(r.Collection);
        if(x==null||x.GrantVersion<0||x.MaterialBalance<0||x.Pity<0||x.DefaultSlots.Count>capacity)
            throw new InvalidDataException("旧收藏的版本、资源或携带队长度无效。");
        var members=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var member in x.Members)
        {
            if(!Named(member.Uid)||member.Form==null)throw new InvalidDataException("旧个体缺少来源或身份。");
            string capture="import/"+Hash(member.Uid);var f=member.Form;
            var form=new JObject{["source"]=f.Source,["definition"]=f.Definition,["variant"]=f.Variant,["unit"]=f.OriginalUnit,["name"]=f.Name,
                ["description"]=f.Description,["animation"]=f.Animation,["hp"]=f.BaseHp,["attack"]=f.BaseAttack,["defense"]=f.BaseDefense,
                ["rarity"]=f.Rarity,["cards"]=new JArray(f.NativeCards)};
            if(!CompanionCollectionFile.MatchesForm(form,f.Definition,f.Variant,f.OriginalUnit))throw new InvalidDataException("旧原敌快照损坏 "+member.Uid);
            string id=AddRosterMember(d,player,r.Collection,capture,form);members.Add(member.Uid,id);
            var row=(JObject)d.Individuals[id]!;
            var species=ReadGrowth(row,id,rule);if(!species.IsSuccess)throw new InvalidDataException(species.Error.Message);
            row["growth"]=new JObject{[rule.Id]=new JObject{["profile"]=species.Value.Profile,["level"]=member.Level,["experience"]=member.Experience,["aptitude"]=member.Aptitude}};
            var checkedGrowth=ReadGrowth(row,id,rule);if(!checkedGrowth.IsSuccess)throw new InvalidDataException(checkedGrowth.Error.Message);
            row["legacyUid"]=member.Uid;
            row["legacyInstance"]=JObject.Parse(member.ComponentJson,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
        }
        var ids=ImportRosterGear(d,r,x,player);
        foreach(var member in x.Members)
            foreach(var slot in member.Equipped)
            {
                string uid=ids[slot.Value];var item=(JObject)d.Items[uid]!;
                if(item["wearer"]!=null||Rule(r.Collection,(string)item["rule"]!,CompanionRuleKind.Equipment).Value.Rule.Slot!=slot.Key)
                    throw new InvalidDataException("旧装备部位或穿戴者不一致 "+slot.Value);
                item["wearer"]=members[member.Uid];d.Individuals[members[member.Uid]]!["equipment"]![slot.Key]=uid;
            }
        if(x.DefaultSlots.Any(s=>s!=null))
        {
            var original=CompanionRosters.Roster(d.Body,capacity,null);
            for(int i=0;i<x.DefaultSlots.Count;i++)if(x.DefaultSlots[i] is string uid)
            {
                string who=members[uid];
                if(original[i]!.Type!=JTokenType.Null&&(string?)original[i]!=who)throw new InvalidDataException("旧队位与当前已编队个体冲突。");
                if(original.Values<string>().Contains(who,StringComparer.Ordinal))throw new InvalidDataException("旧队伍重复占用同一个体。");
                original[i]=who;
            }
        }
        if(x.Active!=null)
        {
            if(!x.DefaultSlots.Contains(x.Active))throw new InvalidDataException("旧首发精灵不在原默认队伍。");
            string selected=members[x.Active];
            if((string?)d.Body["defaultActive"] is string current&&current!=selected)throw new InvalidDataException("旧首发与本人已经设置的首发不同。");
            d.Body["defaultActive"]=selected;
        }
    }

    private Dictionary<string,string> ImportRosterGear(CompanionCollectionFile.Development d,CompanionRosterBootstrap r,RosterTransfer x,string player,bool settleExisting=false)
    {
        var ids=new Dictionary<string,string>(StringComparer.Ordinal);
        if(x.Equipment.Count==0&&x.Presets.Count==0&&x.MaterialBalance==0&&x.Pool==null&&x.TargetSet==null&&x.Pity==0&&!x.Guarantee)return ids;
        if(r.EquipmentCatalog==null||!draws.TryGetValue(r.EquipmentCatalog,out var catalog)||catalog.Registration.Definition.Collection!=r.Collection)
            throw new InvalidDataException("旧装备和祈愿需要原收藏的装备发布表。");
        var table=catalog.Registration;string material=table.Definition.Material;
        foreach(var piece in x.Equipment)
        {
            string uid=Hash(player,r.Collection,"original-equipment",piece.Uid);
            var def=table.Pieces.SingleOrDefault(p=>p.LocalId==piece.Definition&&p.Slot==piece.Slot);
            if(!Named(piece.Uid)||def==null||piece.Level<1||piece.Level>table.UpgradeCosts.Count+1||piece.Invested<0||piece.Rolls.Count!=piece.Level)
                throw new InvalidDataException("旧装备身份、词条或等级损坏 "+piece.Uid);
            string provider=r.EquipmentCatalog.Substring(0,r.EquipmentCatalog.IndexOf('/'));
            var item=new JObject{["rule"]=provider+"/"+def.LocalId,["origin"]="legacy/"+piece.Uid,["revision"]=1,["level"]=piece.Level,
                ["catalog"]=table.Id,["table"]=table.Definition.Table.Sha256,["locked"]=piece.Locked};
            Require(StampEquipment((string)item["rule"]!,item,piece.Grade));item["invested"]=piece.Invested;
            var rolls=new JArray();int index=0;
            foreach(var stat in piece.Rolls)
            {
                bool main=index++==0;
                if(!catalog.Ranges.TryGetValue((stat.Stat,piece.Grade,main),out var range)||stat.Amount<range.Min||stat.Amount>range.Max||
                    main&&!catalog.MainBySlot[def.Slot].Contains(stat.Stat,StringComparer.Ordinal))
                    throw new InvalidDataException("旧装备词条偏离原品级或部位 "+piece.Uid);
                rolls.Add(new JObject{["stat"]=stat.Stat,["value"]=stat.Amount});
            }
            item["affixes"]=rolls;ids.Add(piece.Uid,uid);d.Items.Add(uid,item);
        }
        if(d.Items.Count>catalog.Capacity)throw new InvalidDataException("导入后装备超出仓库容量。");
        foreach(var preset in x.Presets)
        {
            var items=preset.Value.Select(id=>ids[id]).ToArray();
            if(!Named(preset.Key,100)||d.Presets[preset.Key]!=null||items.Distinct(StringComparer.Ordinal).Count()!=items.Length)
                throw new InvalidDataException("旧装备预设冲突 "+preset.Key);
            d.Presets.Add(preset.Key,new JArray(items));
        }
        if(x.MaterialBalance>0)d.Materials[material]=checked(((long?)d.Materials[material]??0)+x.MaterialBalance);
        var state=WishState(d,table.Id);
        if(state.Count>0&&!settleExisting)throw new InvalidDataException("已有不同的祈愿记录，保留原收藏与钱包。");
        if(x.Pool!=null)state["pool"]=x.Pool;if(x.TargetSet!=null)state["target"]=x.TargetSet;
        if(x.Pity>=catalog.HardPity)throw new InvalidDataException("旧祈愿保底超出范围。");
        state["pity"]=x.Pity;state["guarantee"]=x.Guarantee;OriginSelection(catalog,state);
        return ids;
    }
}
