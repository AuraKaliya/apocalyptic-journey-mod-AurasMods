using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Aura.Core.Companions.Collection;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        private sealed partial class DevelopmentApi:IEquipmentPresetPreviewApi
        {
            private static Dictionary<string,IReadOnlyList<string>> Presets(CompanionCollectionFile.Development d)
            {
                var result=new Dictionary<string,IReadOnlyList<string>>(StringComparer.Ordinal);
                foreach(var p in d.Presets.Properties())
                {
                    if(!Named(p.Name,100)||p.Value is not JArray ids||ids.Any(id=>id.Type!=JTokenType.String||d.Items[(string)id!]==null)||
                        ids.Count!=ids.Values<string>().Distinct(StringComparer.Ordinal).Count())
                        throw new InvalidDataException("装备预设引用损坏　"+p.Name);
                    result.Add(p.Name,Array.AsReadOnly(ids.Values<string>().Select(s=>s!).ToArray()));
                }
                return result;
            }
            private static bool Locked(JObject piece)
            {
                if(piece["locked"]==null)return false;
                if(piece["locked"]!.Type!=JTokenType.Boolean)throw new InvalidDataException("装备锁定字段损坏。");
                return (bool)piece["locked"]!;
            }
            public Result<EquipmentInventory> GetInventory(string collection)=>Read(collection,d=>
            {
                var presets=Presets(d);
                var materials=d.Materials.Properties().ToDictionary(p=>p.Name,p=>Balance(d,p.Name),StringComparer.Ordinal);
                var items=d.Equipment().Select(item=>{
                    var row=(JObject)d.Items[item.Id]!;
                    var price=world.Price(item.Rule,row);
                    var policy=price.IsSuccess?price.Value?.Handle.Policy:null;
                    int defaultGrade=policy?.DefaultGrade??0;
                    int? cost=policy!=null&&item.Level>=1&&item.Level<=policy.UpgradeCosts.Count?policy.UpgradeCosts[item.Level-1]:(int?)null;
                    return new StoredEquipment(item,Locked(row),(int?)row["grade"]??defaultGrade,Invested(row),
                        presets.Where(p=>p.Value.Contains(item.Id)).Select(p=>p.Key).OrderBy(s=>s,StringComparer.Ordinal),
                        (string?)row["material"]??policy?.Material,cost,price.IsSuccess?null:price.Error.Message){Stats=ReadStoredStats(row)};
                });
                return Result<EquipmentInventory>.Success(new EquipmentInventory(collection,actor.LocalPlayer,d.Revision,items,materials,presets));
            });
            public Result<CompanionDevelopmentReceipt> SetLocked(string collection,string equipment,Revision expected,bool locked,string intent)=>
                Edit(collection,intent,"lock",new JArray(equipment,expected.Value,locked),d=>{
                    if(!Digest(equipment)||d.Items[equipment] is not JObject row)return Fail<(string,long,long)>(CoreErrorCode.SourceUnavailable,"找不到原装备。");
                    long rev=(long)row["revision"]!;
                    if(rev!=expected.Value)return Fail<(string,long,long)>(CoreErrorCode.StaleRevision,"装备已变更。");
                    if(Locked(row)==locked)return Change(equipment,rev,rev);
                    row["locked"]=locked;row["revision"]=checked(rev+1);return Change(equipment,rev,rev+1);
                });
            public Result<CompanionDevelopmentReceipt> SavePreset(string collection,string name,Revision expected,IReadOnlyList<string> equipment,string intent)
            {
                if(!Named(name,100)||equipment==null||equipment.Any(id=>!Digest(id))||equipment.Count!=equipment.Distinct(StringComparer.Ordinal).Count())
                    return Fail<CompanionDevelopmentReceipt>(CoreErrorCode.InvalidInput,"请输入预设名和不重复的装备身份。");
                string[] ids=equipment.OrderBy(s=>s,StringComparer.Ordinal).ToArray();
                return Edit(collection,intent,"preset",new JArray(name,expected.Value,new JArray(ids)),d=>{
                    if(d.Revision!=expected.Value)return Fail<(string,long,long)>(CoreErrorCode.StaleRevision,"仓库已变更，请重新查看预设。");
                    var slots=new HashSet<string>(StringComparer.Ordinal);
                    foreach(string id in ids)
                    {
                        if(d.Items[id] is not JObject row)return Fail<(string,long,long)>(CoreErrorCode.SourceUnavailable,"预设中的装备不存在。");
                        var rule=world.Rule(collection,(string)row["rule"]!,CompanionRuleKind.Equipment);
                        if(!rule.IsSuccess)return Result<(string,long,long)>.Failure(rule.Error);
                        if(!slots.Add(rule.Value.Rule.Slot!))return Fail<(string,long,long)>(CoreErrorCode.Conflict,"一个预设的同一位置只能保存一件装备。");
                    }
                    if(ids.Length==0)d.Presets.Remove(name);else d.Presets[name]=new JArray(ids);
                    return Change(name,d.Revision,checked(d.Revision+1));
                });
            }
            public Result<CompanionDevelopmentReceipt> ApplyPreset(string collection,string name,string individual,Revision expected,string intent)=>
                Edit(collection,intent,"apply-preset",new JArray(name,individual,expected.Value),d=>ApplyKit(collection,name,individual,expected,d));
            public Result<CompanionLoadout> PreviewPreset(string collection,string deployment,string individual,string name,Revision expected)
                =>Read(collection,doc=>{
                    var copy=new CompanionCollectionFile.Development((JObject)doc.Body.DeepClone(),doc.Revision);
                    var change=ApplyKit(collection,name,individual,expected,copy);
                    return change.IsSuccess?world.Loadout(collection,actor.LocalPlayer,individual,deployment,copy):Result<CompanionLoadout>.Failure(change.Error);
                });
            private Result<(string,long,long)> ApplyKit(string collection,string name,string individual,Revision expected,CompanionCollectionFile.Development d)
            {
                if(!Named(name,100)||!Presets(d).TryGetValue(name,out var list))return Fail<(string,long,long)>(CoreErrorCode.SourceUnavailable,"装备预设不存在。");
                if(d.Revision!=expected.Value)return Fail<(string,long,long)>(CoreErrorCode.StaleRevision,"仓库已变更，请重新查看。");
                var creature=d.Settled(individual);if(!creature.IsSuccess)return Result<(string,long,long)>.Failure(creature.Error);
                var slots=new Dictionary<string,string>(StringComparer.Ordinal);
                foreach(string id in list)
                {
                    var piece=(JObject)d.Items[id]!;var source=world.Rule(collection,(string)piece["rule"]!,CompanionRuleKind.Equipment);
                    if(!source.IsSuccess)return Result<(string,long,long)>.Failure(source.Error);
                    if((string?)piece["wearer"] is string wearer&&wearer!=individual)return Fail<(string,long,long)>(CoreErrorCode.Conflict,"预设中的装备正由另一只精灵穿戴。");
                    if(!slots.TryAdd(source.Value.Rule.Slot!,id))return Fail<(string,long,long)>(CoreErrorCode.Conflict,"当前规则把两件预设装备分配到了同一位置。");
                }
                var worn=(JObject)creature.Value["equipment"]!;long old=(long)creature.Value["revision"]!;bool changed=false;
                foreach(var slot in worn.Properties().ToArray())
                    if(!slots.TryGetValue(slot.Name,out var desired)||desired!=(string)slot.Value!)
                    {Detach((JObject)d.Items[(string)slot.Value!]!);slot.Remove();changed=true;}
                foreach(var slot in slots)
                    if((string?)worn[slot.Key]!=slot.Value)
                    {var piece=(JObject)d.Items[slot.Value]!;piece["wearer"]=individual;piece["revision"]=checked((long)piece["revision"]!+1);worn[slot.Key]=slot.Value;changed=true;}
                long next=changed?checked(old+1):old;creature.Value["revision"]=next;return Change(individual,old,next);
            }
            private Result<EquipmentBatch> Quote(string collection,IReadOnlyList<string> equipment,CompanionCollectionFile.Development d)
            {
                if(equipment==null||equipment.Count==0||equipment.Any(id=>!Digest(id))||equipment.Count!=equipment.Distinct(StringComparer.Ordinal).Count())
                    return Fail<EquipmentBatch>(CoreErrorCode.InvalidInput,"请选择至少一件装备，同一件只能选择一次。");
                var presets=Presets(d);var lines=new List<EquipmentReturnLine>();var signatures=new List<string>();
                foreach(string id in equipment.OrderBy(s=>s,StringComparer.Ordinal))
                {
                    string? reason=null,material=null;long amount=0;
                    if(d.Items[id] is not JObject piece)reason="装备不存在。";
                    else if(piece["wearer"]?.Type==JTokenType.String)reason="装备正在穿戴中。";
                    else if(Locked(piece))reason="装备已锁定。";
                    else if(presets.FirstOrDefault(p=>p.Value.Contains(id)).Key is string preset)reason="装备受预设保护　"+preset;
                    else
                    {
                        string rule=(string)piece["rule"]!;
                        var price=world.Price(rule,piece);
                        if(!price.IsSuccess)reason=price.Error.Message;
                        else if(price.Value==null||!world.Rule(collection,rule,CompanionRuleKind.Equipment).IsSuccess)reason="装备缺少可用的分解规则。";
                        else
                        {
                            var entry=price.Value;
                            var policy=entry.Handle.Policy;int grade=(int?)piece["grade"]??policy.DefaultGrade;
                            if(!policy.BaseReturn.TryGetValue(grade,out int baseValue)||piece["material"]!=null&&(string?)piece["material"]!=policy.Material)
                                reason="现行规则不支持这件装备的原材料或品级。";
                            else
                            {
                                long paid=Invested(piece);
                                amount=checked(baseValue+paid/100*policy.RefundPercent+paid%100*policy.RefundPercent/100);
                                material=policy.Material;signatures.Add(entry.Signature);
                            }
                        }
                    }
                    lines.Add(new EquipmentReturnLine(id,material,amount,reason));
                    signatures.Add(Hash(id,material??"",Invariant(amount),reason??""));
                }
                string signature=Hash(actor.LocalPlayer.Id,collection,Invariant(d.Revision),Hash(signatures.ToArray()));
                return Result<EquipmentBatch>.Success(new EquipmentBatch(collection,d.Revision,lines,signature,actor));
            }
            public Result<EquipmentBatch> PreviewDismantle(string collection,IReadOnlyList<string> equipment)=>Read(collection,d=>Quote(collection,equipment,d));
            public Result<EquipmentBatchReceipt> Dismantle(EquipmentBatch batch,string intent)
            {
                if(batch==null||!ReferenceEquals(batch.Issuer,actor))return Fail<EquipmentBatchReceipt>(CoreErrorCode.NotAuthorized,"这份报价不属于当前模块。");
                if(!batch.CanDismantle)return Fail<EquipmentBatchReceipt>(CoreErrorCode.Conflict,"有装备受保护或无法分解，整批已保留。");
                var ids=batch.Lines.Select(l=>l.EquipmentId).ToArray();
                var applied=Edit(batch.Collection,intent,"dismantle",new JArray(batch.Signature),d=>{
                    var quote=Quote(batch.Collection,ids,d);if(!quote.IsSuccess)return Result<(string,long,long)>.Failure(quote.Error);
                    if(!quote.Value.CanDismantle)return Fail<(string,long,long)>(CoreErrorCode.Conflict,"有装备受保护或来源不可用，整批已保留。");
                    if(quote.Value.Signature!=batch.Signature)return Fail<(string,long,long)>(CoreErrorCode.StaleRevision,"仓库或分解价格已变更，请重新预览。");
                    var before=new JObject();var after=new JObject();var lines=new JArray();
                    foreach(var sum in quote.Value.Lines.GroupBy(l=>l.Material!,StringComparer.Ordinal))
                    {
                        long amount=sum.Sum(l=>l.Amount),was=Balance(d,sum.Key);
                        before[sum.Key]=was;after[sum.Key]=checked(was+amount);
                    }
                    foreach(var line in quote.Value.Lines)
                    {
                        var item=(JObject)d.Items[line.EquipmentId]!;
                        lines.Add(new JObject{["id"]=line.EquipmentId,["rule"]=(string)item["rule"]!,["origin"]=(string)item["origin"]!,
                            ["revision"]=(long)item["revision"]!,["material"]=line.Material,["amount"]=line.Amount});
                        d.Items.Remove(line.EquipmentId);
                    }
                    foreach(var p in after.Properties())d.Materials[p.Name]=(long)p.Value;
                    d.Batches[Hash(actor.Provider.Value,actor.Module.Value,intent)]=new JObject{["provider"]=actor.Provider.Value,["module"]=actor.Module.Value,["intent"]=intent,
                        ["revision"]=checked(d.Revision+1),["lines"]=lines,["before"]=before,["after"]=after};
                    return Change(batch.Signature,d.Revision,checked(d.Revision+1));
                });
                return applied.IsSuccess?GetDismantleReceipt(batch.Collection,intent):Result<EquipmentBatchReceipt>.Failure(applied.Error);
            }
            public Result<EquipmentBatchReceipt> GetDismantleReceipt(string collection,string intent)=>Read(collection,d=>{
                if(!Named(intent))return Fail<EquipmentBatchReceipt>(CoreErrorCode.InvalidInput,"需要原分解操作的身份。");
                var record=d.Batches[Hash(actor.Provider.Value,actor.Module.Value,intent)];
                if(record==null)return Fail<EquipmentBatchReceipt>(CoreErrorCode.SourceUnavailable,"该批分解没有已提交回执。");
                if(record is not JObject stored||(string?)stored["provider"]!=actor.Provider.Value||(string?)stored["module"]!=actor.Module.Value||
                    (string?)stored["intent"]!=intent||stored["lines"] is not JArray rows||rows.Count==0||
                    stored["before"] is not JObject prior||stored["after"] is not JObject next||stored["revision"]?.Type!=JTokenType.Integer)
                    throw new InvalidDataException("分解回执缺少原身份、材料余额或逐件清单。");
                var original=CompanionCollectionFile.Original(d,actor.Provider.Value,actor.Module.Value,intent);
                long revision=(long)stored["revision"]!;
                if(!original.IsSuccess||original.Value.Action!="dismantle"||original.Value.FileRevision.Value!=revision||
                    revision<=0||revision>d.Revision)throw new InvalidDataException("分解批次与原资产操作不一致。");
                var ids=new HashSet<string>(StringComparer.Ordinal);
                var lines=new List<EquipmentReturnLine>();
                foreach(var token in rows)
                {
                    if(token is not JObject row||row["id"]?.Type!=JTokenType.String||!Digest((string?)row["id"])||
                        !ids.Add((string)row["id"]!)||d.Items[(string)row["id"]!]!=null||row["material"]?.Type!=JTokenType.String||
                        !Named((string?)row["material"])||row["rule"]?.Type!=JTokenType.String||!Named((string?)row["rule"])||
                        row["origin"]?.Type!=JTokenType.String||!Named((string?)row["origin"])||row["revision"]?.Type!=JTokenType.Integer||
                        (long)row["revision"]!<1||row["amount"]?.Type!=JTokenType.Integer)throw new InvalidDataException("分解原件或逐件返还损坏。");
                    lines.Add(new EquipmentReturnLine((string)row["id"]!,(string)row["material"]!,Nonnegative(row["amount"],"逐件返还"),null));
                }
                var before=prior.Properties().ToDictionary(p=>p.Name,p=>Nonnegative(p.Value,"分解前余额"),StringComparer.Ordinal);
                var after=next.Properties().ToDictionary(p=>p.Name,p=>Nonnegative(p.Value,"分解后余额"),StringComparer.Ordinal);
                var totals=lines.GroupBy(line=>line.Material!,StringComparer.Ordinal).ToDictionary(group=>group.Key,group=>group.Sum(line=>line.Amount));
                if(before.Count!=totals.Count||after.Count!=totals.Count||totals.Any(p=>!before.TryGetValue(p.Key,out var was)||
                    !after.TryGetValue(p.Key,out var now)||checked(was+p.Value)!=now))throw new InvalidDataException("逐材料返还与分解前后余额不一致。");
                return Result<EquipmentBatchReceipt>.Success(new EquipmentBatchReceipt(intent,revision,lines,before,after));
            });
        }
    }
}
