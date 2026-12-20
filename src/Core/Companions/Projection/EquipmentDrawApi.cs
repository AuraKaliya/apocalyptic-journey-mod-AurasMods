using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Aura.Core.Companions.Collection;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private readonly HashSet<string> activeDrawPayments=new(StringComparer.Ordinal);
    private sealed partial class DevelopmentApi:ICompanionEquipmentDrawApi
    {
        public Result<EquipmentDrawRegistration> Register(EquipmentDrawDefinition table)=>world.SaveDraw(actor,table,null);
        public Result<EquipmentDrawRegistration> Update(EquipmentDrawRegistration original,EquipmentDrawDefinition table)=>
            original==null?Fail<EquipmentDrawRegistration>(CoreErrorCode.InvalidInput,"更新需要原声明。"):world.SaveDraw(actor,table,original);
        public Result<Unit> Withdraw(EquipmentDrawRegistration original)
        {
            var ok=actor.CheckControl();if(!ok.IsSuccess)return ok;
            if(original==null||!world.draws.TryGetValue(original.Id,out var c)||!ReferenceEquals(c.Registration,original)||!c.Owners.Contains(actor))
                return Fail<Unit>(CoreErrorCode.StaleRevision,"未持有原登记版本。");
            world.DropDraw(actor,original.Id,c);return Ok();
        }
        private Result<DrawCatalog> OwnDraw(string key)=>Named(key)&&world.draws.TryGetValue(key,out var rules)&&rules.Owners.Contains(actor)?
            Result<DrawCatalog>.Success(rules):Fail<DrawCatalog>(CoreErrorCode.SourceUnavailable,"原祈愿来源未登记在本模块。");
        public Result<EquipmentDrawState> GetState(string catalog)
        {
            var available=OwnDraw(catalog);if(!available.IsSuccess)return Result<EquipmentDrawState>.Failure(available.Error);
            var c=available.Value;
            return Read(c.Registration.Definition.Collection,d=>
            {
                var state=WishState(d,catalog);var choice=OriginSelection(c,state);
                var pending=WishOrders(d).Properties().Select(x=>x.Value).FirstOrDefault(o=>(string?)o["State"]=="Prepared"&&
                    (string?)o["Provider"]==actor.Provider.Value&&(string?)o["Module"]==actor.Module.Value);
                string? owed=(string?)pending?["Intent"]??world.OrphanDraw(actor,c.Registration.Definition.Collection,catalog,d)?.Intent;
                return Result<EquipmentDrawState>.Success(new EquipmentDrawState(choice[0],choice[1],(int?)state["pity"]??0,(bool?)state["guarantee"]??false,
                    c.Count,c.Cost,c.Capacity,d.Items.Count,owed,d.Revision){
                    ThreeStarHardPity=c.HardPity,MinimumTwoStar=c.MinTwo,TargetPercent=c.TargetPercent,
                    Truth=GameRuntimeData.Instance is {} profile&&profile.PlayerId==actor.LocalPlayer.Id?profile.Truth:null,
                    LastCompleted=WishOrders(d).Properties().Select(x=>x.Value).Where(o=>(string?)o["State"]=="Complete"&&
                        (string?)o["Provider"]==actor.Provider.Value&&(string?)o["Module"]==actor.Module.Value&&(string?)o["Catalog"]==catalog)
                        .OrderByDescending(o=>(long?)o["Revision"]).Select(o=>(string?)o["Intent"]).FirstOrDefault()
                });
            });
        }
        public Result<CompanionDevelopmentReceipt> SelectTarget(string catalog,string pool,string set,Revision expected,string intent)
        {
            var available=OwnDraw(catalog);if(!available.IsSuccess)return Result<CompanionDevelopmentReceipt>.Failure(available.Error);
            var c=available.Value;
            return Edit(c.Registration.Definition.Collection,intent,"wish-target",new JArray(catalog,pool,set,expected.Value),d=>
            {
                if(expected.Value!=d.Revision)return Fail<(string,long,long)>(CoreErrorCode.StaleRevision,"仓库已变更，请重新查看定轨。");
                if(WishOrders(d).Properties().Any(p=>(string?)p.Value["Catalog"]==catalog&&(string?)p.Value["State"]=="Prepared")||
                    world.OrphanDraw(actor,c.Registration.Definition.Collection,catalog,d)!=null)
                    return Fail<(string,long,long)>(CoreErrorCode.Conflict,"请先完成原祈愿。");
                if(!c.Registration.Pools.Any(p=>p.Id==pool&&p.Sets.ContainsKey(set)))return Fail<(string,long,long)>(CoreErrorCode.InvalidInput,"目标套装不属于所选池。");
                var s=WishState(d,catalog);
                string? prior=(string?)s["pool"],target=(string?)s["target"];
                if(prior==null){prior=c.Registration.Pools[0].Id;target=c.Registration.Pools[0].Sets.Keys.First();}
                if(prior!=pool||target!=set)s["guarantee"]=false;
                s["pool"]=pool;s["target"]=set;return Change(catalog,d.Revision,d.Revision+1);
            });
        }
        private Result<DrawOrder> FindDraw(string collection,string intent)
        {
            if(!Named(intent,160))return Fail<DrawOrder>(CoreErrorCode.InvalidInput,"请提供不超过160字符的原操作身份。");
            return Read(collection,d=>
            {
                string id=DrawOrderId(collection,actor.Provider.Value,actor.Module.Value,actor.LocalPlayer.Id,intent);
                if(WishOrders(d)[id] is not JObject v)return Fail<DrawOrder>(CoreErrorCode.SourceUnavailable,"找不到本人的原祈愿。");
                var row=ReadOrder(v);if(row.Id!=id||row.Intent!=intent||row.Collection!=collection||row.Player!=actor.LocalPlayer.Id||
                    row.Provider!=actor.Provider.Value||row.Module!=actor.Module.Value)
                    return Fail<DrawOrder>(CoreErrorCode.NotAuthorized,"原付款人或提供者身份不同。");
                return Result<DrawOrder>.Success(row);
            });
        }
        Result<EquipmentDrawReceipt> ICompanionEquipmentDrawApi.GetReceipt(string collection,string intent)
        {
            var result=FindDraw(collection,intent);
            if(result.IsSuccess)return CheckedDraw(result.Value);
            if(result.Error.Code!=CoreErrorCode.SourceUnavailable||!Named(intent,160))return Result<EquipmentDrawReceipt>.Failure(result.Error);
            try
            {
                var o=world.ArchivedDraw(actor,collection,DrawOrderId(collection,actor.Provider.Value,actor.Module.Value,actor.LocalPlayer.Id,intent));
                if(o==null)return Result<EquipmentDrawReceipt>.Failure(result.Error);
                return Result<EquipmentDrawReceipt>.Success(o.View("原十件与定轨已封存，等待原收藏收货。"));
            }catch(Exception e){return Fail<EquipmentDrawReceipt>(CoreErrorCode.NeedsReconciliation,e.GetBaseException().Message);}
        }
        private Result<EquipmentDrawReceipt> CheckedDraw(DrawOrder o)
        {
            try
            {
                if(world.ArchivedDraw(actor,o.Collection,o.Id)?.Proof!=o.Proof)throw new IOException("独立原件与原收藏的祈愿不同。");
                var witness=world.PaymentWitness(actor,o);
                if(o.State=="Complete")VerifyDrawPaid(GameRuntimeData.Instance,o,witness??"",o.Before,o.After);
                if(o.State=="Insufficient"&&witness!="")throw new IOException("原真理不足的结果缺少独立凭据。");
                return Result<EquipmentDrawReceipt>.Success(o.View(o.State=="Insufficient"?"原钱包不足，此单未扣款。":""));
            }catch(Exception e){return Fail<EquipmentDrawReceipt>(CoreErrorCode.NeedsReconciliation,e.GetBaseException().Message);}
        }
        public Result<EquipmentDrawReceipt> Draw(string catalog,Revision expected,string intent)
        {
            var permit=actor.CheckControl();if(!permit.IsSuccess)return Result<EquipmentDrawReceipt>.Failure(permit.Error);
            var available=OwnDraw(catalog);if(!available.IsSuccess)return Result<EquipmentDrawReceipt>.Failure(available.Error);
            var c=available.Value;string collection=c.Registration.Definition.Collection;
            var prior=FindDraw(collection,intent);
            if(prior.IsSuccess)
            {
                if(prior.Value.Catalog!=catalog||prior.Value.Revision!=expected.Value)return Fail<EquipmentDrawReceipt>(CoreErrorCode.Conflict,"已有不同输入的祈愿。");
                return Recover(collection,intent);
            }
            if(prior.Error.Code!=CoreErrorCode.SourceUnavailable)return Result<EquipmentDrawReceipt>.Failure(prior.Error);
            var profile=GameRuntimeData.Instance;if(profile==null||!Named(profile.PlayerId)||profile.PlayerId!=actor.LocalPlayer.Id)return Fail<EquipmentDrawReceipt>(CoreErrorCode.NotAuthorized,"缺少当前玩家的真实真理钱包。");
            var id=DrawOrderId(collection,actor.Provider.Value,actor.Module.Value,actor.LocalPlayer.Id,intent);
            var made=Edit(collection,"wish-prepare/"+id,"wish-prepare",new JArray(catalog,expected.Value,intent),d=>
            {
                if(d.Revision!=expected.Value)return Fail<(string,long,long)>(CoreErrorCode.StaleRevision,"仓库已经变更，请重新查看。");
                if(!world.draws.TryGetValue(catalog,out var now)||!ReferenceEquals(now,c)||!ReferenceEquals(GameRuntimeData.Instance,profile))
                    return Fail<(string,long,long)>(CoreErrorCode.SourceUnavailable,"原发布表或钱包已经变更。");
                if(WishOrders(d)[id]!=null)return Fail<(string,long,long)>(CoreErrorCode.Conflict,"原祈愿身份冲突。");
                var o=world.ArchivedDraw(actor,collection,id);
                if(o==null)
                {
                    if(NativeDrawStamp(profile,"Aura.Core.EquipmentDraw/1/"+id)!=null||world.OrphanDraw(actor,collection,catalog,d)!=null)
                        return Fail<(string,long,long)>(CoreErrorCode.NeedsReconciliation,"已有钱包印记或未完成的祈愿尚待核对。");
                    o=world.ArchiveDraw(actor,world.PrepareDraw(actor,c,d,intent,profile.PlayerId));
                }
                if(o.Catalog!=catalog||o.Person!=profile.PlayerId||o.Revision!=expected.Value||o.BeforeInventory!=DrawBefore(d,o.Catalog))
                    return Fail<(string,long,long)>(CoreErrorCode.NeedsReconciliation,"只可按原收藏前态恢复原十件。");
                WishOrders(d).Add(id,JObject.FromObject(o));return Change(id,d.Revision,d.Revision+1);
            });
            if(!made.IsSuccess)return Result<EquipmentDrawReceipt>.Failure(made.Error);
            return Recover(collection,intent);
        }
        public Result<EquipmentDrawReceipt> Recover(string collection,string intent)
        {
            var permit=actor.CheckControl();if(!permit.IsSuccess)return Result<EquipmentDrawReceipt>.Failure(permit.Error);
            var initial=FindDraw(collection,intent);
            if(!initial.IsSuccess&&initial.Error.Code==CoreErrorCode.SourceUnavailable&&Named(intent,160))
            {
                try
                {
                    string id=DrawOrderId(collection,actor.Provider.Value,actor.Module.Value,actor.LocalPlayer.Id,intent);
                    var historic=world.ArchivedDraw(actor,collection,id);
                    if(historic!=null&&historic.Person==GameRuntimeData.Instance?.PlayerId)
                    {
                        var restored=Edit(collection,"wish-prepare/"+id,"wish-prepare",new JArray(historic.Catalog,historic.Revision,intent),d=>
                        {
                            RestoreReservation(d.Body,d.Revision,historic);return Change(id,d.Revision,d.Revision+1);
                        });
                        if(!restored.IsSuccess)return Result<EquipmentDrawReceipt>.Failure(restored.Error);
                        initial=FindDraw(collection,intent);
                    }
                }catch(Exception e){return Fail<EquipmentDrawReceipt>(CoreErrorCode.NeedsReconciliation,e.GetBaseException().Message);}
            }
            if(!initial.IsSuccess)return Result<EquipmentDrawReceipt>.Failure(initial.Error);
            var o=initial.Value;if(o.State!="Prepared")return CheckedDraw(o);
            var profile=GameRuntimeData.Instance;
            if(profile==null||profile.PlayerId!=o.Person||actor.LocalPlayer.Id!=o.Player)return Fail<EquipmentDrawReceipt>(CoreErrorCode.NotAuthorized,"须打开原付款人的原个人存档。");
            if(!world.activeDrawPayments.Add(o.Id))return Fail<EquipmentDrawReceipt>(CoreErrorCode.Conflict,"原钱包正在处理这项祈愿。");
            try
            {
                if(world.ArchivedDraw(actor,o.Collection,o.Id)?.Proof!=o.Proof)throw new IOException("原十件独立凭据缺失，保留已有钱包和仓库。");
                string field=PaidField(o);
                var debit=DrawPayment(o);string? known=world.PaymentWitness(actor,o);
                string stamp;int before=-1,after=-1;
                if(known!=null)
                {
                    stamp=known;
                    if(stamp.Length!=0){VerifyDrawPaid(profile,o,stamp,null,null);debit.ReadStamp(stamp,out before,out after);}
                    else if(NativeDrawStamp(profile,field)!=null)throw new IOException("原真理不足的原单出现另一种钱包印记。");
                }
                else
                {
                    stamp=debit.Apply(profile,out before,out after,sealedStamp=>world.RecordPaymentWitness(actor,o,sealedStamp));
                    world.RecordPaymentWitness(actor,o,stamp);
                }
                var commit=Edit(collection,"wish-finish/"+o.Id,"wish-finish",new JArray(o.Proof,stamp),d=>
                {
                    if(WishOrders(d)[o.Id] is not JObject r)return Fail<(string,long,long)>(CoreErrorCode.NeedsReconciliation,"原收藏的待领单丢失。");
                    var live=ReadOrder(r);if(live.Proof!=o.Proof||live.State!="Prepared")return Fail<(string,long,long)>(CoreErrorCode.Conflict,"祈愿原单已经变更。");
                    if(stamp.Length==0){live.State="Insufficient";WishOrders(d)[o.Id]=JObject.FromObject(live);return Change(o.Id,d.Revision,d.Revision+1);}
                    if(!ReferenceEquals(GameRuntimeData.Instance,profile)||!profile.Variables.TryGetValue(field,out var seal)||seal!=stamp||
                        WalletNative.Marker(WalletNative.ReadProfile(profile).Data["Variables"],field)!=stamp||!debit.ReadStamp(stamp,out int b,out int a)||b!=before||a!=after)
                        return Fail<(string,long,long)>(CoreErrorCode.NeedsReconciliation,"原钱包实付回执仍待核实。");
                    if(d.Items.Count>o.Capacity-o.Items.Count)return Fail<(string,long,long)>(CoreErrorCode.NeedsReconciliation,"实付已保留，仓库仍需腾出原件位置。");
                    var state=WishState(d,o.Catalog);
                    if(((int?)state["pity"]??0)!=o.StartPity||((bool?)state["guarantee"]??false)!=o.StartGuarantee||o.Items.Keys.Any(id=>d.Items[id]!=null))
                        return Fail<(string,long,long)>(CoreErrorCode.NeedsReconciliation,"当前保底、定轨或原装备实值与该单不符。");
                    foreach(var pair in o.Items)d.Items.Add(pair.Key,pair.Value.DeepClone());
                    state["pool"]=o.Pool;state["target"]=o.Target;state["pity"]=o.NextPity;state["guarantee"]=o.NextGuarantee;
                    live.State="Complete";live.Before=before;live.After=after;WishOrders(d)[o.Id]=JObject.FromObject(live);
                    return Change(o.Id,d.Revision,d.Revision+1);
                });
                if(!commit.IsSuccess)return Result<EquipmentDrawReceipt>.Failure(commit.Error);
                var result=FindDraw(collection,intent);
                if(result.IsSuccess)Diag.For(world.log, "equipment.wish-settled")?.Write(
                    ("operation", o.Id), ("member", o.Player), ("source", o.Source),
                    ("status", result.Value.State), ("before", result.Value.Before), ("after", result.Value.After),
                    ("count", result.Value.Items.Count));
                return result.IsSuccess?Result<EquipmentDrawReceipt>.Success(result.Value.View(stamp.Length==0?"真理不足，此单未扣费。":"")):Result<EquipmentDrawReceipt>.Failure(result.Error);
            }
            catch(Exception e){return Fail<EquipmentDrawReceipt>(CoreErrorCode.NeedsReconciliation,e.GetBaseException().Message);}
            finally{world.activeDrawPayments.Remove(o.Id);}
        }
        public Result<IReadOnlyList<EquipmentStatRoll>> GetStats(string collection,string item)=>Read(collection,d=>
        {
            if(!Digest(item)||d.Items[item] is not JObject row)return Fail<IReadOnlyList<EquipmentStatRoll>>(CoreErrorCode.SourceUnavailable,"原装备不存在。");
            return Result<IReadOnlyList<EquipmentStatRoll>>.Success(ReadStoredStats(row));
        });
    }
    internal static IReadOnlyList<EquipmentStatRoll> ReadStoredStats(JObject row)
    {
        if(row["catalog"]==null&&row["affixes"]==null)return Array.Empty<EquipmentStatRoll>();
        int level=Number(row["level"],1,100);
        return List(row["affixes"],level,level).Select(v=>new EquipmentStatRoll(DrawKey(v["stat"]),Number(v["value"],1,100000))).ToList().AsReadOnly();
    }
}
