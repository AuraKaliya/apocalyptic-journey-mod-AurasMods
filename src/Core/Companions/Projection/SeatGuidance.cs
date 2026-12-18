#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Combat.Cards;
using Aura.Core.Combat.Careers;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private static RolePhysical SeatSample(string id,DataConfig data,IEnumerable<string> tags,string attachment,int? fixedCost,IEnumerable<string> once)=>new()
    {
        Id=id,Definition=data.data["Id"],Values=StateOf(data),Tags=tags.ToArray(),Once=once.Intersect(tags).ToArray(),Attachment=attachment,
        BaseCost=RoleInteger(data.data,"Expend"),FixedCost=fixedCost
    };

    private static void BindSeatGuidance(CareerRuleService.ActorCardFrame frame,RoleProgramFrame original)
    {
        var deck=original.Deck;
        RolePhysical? Sample(string id)
        {
            var source=deck.Hand.Concat(deck.Draw).Concat(deck.Discard).SingleOrDefault(c=>c.VirtualId==id);
            return source?.Config==null?null:SeatSample(id,source.Config,source.Tags,source.Attachment,source.FixedCost,source.OnceTags.Except(source.InstanceTags));
        }
        CareerCardSnapshot? Snapshot(RolePhysical? saved)=>saved==null?null:new CareerCardSnapshot(saved.Definition,saved.Id,saved.Tags){State=saved};
        frame.Sample=id=>Snapshot(Sample(id));
        frame.Stored=()=>Snapshot(deck.State.Guide);
        frame.Store=value=>deck.State.Guide=value==null?null:(RolePhysical)value.State!;
        var pending=new Dictionary<string,RolePhysical>(StringComparer.Ordinal);
        frame.Create=snapshot=>
        {
            if(!ReferenceEquals(snapshot.State,deck.State.Guide)||snapshot.State is not RolePhysical source)return null;
            var id=Hash(deck.Token,"copy",Invariant(++deck.Attempts));
            pending.Add(id,new RolePhysical{Definition=source.Definition,Id=id,BaseCost=source.BaseCost,
                Attachment=source.Attachment,Values=new(source.Values,StringComparer.Ordinal),Tags=source.Tags.ToArray(),Once=source.Once.ToArray()});
            return id;
        };
        frame.Cost=(id,amount)=>
        {
            if(pending.TryGetValue(id,out var copy)){copy.FixedCost=amount;return;}
            var existing=deck.Hand.Concat(deck.Draw).Concat(deck.Discard).SingleOrDefault(c=>c.VirtualId==id);
            if(!frame.Live()||existing==null)throw new InvalidOperationException("费用修改的原实牌已离开投影牌区。");
            existing.FixedCost=amount;deck.Revision++;
        };
        frame.Marks=id=>Array.AsReadOnly(pending[id].Tags);
        frame.Tag=(id,tag)=>pending[id].Tags=pending[id].Tags.Append(tag).Distinct(StringComparer.Ordinal).ToArray();
        frame.Forget=id=>pending.Remove(id);
        frame.Obtain=(id,isCopy)=>
        {
            if(!frame.Live())throw new InvalidOperationException("原队友已离场。");
            string definition=isCopy?pending[id].Definition:id;
            var card=isCopy?pending[id]:new RolePhysical{Definition=id,Id=Hash(deck.Token,"plain",Invariant(++deck.Attempts)),
                BaseCost=RoleInteger(GameConfigManager.Instance.AllowedRow(DataType.Card,id)??throw new InvalidOperationException("原始牌不可用。"),"Expend")};
            if(isCopy)pending.Remove(id);
            var granted=MaterializeSeatCard(deck,card,null,snapshot:isCopy);
            bool enters=deck.Hand.Count<deck.State.HandLimit;
            if(enters)deck.Hand.Add(granted);else deck.Draw.Add(granted);
            deck.Revision++;
            if(enters)original.Entered(granted);else original.Obtained(granted);
            return new CareerCardGrant(definition,granted.VirtualId,enters?CareerCardGrantState.Entered:
                CareerCardGrantState.ReturnedToPile,enters?CardZone.Hand:CardZone.DrawPile,"");
        };
    }
}
