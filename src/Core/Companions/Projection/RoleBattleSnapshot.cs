#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Cards;
using Aura.Core.Combat.Careers;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    // The paid identity is immutable. Capture changing values once at the successful
    // effect boundary. Never serialize native instances, code, or a pending request.
    private sealed class RoleBattleSnapshot
    {
        public int Strength;
        public List<RolePriceChange> Prices=new();
        public Dictionary<string,SeatFace> OtherCareers=new(StringComparer.Ordinal);
        public int MoneyMultiplier=100;
        public int Energy,Maximum,Gold,HandLimit,Health,MaxHealth,Defense;
        public float RoundCard=4,RetainCard,BurnCount;
        public Dictionary<string,int> Values=new(StringComparer.Ordinal);
        public Dictionary<string,string> Text=new(StringComparer.Ordinal);
        public RolePhysical? Guide;
        public List<RolePhysical> Cards=new();
        public List<RoleAsset> Blessings=new(),Relics=new();
        public List<CareerBuffImage> Buffs=new();
        public Dictionary<string,int> Cooldowns=new(StringComparer.Ordinal);
    }
    private sealed class RolePriceChange
    {
        public string Provider="",LocalId="",Definition="";
        public int Add;
    }
    private class RoleAsset
    {
        public string Definition="";
        public Dictionary<string,string> Values=new(StringComparer.Ordinal);
    }
    private sealed class RolePhysical:RoleAsset
    {
        public string Id="",Attachment="";
        public string[] Tags=Array.Empty<string>();
        public string[] Once=Array.Empty<string>();
        public int? FixedCost;
        public int Position,BaseCost;
        public CardZone Zone;
    }
    private static Dictionary<string,string> StateOf(DataConfig data)=>
        data.Vars.Where(v=>StateKey(v.Key,v.Value)&&v.Value!=null).ToDictionary(v=>v.Key,v=>v.Value,StringComparer.Ordinal);
    private static bool StateKey(string key,string? value)=>StateKey(key)||key=="BaseScript"&&
        value is "AttackCardItem" or "CommonCardItem";
    private static bool StateKey(string key)=>!key.Contains("Script",StringComparison.OrdinalIgnoreCase)&&
        key is not ("Id" or "InstanceID" or "RawData")&&!key.StartsWith("__",StringComparison.Ordinal);
    private static RoleAsset Asset(DataConfig item)=>new(){Definition=item.data["Id"],Values=StateOf(item)};
    private RoleBattleSnapshot CaptureBattle(ScopeRef battle,OwnerRef owner,LocalRoleCard entry)
    {
        if(cards?.Source is not NativeCombatCards source||!ReferenceEquals(entry.Owner,RoleTable.Instance)||
           !ReferenceEquals(entry.Body,FightPlayer.Instance?.Status)||!ReferenceEquals(entry.Fight,FightManager.Instance))
            throw new InvalidOperationException("召唤者已离开原战斗。");
        var board=source.Read(owner);
        var role=entry.Owner;
        var state=new RoleBattleSnapshot{Energy=board.Energy,Maximum=FightPlayer.Instance.MaxPowerCount,
            RoundCard=entry.Body.dynamicVariables.GetValueOrDefault("RoundCard",4f),
            RetainCard=entry.Body.dynamicVariables.GetValueOrDefault("RetainCard",0f),
            BurnCount=entry.Body.dynamicVariables.GetValueOrDefault("BurnCount",0f),
            Gold=role.Money,MoneyMultiplier=role.MoneyMultiplier,HandLimit=board.Capacity,Health=entry.Body.CurHp,MaxHealth=entry.Body.MaxHp,Defense=entry.Body.Defend,
            Blessings=role.blessingConfigs.Select(Asset).ToList(),Relics=role.relicList.Select(Asset).ToList(),
            Buffs=NativeCareerStatusImage.CaptureSeat(entry.Body,StateKey).Buffs.Values.ToList()};
        CareerScriptBridge.Current?.CopySeatState(entry.Input.Career,role,state.Values,state.Text,state.Cooldowns);
        if(CareerScriptBridge.Current is {} careers)
            foreach(string other in careers.OtherSeatCareers(entry.Input.Career))
            {
                var face=new SeatFace();
                careers.CopySeatState(other,role,face.Values,face.Text,face.Clock);
                state.OtherCareers.Add(other,face);
            }
        state.Strength=CareerRuleService.SeatStrength(role);
        foreach(var (provider,rule) in cards.BattleDefinitionAdds(owner))
            state.Prices.Add(new RolePriceChange{Provider=provider,LocalId=rule.LocalId,Definition=rule.Match!,Add=rule.Add});
        if(CareerScriptBridge.Current?.SeatGuidance(entry.Input.Career) is {} saved)
            state.Guide=SeatSample(saved.SourceInstance,saved.State,saved.Tags,saved.Enchant?.data.GetValueOrDefault("Id","")??"",null,saved.Once);
        foreach(var row in board.Cards.Where(r=>r.Zone is CardZone.Hand or CardZone.DrawPile or CardZone.Discard))
        {
            var item=source.OriginalPhysicalCard(row.Id)??throw new InvalidOperationException("召唤时的原牌已移动。");
            string attachment="";
            if(!string.IsNullOrEmpty(item.InstanceID)&&role.enchasedDict?.TryGetValue(item.InstanceID,out var ench)==true)
                attachment=ench.data["Id"];
            var values=StateOf(item);
            values.Remove(SeatFormKey);
            if(CareerScriptBridge.Current?.SeatFormTarget(battle,owner,row.Id,row.Definition) is {} form)
                values[SeatFormKey]=form;
            if(values.ContainsKey(SeatFormKey)||values.ContainsKey(SeatRoleKey))
                foreach(string label in SeatLabels)
                    if(item.data.TryGetValue(label,out var text))values[SeatLabelPrefix+label]=text;
            state.Cards.Add(new RolePhysical{Id=row.Id,Definition=row.Definition,Zone=row.Zone,Position=row.Position,
                Once=CareerScriptBridge.Current?.SeatSingleUseTags(battle,row.Id).Where(tag=>row.Tags.Contains(tag)).ToArray()??Array.Empty<string>(),
                BaseCost=RoleInteger(item.data,"Expend"),FixedCost=cards.SnapshotFixedCost(owner,row),Attachment=attachment,Tags=row.Tags.ToArray(),Values=values});
        }
        return state;
    }
    private static bool ValidBattle(RoleBattleSnapshot? value)
    {
        bool Data(IReadOnlyDictionary<string,string> vars)=>vars is {Count:<=256}&&vars.All(v=>v.Key.Length<=256&&StateKey(v.Key,v.Value)&&v.Value is {Length:<=16384});
        bool Installed(string id,DataType type)=>!string.IsNullOrWhiteSpace(id)&&GameConfigManager.Instance.AllowedRow(type,id)!=null;
        return value!=null&&value.Health>0&&value.MaxHealth>=value.Health&&value.Defense>=0&&value.Energy>=0&&value.Maximum>=0&&value.HandLimit is >=0 and <=512&&value.Gold>=0&&
            float.IsFinite(value.RoundCard)&&float.IsFinite(value.RetainCard)&&float.IsFinite(value.BurnCount)&&
            value.Strength>=0&&value.Prices is {Count:<=512}&&value.Prices.All(c=>c!=null&&c.Provider is {Length:>0 and <=256}&&
                c.LocalId is {Length:>0 and <=256}&&Installed(c.Definition,DataType.Card))&&
            value.Prices.Select(c=>(c.Provider,c.LocalId)).Distinct().Count()==value.Prices.Count&&
            value.OtherCareers is {Count:<=128}&&value.OtherCareers.All(p=>Installed(p.Key,DataType.Career)&&
                p.Value is {Initialized:false,Guide:null,Values.Count:<=4096,Text.Count:<=4096,Clock.Count:<=512}&&
                p.Value.Clock.Values.All(x=>x>=0))&&
            (value.Guide==null||Installed(value.Guide.Definition,DataType.Card)&&Data(value.Guide.Values)&&value.Guide.Tags is {Length:<=256}&&
                value.Guide.Tags.All(t=>t is {Length:<=256})&&value.Guide.Once is {Length:<=256}&&value.Guide.Once.All(value.Guide.Tags.Contains))&&
            value.Cards is {Count:<=512}&&value.Cards.Select(c=>c.Id).Distinct(StringComparer.Ordinal).Count()==value.Cards.Count&&
            value.Cards.GroupBy(c=>c.Zone).All(g=>g.Select(c=>c.Position).OrderBy(i=>i).SequenceEqual(Enumerable.Range(0,g.Count())))&&
            value.Cards.All(c=>c.Zone is CardZone.Hand or CardZone.DrawPile or CardZone.Discard&&c.Id.Length>0&&c.FixedCost is not <0&&
                c.Tags is {Length:<=256}&&c.Tags.All(t=>t is {Length:<=256})&&c.Once is {Length:<=256}&&c.Once.All(c.Tags.Contains)&&
                Data(c.Values)&&Installed(c.Definition,DataType.Card)&&
                (c.Attachment==""||Installed(c.Attachment,DataType.EnchTag)))&&
            value.Buffs is {Count:<=512}&&value.Buffs.All(b=>Installed(b.Id,DataType.Buff)&&(b.Level>0||b.Level==0&&NativeCareerStatusImage.MayKeepZero(b.Id))&&Data(b.Variables))&&
            value.Values is {Count:<=4096}&&value.Text is {Count:<=4096}&&value.Cooldowns is {Count:<=512}&&value.Relics is {Count:<=512}&&value.Blessings is {Count:<=512}&&
            value.Relics.Concat(value.Blessings).All(item=>!string.IsNullOrWhiteSpace(item.Definition)&&Data(item.Values));
    }
}
