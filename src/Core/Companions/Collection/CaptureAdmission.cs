using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions.Collection
{
    internal sealed partial class CompanionCaptureService
    {
        private sealed class Proposal
        { public string Save="",Policy="",Signature="",Target="";public string? Play;public long Revision; }
        private sealed class Acknowledgment
        { public string Save="",Capture="",Stage="",Individual="",Collection="",Target="",Result="",Reason="";public long Revision;public int WorldEpoch; }
        private sealed class Api:ICompanionCaptureApi,ICapturePolicyUpdates
        {
            private readonly CompanionCaptureService world;private readonly SessionAccess access;private readonly INetworkActionApi sender;
            internal Api(CompanionCaptureService world,SessionAccess access,INetworkActionApi sender){this.world=world;this.access=access;this.sender=sender;}
            public Result<string> RegisterPolicy(CapturePolicy policy)=>SavePolicy(policy,null);
            public Result<string> UpdatePolicy(CapturePolicy original,CapturePolicy current)=>original==null?Fail<string>(CoreErrorCode.InvalidInput,"缺少待更新的原捕获声明。"):SavePolicy(current,original);
            private Result<string> SavePolicy(CapturePolicy policy,CapturePolicy? previous)
            {
                var health=access.CheckContentControl();if(!health.IsSuccess)return Result<string>.Failure(health.Error);
                if(policy==null||!LocalId(policy.LocalId)||!Named(policy.Collection,260)||!Named(policy.Enemy)||!Named(policy.Variant)||
                    policy.BaseChance<0||policy.BaseChance>10000||policy.MissingHpBonus<0||policy.MissingHpBonus>10000-policy.BaseChance||
                    policy.AttemptPoints<0||policy.SuccessCost<0||policy.FailureCost<0||Math.Max(policy.SuccessCost,policy.FailureCost)>policy.AttemptPoints||
                    policy.RequiredCard!=null&&!Named(policy.RequiredCard)||!ValidForms(policy))return Fail<string>(CoreErrorCode.InvalidInput,"Invalid capture policy, eligible form, chance or attempt cost.");
                if(!world.collections.Declared(policy.Collection))return Fail<string>(CoreErrorCode.SourceUnavailable,"Register the destination collection before its capture policy.");
                string id=access.Provider.Value+"/"+policy.LocalId;var rule=new Rule(id,policy);
                world.rules.TryGetValue(id,out var old);
                if(previous!=null&&(old==null||previous.LocalId!=policy.LocalId||!old.Holders.Contains(access)||new Rule(id,previous).Signature!=old.Signature))
                    return Fail<string>(CoreErrorCode.StaleRevision,"当前持有人或原捕获声明已经改变。");
                if(old!=null&&old.Signature!=rule.Signature)
                {
                    if(previous==null)return Fail<string>(CoreErrorCode.Conflict,"The active capture policy differs.");
                    foreach(var battle in world.scopes.OfKind(ScopeKind.Battle))world.history[(battle,old.Signature)]=old;
                    rule.Holders.UnionWith(old.Holders);world.rules[id]=rule;
                }
                else if(old!=null)rule=old;else world.rules.Add(id,rule);
                if(rule.Holders.Add(access))access.OnClose(()=>world.RemoveHolder(rule,access));world.dirty=true;return Result<string>.Success(id);
            }
            public Result<Unit> WithdrawPolicy(string id)
            {
                var health=access.CheckControl();if(!health.IsSuccess)return health;
                if(id==null||!world.rules.TryGetValue(id,out var rule)||!rule.Holders.Contains(access))return Fail<Unit>(CoreErrorCode.NotAuthorized,"Only an active capture-policy holder may withdraw it.");
                world.RemoveHolder(rule,access);return Ok();
            }
            public Result<IReadOnlyList<CaptureOffer>> PreviewCapture(ScopeRef battle,string policy)
            {
                var health=access.CheckRead(battle);if(!health.IsSuccess)return Result<IReadOnlyList<CaptureOffer>>.Failure(health.Error);
                if(battle.Kind!=ScopeKind.Battle||policy==null||!world.rules.TryGetValue(policy,out var rule))return Fail<IReadOnlyList<CaptureOffer>>(CoreErrorCode.SourceUnavailable,"The battle or capture policy is unavailable.");
                var offers=world.Host&&world.book!=null?world.Offers(battle,access.LocalPlayer.Id,rule):world.replicaOffers.Values.Where(o=>o.Battle.Equals(battle)&&o.Policy==policy&&o.Signature==rule.Signature);
                return Result<IReadOnlyList<CaptureOffer>>.Success(offers.Where(o=>!rule.Spec.RequireOwnerDictionaryUnlock||world.CheckOwnForm(policy,o.Target).IsSuccess).OrderBy(o=>o.NativeInstance,StringComparer.Ordinal).ToArray());
            }
            public Result<CaptureRequestReceipt> RequestCapture(CaptureOffer offer,Revision expected,string intent,string? originalPlay=null)
            {
                if(offer==null||!Named(intent,180)||expected.Value<0||originalPlay!=null&&!Named(originalPlay))return Fail<CaptureRequestReceipt>(CoreErrorCode.InvalidInput,"Invalid capture request or original card play.");
                var allowed=access.CheckWrite(offer.Battle);if(!allowed.IsSuccess)return Result<CaptureRequestReceipt>.Failure(allowed.Error);
                if(!world.network.CurrentMembership.Connected||world.network.CurrentMembership.LocalMember!=access.LocalPlayer.Id)return Fail<CaptureRequestReceipt>(CoreErrorCode.NotAuthorized,"The active connection does not own this capture.");
                string wireIntent=CaptureLedger.Key(access.Provider.Value,intent);var p=new Proposal{Save=offer.Save,Target=offer.Target,Policy=offer.Policy,Signature=offer.Signature,Play=originalPlay,Revision=expected.Value};
                if((originalPlay==null||!world.paidOffers.TryGetValue((offer.Battle,originalPlay),out var paid)||!paid.Any(r=>r.Target==offer.Target&&r.Signature==offer.Signature))&&
                    world.rules.TryGetValue(offer.Policy,out var rule)&&rule.Spec.RequireOwnerDictionaryUnlock&&!world.ForOwner(access.LocalPlayer.Id).Any(row=>row.Id==CaptureLedger.Id(offer.Save,access.LocalPlayer.Id,wireIntent)))
                {var personal=world.CheckOwnForm(offer.Policy,offer.Target);if(!personal.IsSuccess)return Result<CaptureRequestReceipt>.Failure(personal.Error);}
                var result=sender.SubmitNetworkAction(new NetworkActionRequest<Proposal>(Provider+"/RequestCapture",1,offer.Battle,wireIntent,p));
                return result.IsSuccess?Result<CaptureRequestReceipt>.Success(new CaptureRequestReceipt(CaptureLedger.Id(offer.Save,access.LocalPlayer.Id,wireIntent),result.Value)):Result<CaptureRequestReceipt>.Failure(result.Error);
            }
            public Result<IReadOnlyList<CaptureReceipt>> ListCaptures()
            {
                var health=access.CheckRead(access.Runtime);if(!health.IsSuccess)return Result<IReadOnlyList<CaptureReceipt>>.Failure(health.Error);
                if(!access.IsProfileReady||world.network.CurrentMembership.LocalMember!=access.LocalPlayer.Id)return Fail<IReadOnlyList<CaptureReceipt>>(CoreErrorCode.SourceUnavailable,"No active owner is bound to the capture journal.");
                return Result<IReadOnlyList<CaptureReceipt>>.Success(world.ForOwner(access.LocalPlayer.Id).OrderByDescending(o=>o.Admission).Select(o=>o.Receipt()).ToArray());
            }
            public Result<CaptureReceipt> GetCapture(string id)
            {
                var all=ListCaptures();if(!all.IsSuccess)return Result<CaptureReceipt>.Failure(all.Error);
                var r=all.Value.FirstOrDefault(item=>item.CaptureId==id);return r==null?Fail<CaptureReceipt>(CoreErrorCode.SourceUnavailable,"The original player's capture is not available in this save."):Result<CaptureReceipt>.Success(r);
            }
        }
        private IEnumerable<CaptureOrder> ForOwner(string player)=>(Host&&book!=null?book.Orders:inbox).Values.Where(r=>r.Player==player&&r.Host==network.CurrentMembership.HostMember&&r.Save==save);
        private void RemoveHolder(Rule rule,SessionAccess access)
        {
            if(!rules.TryGetValue(rule.Id,out var active)||!active.Holders.Remove(access))return;
            if(active.Holders.Count==0){foreach(var b in scopes.OfKind(ScopeKind.Battle))history[(b,active.Signature)]=active;rules.Remove(active.Id);}
            dirty=true;
        }
        private static bool Same(Proposal p,CaptureOrder o)=>o.Policy==p.Policy&&o.Target==p.Target&&o.Signature==p.Signature&&o.ExpectedRevision==p.Revision&&o.Play==p.Play;
        private Result<Unit> ValidateRequest(NetworkActionContext<Proposal> action)
        {
            var p=action.Payload;
            if(!Host||!Prepare()||book==null||!scopes.IsLive(action.Scope)||action.Scope.Kind!=ScopeKind.Battle||p.Save!=save||!CaptureLedger.DigestId(action.IntentId)||
                !CaptureLedger.DigestId(p.Signature)||!CaptureLedger.DigestId(p.Target)||!Named(p.Policy,260)||p.Revision<0||p.Play!=null&&!Named(p.Play)||!network.CurrentMembership.Members.Contains(action.Player.Id))
                return Fail<Unit>(CoreErrorCode.NotAuthorized,"Capture request has a stale save, actor, target or request identity.");
            string id=CaptureLedger.Id(save,action.Player.Id,action.IntentId);
            if(book.Orders.TryGetValue(id,out var first))return Same(p,first)?Ok():Fail<Unit>(CoreErrorCode.Conflict,"The original capture already names another request.");
            if(!NativeCaptureTarget.RealBattle)return Fail<Unit>(CoreErrorCode.NotAuthorized,"捕获必须在本局真实且仍在进行的战斗中申请。");
            var rule=Issued(action.Scope,p);
            if(rule==null||!collections.Declared(rule.Spec.Collection))return Fail<Unit>(CoreErrorCode.SourceUnavailable,"The selected capture policy or collection changed.");
            ObserveTargets();
            if(!native.TryGetValue(p.Target,out var bound)||!nativeScopes.TryGetValue(p.Target,out var battle)||!battle.Equals(action.Scope)||!Eligible(rule.Spec,bound))
                return Fail<Unit>(CoreErrorCode.SourceUnavailable,"Unknown original battle target for the selected capture declaration.");
            return Ok();
        }
        private Result<Unit> CanAdmit(NetworkActionContext<Proposal> action,Rule rule)
        {
            var p=action.Payload;
            if(!targets.TryGetValue(p.Target,out var target)||target.Battle!=action.Scope.InstanceId||Form(rule.Spec,target.Enemy,target.Variant)==null)
                return Fail<Unit>(CoreErrorCode.SourceUnavailable,"The original eligible enemy form is no longer present.");
            if(Occupied(target.Id))return Fail<Unit>(CoreErrorCode.Conflict,"该敌人正由另一笔捕获结算，未掷骰或收取尝试费用。");
            if(rule.Spec.RequiredCard!=null||p.Play!=null)
            {
                var played=cards.GetPublishedPlays(action.Scope);
                if(p.Play==null||!played.IsSuccess||!played.Value.Any(c=>c.NativeAdventure&&c.PlayId==p.Play&&c.Player.Equals(action.Player)&&c.SuccessfulEffectSteps.Count>0&&c.TargetInstance==target.Instance&&
                    c.TargetGeneration==target.Id&&(rule.Spec.RequiredCard==null||rule.Spec.RequiredCard==c.Definition&&c.CaptureSources.Contains(rule.Signature)&&c.SuccessfulEffectSteps.Contains(c.CaptureStep))))
                    return Fail<Unit>(CoreErrorCode.NotAuthorized,"The host has not observed this player's accepted source card.");
                if(book!.Orders.Values.Any(o=>o.Battle==target.Battle&&o.Player==action.Player.Id&&o.Play==p.Play))return Fail<Unit>(CoreErrorCode.Conflict,"The source card already initiated its capture effect.");
            }
            if(Remaining(action.Player.Id,target.Battle,rule.Id,rule.Spec.AttemptPoints)<RequiredPoints(Chance(rule.Spec.BaseChance,rule.Spec.MissingHpBonus,target),rule.Spec.SuccessCost,rule.Spec.FailureCost))return Fail<Unit>(CoreErrorCode.Conflict,"捕获尝试点不足，未掷骰。");
            return Ok();
        }
        private Result<string> StageRequest(IStagingContext stage,NetworkActionContext<Proposal> action)
        {
            var p=action.Payload;string id=CaptureLedger.Id(save,action.Player.Id,action.IntentId);
            if(!book!.Orders.ContainsKey(id))
            {
                var rule=Issued(action.Scope,p);if(rule==null)return Fail<string>(CoreErrorCode.SourceUnavailable,"原捕获声明已失效。");var held=native[p.Target];var spec=rule.Spec;
                var form=Form(spec,held.Definition,held.Variant);
                if(form==null)return Fail<string>(CoreErrorCode.SourceUnavailable,"原敌已离开可捕获的形态。");
                var record=new CaptureOrder{Id=id,Operation=stage.Operation.Value,Intent=action.IntentId,Player=action.Player.Id,Host=book.Host,Save=save,
                    Policy=rule.Id,Signature=rule.Signature,Collection=spec.Collection,Target=p.Target,Native=held.Instance,ExpectedRevision=p.Revision,Play=p.Play,Battle=action.Scope.InstanceId,
                    Species=held.Definition,Variant=held.Variant,Individual=CaptureLedger.Key(action.Player.Id,spec.Collection,id),Admission=action.AdmissionSequence,Deadline=DateTime.UtcNow.AddSeconds(30).Ticks,
                    BaseChance=spec.BaseChance,Bonus=spec.MissingHpBonus,Budget=spec.AttemptPoints,SuccessCost=spec.SuccessCost,FailureCost=spec.FailureCost,
                    RetirementMode=form.Mode,SuppressSuccessors=form.SuppressSuccessors.ToArray(),CarryCapacity=collections.CarryCapacity(spec.Collection),
                    OriginalForm=held.ReadOriginalForm()};
                var added=operations.StageNativeStep(owner,stage,"capture/"+p.Target,()=>ValidateRequest(action),()=>
                {
                    var decision=CanAdmit(action,rule);
                    if(!decision.IsSuccess){record.Status=CaptureStatus.Rejected;record.Work="";record.Reason=decision.Error.Message;}
                    else
                    {
                        var enrolled=targets[p.Target];record.Chance=Chance(spec.BaseChance,spec.MissingHpBonus,enrolled);
                        record.AdmissionHp=enrolled.Hp;record.AdmissionMaxHp=enrolled.MaxHp;
                        if(spec.RequiredCard!=null)
                            record.OriginalEffectStep=cards.GetPublishedPlays(action.Scope).Value.Single(c=>c.PlayId==p.Play&&c.Player.Equals(action.Player)).CaptureStep;
                    }
                    Store(record);
                });
                if(!added.IsSuccess)return Result<string>.Failure(added.Error);
            }
            return Result<string>.Success(new JObject{["capture"]=id}.ToString(Newtonsoft.Json.Formatting.None));
        }
    }
}
