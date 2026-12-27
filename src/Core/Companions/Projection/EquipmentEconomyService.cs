using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Aura.Core.Companions.Collection;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        private sealed class EquipmentPolicy
        {
            internal EquipmentPolicyRegistration Handle;
            internal string Signature;
            internal readonly HashSet<SessionAccess> Holders=new HashSet<SessionAccess>();
            internal EquipmentPolicy(EquipmentEconomy spec,string signature,long revision)
            {Handle=new EquipmentPolicyRegistration(spec,revision);Signature=signature;}
        }
        private readonly Dictionary<string,EquipmentPolicy> economies=new Dictionary<string,EquipmentPolicy>(StringComparer.Ordinal);
        internal ICompanionEquipmentApi BindEquipment(SessionAccess actor)=>new DevelopmentApi(this,actor);
        private Result<EquipmentPolicyRegistration> DefineEconomy(SessionAccess actor,EquipmentEconomy value,EquipmentPolicyRegistration? previous)
        {
            var health=actor.CheckContentControl();if(!health.IsSuccess)return Result<EquipmentPolicyRegistration>.Failure(health.Error);
            if(value==null||!Named(value.EquipmentRule)||!developmentRules.TryGetValue(value.EquipmentRule,out var equipment)||
                equipment.Registration.Rule.Kind!=CompanionRuleKind.Equipment||!equipment.Holders.Contains(actor))
                return Fail<EquipmentPolicyRegistration>(CoreErrorCode.NotAuthorized,"只有登记该装备规则的提供者可以设置强化和分解规则。");
            if(!Named(value.Material)||!value.Material.StartsWith(actor.Provider.Value+"/",StringComparison.Ordinal)||
                equipment.Registration.Rule.EquipmentMaterial!=value.Material||
                value.RefundPercent<0||value.RefundPercent>100||value.BaseReturn.Count==0||value.BaseReturn.Count>100||
                !value.BaseReturn.ContainsKey(value.DefaultGrade)||value.BaseReturn.Any(p=>p.Key<1||p.Value<0)||
                value.UpgradeCosts.Count!=equipment.Registration.Rule.MaximumLevel-1||value.UpgradeCosts.Any(v=>v<0))
                return Fail<EquipmentPolicyRegistration>(CoreErrorCode.InvalidInput,"请提供具名材料、每个品级的分解值、每次强化费用及有效返还比例。");
            string signature=Hash(value.EquipmentRule,value.Material,Invariant(value.DefaultGrade),Invariant(value.RefundPercent),
                string.Join("/",value.BaseReturn.OrderBy(p=>p.Key).Select(p=>Invariant(p.Key)+"="+Invariant(p.Value))),
                string.Join("/",value.UpgradeCosts.Select(v=>Invariant(v))));
            economies.TryGetValue(value.EquipmentRule,out var row);
            if(previous!=null&&(row==null||!ReferenceEquals(row.Handle,previous)||!row.Holders.Contains(actor)))
                return Fail<EquipmentPolicyRegistration>(CoreErrorCode.StaleRevision,"该规则已换版，请重新取得所有权及当前修订。");
            if(row!=null&&row.Signature!=signature&&previous==null)
                return Fail<EquipmentPolicyRegistration>(CoreErrorCode.Conflict,"已有不同的规则，变更时请提交原注册回执。");
            if(row==null){row=new EquipmentPolicy(value,signature,++ruleRevision);economies.Add(value.EquipmentRule,row);}
            else if(row.Signature!=signature){row.Signature=signature;row.Handle=new EquipmentPolicyRegistration(value,++ruleRevision);}
            if(row.Holders.Add(actor))actor.OnClose(()=>DropEconomy(value.EquipmentRule,row,actor));
            return Result<EquipmentPolicyRegistration>.Success(row.Handle);
        }
        private void DropEconomy(string key,EquipmentPolicy row,SessionAccess actor)
        {row.Holders.Remove(actor);if(row.Holders.Count==0&&economies.TryGetValue(key,out var active)&&active==row)economies.Remove(key);}
        private Result<EquipmentPolicy?> Price(string rule,JObject? piece)
        {
            if(!developmentRules.TryGetValue(rule,out var source)||source.Registration.Rule.Kind!=CompanionRuleKind.Equipment)
                return Fail<EquipmentPolicy?>(CoreErrorCode.SourceUnavailable,"原装备规则的提供者不可用。");
            string? material=source.Registration.Rule.EquipmentMaterial;
            if(material==null)return piece?["material"]==null?Result<EquipmentPolicy?>.Success(null):
                Fail<EquipmentPolicy?>(CoreErrorCode.SourceUnavailable,"现行规则缺少这件装备原有的材料约定。");
            if(!economies.TryGetValue(rule,out var entry)||entry.Handle.Policy.Material!=material||
                entry.Handle.Policy.UpgradeCosts.Count!=source.Registration.Rule.MaximumLevel-1)
                return Fail<EquipmentPolicy?>(CoreErrorCode.SourceUnavailable,"尚无与原装备及等级相符的材料价格表。");
            var spec=entry.Handle.Policy;
            if(piece!=null&&(piece["material"]!=null&&(string?)piece["material"]!=material||
                piece["grade"]!=null&&(piece["grade"]!.Type!=JTokenType.Integer||!spec.BaseReturn.ContainsKey((int)piece["grade"]!))))
                return Fail<EquipmentPolicy?>(CoreErrorCode.Conflict,"现行价格表与原装备的材料或品级不兼容。");
            return Result<EquipmentPolicy?>.Success(entry);
        }
        private Result<Unit> StampEquipment(string rule,JObject item,int? grade)
        {
            var price=Price(rule,null);if(!price.IsSuccess)return Result<Unit>.Failure(price.Error);
            if(price.Value==null)
                return grade.HasValue?Fail<Unit>(CoreErrorCode.SourceUnavailable,"该装备尚未登记品级规则。"):Ok();
            var spec=price.Value.Handle.Policy;int selected=grade??spec.DefaultGrade;
            if(!spec.BaseReturn.ContainsKey(selected))return Fail<Unit>(CoreErrorCode.InvalidInput,"该品级未在装备规则中登记。");
            item["grade"]=selected;item["material"]=spec.Material;item["invested"]=0;return Ok();
        }
        private Result<Unit> PayUpgrade(CompanionCollectionFile.Development d,JObject item,int level)
        {
            string rule=(string)item["rule"]!;
            var price=Price(rule,item);if(!price.IsSuccess)return Result<Unit>.Failure(price.Error);
            if(price.Value==null)return Ok();
            var policy=price.Value.Handle.Policy;
            if(level<1||level>policy.UpgradeCosts.Count)
                return Fail<Unit>(CoreErrorCode.Conflict,"原装备材料、品级或等级与当前价格表不兼容。");
            int cost=policy.UpgradeCosts[level-1];long current=Balance(d,policy.Material);
            if(current<cost)return Fail<Unit>(CoreErrorCode.InvalidInput,"材料不足，需要 "+cost+"，当前 "+current+"。");
            item["grade"]=(int?)item["grade"]??policy.DefaultGrade;item["material"]=policy.Material;
            item["invested"]=checked(Invested(item)+cost);d.Materials[policy.Material]=current-cost;return Ok();
        }
        private static long Balance(CompanionCollectionFile.Development d,string material)=>Nonnegative(d.Materials[material],"材料余额");
        private static long Invested(JObject item)=>Nonnegative(item["invested"],"已投入材料");
        private static long Nonnegative(JToken? value,string field)
        {
            if(value==null)return 0;
            if(value.Type!=JTokenType.Integer||(long)value<0)throw new System.IO.InvalidDataException(field+" 格式损坏。");
            return (long)value;
        }
        private sealed partial class DevelopmentApi : ICompanionEquipmentApi
        {
            public Result<EquipmentPolicyRegistration> RegisterEconomy(EquipmentEconomy policy)=>world.DefineEconomy(actor,policy,null);
            public Result<EquipmentPolicyRegistration> UpdateEconomy(EquipmentPolicyRegistration previous,EquipmentEconomy policy)=>
                previous==null?Fail<EquipmentPolicyRegistration>(CoreErrorCode.InvalidInput,"缺少原注册回执。"):world.DefineEconomy(actor,policy,previous);
            public Result<Unit> WithdrawEconomy(EquipmentPolicyRegistration registration)
            {
                var check=actor.CheckControl();if(!check.IsSuccess)return check;
                if(registration==null||!world.economies.TryGetValue(registration.Policy.EquipmentRule,out var row)||!row.Holders.Contains(actor))
                    return Fail<Unit>(CoreErrorCode.NotAuthorized,"该模块没有持有此规则。");
                if(!ReferenceEquals(row.Handle,registration))return Fail<Unit>(CoreErrorCode.StaleRevision,"规则已经换版。");
                world.DropEconomy(registration.Policy.EquipmentRule,row,actor);return Ok();
            }
            public Result<CompanionDevelopmentReceipt> GrantEquipment(string collection,string rule,string origin,int grade)=>Grant(collection,rule,origin,grade);
        }
    }
}
