using System;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Companions.Collection;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed partial class DevelopmentApi:IEquipmentChangeApi
    {
        public Result<CompanionLoadout> PreviewUnequipped(string collection,string deployment,string individual)=>Read(collection,d=>{
            var copy=new CompanionCollectionFile.Development((JObject)d.Body.DeepClone(),d.Revision);
            var body=copy.Settled(individual);
            if(!body.IsSuccess)return Result<CompanionLoadout>.Failure(body.Error);
            body.Value["equipment"]=new JObject();
            return world.Loadout(collection,actor.LocalPlayer,individual,deployment,copy);
        });

        public Result<EquipmentChange> PreviewEquipment(string collection,string deployment,string individual,string item,bool swap=false)
        {
            if(!Named(collection)||!Named(deployment)||!Named(individual)||!Named(item))
                return Fail<EquipmentChange>(CoreErrorCode.InvalidInput,"请选择有效的个体和装备。");
            return Read(collection,d=>ChangeGear(collection,deployment,individual,item,swap,
                new CompanionCollectionFile.Development((JObject)d.Body.DeepClone(),d.Revision)));
        }

        public Result<EquipmentChange> PreviewRemoval(string collection,string deployment,string individual,string item)
        {
            if(!Named(collection)||!Named(deployment)||!Named(individual)||!Named(item))
                return Fail<EquipmentChange>(CoreErrorCode.InvalidInput,"请选择有效的个体和装备。");
            return Read(collection,d=>ChangeGear(collection,deployment,individual,item,false,
                new CompanionCollectionFile.Development((JObject)d.Body.DeepClone(),d.Revision),removal:true));
        }

        private Result<EquipmentChange> ChangeGear(string collection,string deployment,string target,string item,bool swap,CompanionCollectionFile.Development d,bool removal=false)
        {
            Result<EquipmentChange> Invalid(string reason)=>Fail<EquipmentChange>(CoreErrorCode.Conflict,reason);
            if(d.Items[item] is not JObject piece)return Invalid("原装备已不在仓库中。");
            var rule=world.Rule(collection,(string)piece["rule"]!,CompanionRuleKind.Equipment);
            if(!rule.IsSuccess)return Result<EquipmentChange>.Failure(rule.Error);
            string slot=rule.Value.Rule.Slot!;
            string? source=(string?)piece["wearer"];
            if(removal?source!=target:source==target)return Invalid(removal?"原穿戴者已改变。":"已穿戴这一件装备。");
            Result<CompanionLoadout> ReadBody(string id)=>world.Loadout(collection,actor.LocalPlayer,id,deployment,d);
            var before=ReadBody(target);
            if(!before.IsSuccess)return Result<EquipmentChange>.Failure(before.Error);
            var dest=(JObject)d.Individuals[target]!;
            var slots=(JObject)dest["equipment"]!;
            string? displaced=(string?)slots[slot];
            if(removal)
            {
                if(displaced!=item||swap)return Invalid("待卸下的装备或部位已变化。");
                slots.Remove(slot);
                Detach(piece);
                dest["revision"]=checked((long)dest["revision"]!+1);
                var remainingGear=ReadBody(target);
                if(!remainingGear.IsSuccess)return Result<EquipmentChange>.Failure(remainingGear.Error);
                var proof=Hash(collection,actor.LocalPlayer.Id,deployment,Invariant(d.Revision),target,item,slot,"remove",
                    before.Value.Fingerprint,remainingGear.Value.Fingerprint);
                return Result<EquipmentChange>.Success(new EquipmentChange(collection,item,slot,false,d.Revision,
                    before.Value,remainingGear.Value,null,null,proof,removal:true));
            }
            if(swap&&(source==null||displaced==null))return Invalid("交换要求两位成员在同部位均有装备。");
            CompanionLoadout? from=null,remaining=null;
            if(source!=null)
            {
                var previous=ReadBody(source);
                if(!previous.IsSuccess)return Result<EquipmentChange>.Failure(previous.Error);
                from=previous.Value;
                var other=(JObject)d.Individuals[source]!;
                var worn=(JObject)other["equipment"]!;
                if((string?)worn[slot]!=item)return Invalid("原穿戴者已改变。");
                if(swap)worn[slot]=displaced;else worn.Remove(slot);
                other["revision"]=checked((long)other["revision"]!+1);
            }
            if(displaced!=null)
            {
                var old=(JObject)d.Items[displaced]!;
                if((string?)old["wearer"]!=target)return Invalid("目标部位已改变。");
                if(swap){old["wearer"]=source;old["revision"]=checked((long)old["revision"]!+1);}
                else Detach(old);
            }
            slots[slot]=item;piece["wearer"]=target;
            piece["revision"]=checked((long)piece["revision"]!+1);
            dest["revision"]=checked((long)dest["revision"]!+1);
            var after=ReadBody(target);
            if(!after.IsSuccess)return Result<EquipmentChange>.Failure(after.Error);
            if(source!=null)
            {
                var current=ReadBody(source);
                if(!current.IsSuccess)return Result<EquipmentChange>.Failure(current.Error);
                remaining=current.Value;
            }
            string signature=Hash(collection,actor.LocalPlayer.Id,deployment,Invariant(d.Revision),target,item,slot,swap?"swap":"move",
                source??"",displaced??"",before.Value.Fingerprint,after.Value.Fingerprint,from?.Fingerprint??"",remaining?.Fingerprint??"");
            return Result<EquipmentChange>.Success(new EquipmentChange(collection,item,slot,swap,d.Revision,before.Value,after.Value,from,remaining,signature));
        }

        public Result<CompanionDevelopmentReceipt> AcceptEquipment(EquipmentChange quote,string intent)
        {
            if(quote==null||!actor.LocalPlayer.Equals(quote.Before.Owner))
                return Fail<CompanionDevelopmentReceipt>(CoreErrorCode.NotAuthorized,"需要本人装备预览。");
            return Edit(quote.Collection,intent,"change-equipment",new JArray(quote.Signature),d=>{
                if(d.Revision!=quote.Revision.Value)return Fail<(string,long,long)>(CoreErrorCode.StaleRevision,"收藏已变化，请重新比较。");
                var change=ChangeGear(quote.Collection,quote.Before.DeploymentRule,quote.Before.Individual,quote.Item,quote.Swap,d,quote.Removal);
                if(!change.IsSuccess)return Result<(string,long,long)>.Failure(change.Error);
                if(change.Value.Signature!=quote.Signature)return Fail<(string,long,long)>(CoreErrorCode.StaleRevision,"装备或出战规则已变化，请重新比较。");
                return Change(quote.Before.Individual,change.Value.Before.IndividualRevision.Value,change.Value.After.IndividualRevision.Value);
            });
        }
    }
}
