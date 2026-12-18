using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using HarmonyLib;
using Newtonsoft.Json;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class CarryBody
    {
        public int Maximum,Health,Defend,Magic,Actions;
        public IntentCarryState? Intent;
        public SortedDictionary<string,int> Buffs=new(StringComparer.Ordinal);
        public SortedDictionary<string,int> Timers=new(StringComparer.Ordinal);
        public SortedDictionary<string,string> Sources=new(StringComparer.Ordinal);
        public SortedDictionary<string,int> SetCounters=new(StringComparer.Ordinal);
        public string[] ActionSources=Array.Empty<string>();
        private string OriginalBodyDigest()=>SetCounters.Count==0?BaseDigest():Hash(BaseDigest(),JsonConvert.SerializeObject(SetCounters));
        private string BaseDigest()=>Hash(Invariant(Maximum),Invariant(Health),Invariant(Defend),Invariant(Magic),Invariant(Actions),
            JsonConvert.SerializeObject(Buffs.OrderBy(p=>p.Key,StringComparer.Ordinal)),JsonConvert.SerializeObject(Sources.OrderBy(p=>p.Key,StringComparer.Ordinal)),
            string.Join("/",ActionSources.OrderBy(k=>k,StringComparer.Ordinal)));
        public string SharedDigest()=>Intent==null?OriginalBodyDigest():Hash(OriginalBodyDigest(),JsonConvert.SerializeObject(Intent));
        public string Digest()=>Hash(SharedDigest(),JsonConvert.SerializeObject(Timers.OrderBy(p=>p.Key,StringComparer.Ordinal)));
        public bool Valid()=>(Intent==null||Intent.Valid()&&Intent.Magic==Magic)&&SetCounters!=null&&SetCounters.Count<=512&&SetCounters.All(p=>Named(p.Key,300)&&p.Value>=0)&&Maximum>0&&Health>0&&Health<=Maximum&&Defend>=0&&Magic>=0&&Actions>=0&&Buffs!=null&&Buffs.Count<=256&&
            Sources!=null&&Sources.Count==Buffs.Count&&Buffs.All(p=>Named(p.Key)&&p.Value>0&&Sources.TryGetValue(p.Key,out var digest)&&CompanionProjectionService.Digest(digest))&&
            ActionSources!=null&&ActionSources.Length<=128&&ActionSources.Distinct(StringComparer.Ordinal).Count()==ActionSources.Length&&ActionSources.All(CompanionProjectionService.Digest)&&
            Timers!=null&&Timers.Count<=384&&Timers.All(p=>ValidTimer(ActionSources,p.Key)&&p.Value>=0);
    }
    internal Func<DataType,string,string>? CarryPublishedSource;
    private static readonly string[] CarryTimerNames={"CoolDown","ReadyTurn","CurrentCooldown"};
    private static bool ValidTimer(string[] sources,string key)
    {
        var parts=key.Split('/');
        return parts.Length==2&&sources.Contains(parts[0],StringComparer.Ordinal)&&CarryTimerNames.Contains(parts[1],StringComparer.Ordinal);
    }
    private static readonly System.Reflection.FieldInfo CarryBuffBar=AccessTools.Field(typeof(StatusManager),"buffBarUI");
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Partner,CarryBody> carryBirths=new();
    internal void ObserveCarryBirth(Partner model)
    {
        if(model==null||FightManager.Instance==null||FightManager.Instance.IsFake)return;
        try{var snapshot=ReadCarryBody(model,false,0,0);carryBirths.Remove(model);carryBirths.Add(model,snapshot);}
        catch(Exception e){Diag.For(log, "companion.entry-birth-unavailable")?.Write(("unit", model.InstanceId), ("reason", e.GetBaseException()));}
    }
    private CarryBody RememberCarryBody(Actor actor,bool owner)
    {
        if(PendingSetSettlement(actor))throw new InvalidOperationException("原精灵的受击或开轮装备效果仍在与房主对账。");
        var skills=CurrentIntentState(actor);
        var result=ReadCarryBody(actor.Model??throw new InvalidOperationException("出战原身体已退场。"),owner,skills?.Magic??actor.Data.IntentEnergy,(int)Math.Min(int.MaxValue,actor.LocalSlots));
        result.Intent=skills;result.SetCounters=new SortedDictionary<string,int>(actor.Data.SetCounters,StringComparer.Ordinal);return result;
    }
    private string CarrySource(DataType type,string id,IDictionary<string,string>? physical=null)
    {
        var gm=GameConfigManager.Instance;var row=gm?.AllowedRow(type,id);
        if(row==null||gm==null||!gm.DataConfigCache.TryGetValue(id,out var original)||original.Type!=type||original.isCompiling||
            RowHash(row)!=RowHash(original.data)||physical!=null&&RowHash(physical)!=RowHash(row)||CarryPublishedSource==null)
            throw new InvalidOperationException("原表、编译缓存、实物或发布包暂无法核对："+id);
        return Hash(RowHash(row),CarryPublishedSource(type,id));
    }
    private Dictionary<string,DataConfig> CarryActions(OtherObj model)
    {
        var actual=new Dictionary<string,DataConfig>(StringComparer.Ordinal);
        var counters=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var action in model.FightAction==null?model.ActionCards:NativeCompanions.Deck(model.FightAction))
        {
            if(action?.dataConfig is not DataConfig cfg||cfg.data==null||!cfg.data.TryGetValue("Id",out var id))continue;
            counters.TryGetValue(id,out int count);counters[id]=++count;
            actual.Add(Hash(id,CarrySource(cfg.Type,id,cfg.data),Invariant(count)),cfg);
        }
        return actual;
    }
    private CarryBody ReadCarryBody(OtherObj model,bool owner,int energy,int count)
    {
        if(model.Status is not StatusManager body||!ReferenceEquals(RoleBody(body.InstanceId),body)||body.CurHp<1||
            CarryBuffBar.GetValue(body) is not BuffBarUI bar||bar==null||!ReferenceEquals(bar.status,body)||owner&&bar.isDisplay)
            throw new InvalidOperationException("缺少本出战个体的原身体、实际生命或当前状态条。");
        var result=new CarryBody{Maximum=body.MaxHp,Health=body.CurHp,Defend=body.Defend,Magic=energy,Actions=count};
        foreach(var item in body.GetBuffs())
        {
            var config=item?.buffConfig;
            if(config==null||config.Level<=0||string.IsNullOrEmpty(config.BuffId))continue;
            if(!result.Buffs.TryAdd(config.BuffId,config.Level))throw new InvalidOperationException("原状态身份重复，无法保存。");
            if(config.dataConfig?.data==null)throw new InvalidOperationException("原精灵状态缺少实物定义："+config.BuffId);
            string digest=CarrySource(DataType.Buff,config.BuffId,config.dataConfig.data);
            result.Sources.Add(config.BuffId,digest);
        }
        var deck=CarryActions(model);
        result.ActionSources=deck.Keys.OrderBy(k=>k,StringComparer.Ordinal).ToArray();
        if(owner||!bar.isDisplay)foreach(var action in deck)
            foreach(var key in CarryTimerNames)
                if(action.Value.Vars.TryGetValue(key,out var text))
                {
                    if(!int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out int actual)||actual<0)
                        throw new InvalidOperationException("原精灵卡冷却字段无法解析："+action.Key+"/"+key);
                    result.Timers.Add(action.Key+"/"+key,actual);
                }
        if(!result.Valid())throw new InvalidOperationException("本场原精灵状态无效。");
        return result;
    }
    private void RestoreCarryBody(Actor actor,CarryBody original)
    {
        if(!original.Valid()||actor.Model?.Status is not StatusManager body||!ReferenceEquals(RoleBody(body.InstanceId),body)||
            CarryBuffBar.GetValue(body) is not BuffBarUI bar||bar.isDisplay||!ReferenceEquals(bar.status,body))
            throw new InvalidOperationException("本机不是本代精灵身体的受理者。");
        var before=ReadCarryBody(actor.Model,true,0,0);
        if(actor.Model is not Partner born||!carryBirths.TryGetValue(born,out var first)||first.Digest()!=before.Digest())
            throw new InvalidOperationException("新身体在恢复原单前已有其他实际变动，保留当时实值。");
        var actions=CarryActions(actor.Model);
        if(!actions.Keys.OrderBy(k=>k,StringComparer.Ordinal).SequenceEqual(original.ActionSources.OrderBy(k=>k,StringComparer.Ordinal)))
            throw new InvalidOperationException("本次复出的原动作与当时受理的技能来源不同。");
        foreach(var item in original.Sources)if(CarrySource(DataType.Buff,item.Key)!=item.Value)throw new InvalidOperationException("返场状态已经换版："+item.Key);
        foreach(var t in original.Timers)
        {
            var parts=t.Key.Split('/');
            if(parts.Length!=2||!actions.ContainsKey(parts[0])||!new[]{"CoolDown","ReadyTurn","CurrentCooldown"}.Contains(parts[1]))
                throw new InvalidOperationException("再出战的原行动或冷却来源已变。");
        }
        if(original.Intent!=null&&IntentCarryKey(actor)!=original.Intent.Catalog)throw new InvalidOperationException("原技能目录不足，保留本次身体。");
        foreach(var item in body.GetBuffs().ToArray())
            if(item?.buffConfig?.BuffId is string id&&!original.Buffs.ContainsKey(id))body.RemoveBuff(id);
        foreach(var item in original.Buffs)
        {
            int delta=item.Value-(body.GetBuff(item.Key)?.buffConfig.Level??0);
            if(delta!=0)body.AddBuff(item.Key,delta);
        }
        RestoreIntentState(actor,original.Intent,original.Magic);actor.LocalSlots=original.Actions;
        actor.Data.SetCounters=new SortedDictionary<string,int>(original.SetCounters,StringComparer.Ordinal);
        foreach(var action in actions)
            foreach(var field in CarryTimerNames)
                if(!original.Timers.ContainsKey(action.Key+"/"+field))action.Value.Vars.Remove(field);
        foreach(var t in original.Timers)
        {
            var parts=t.Key.Split('/');
            actions[parts[0]].Vars[parts[1]]=Invariant(t.Value);
        }
        if(body.MaxHp!=original.Maximum)body.MaxHp=original.Maximum;
        if(body.CurHp!=original.Health)body.CurHp=original.Health;
        if(body.Defend!=original.Defend)body.Defend=original.Defend;
        body.UpdateStatus(false);
        if(RememberCarryBody(actor,true).Digest()!=original.Digest())throw new InvalidOperationException("原生投影重新入场后的生命、护盾、冷却或状态与原件不符。");
    }
    private static void ChangeCarry(CarrySeat seat,CarryPhase phase,string source="")
    {
        var n=seat.Notice;n.Serial++;n.Phase=phase;n.Receipt=source;
        n.Signature=phase==CarryPhase.Deploy?seat.Offer.DeploySignature:seat.Offer.RecallSignature;
        n.Physical=phase is CarryPhase.Deploy or CarryPhase.Recall?CarryPhysical(n):"";
    }
    private CarrySeat? OriginalCarry(ScopeRef b,string owner,string token)=>carrySeats.Where(k=>k.Key.Battle.Equals(b)&&k.Key.Owner==owner)
        .Select(k=>k.Value).FirstOrDefault(s=>s.Notice.Token==token);
    private bool StillCarry(ScopeRef battle,CarrySeat s)=>scopes.IsAuthority&&scopes.IsLive(battle)&&s.Offer.Room==room&&s.Offer.Membership==roomGeneration&&
        ReferenceEquals(s.Fight,FightManager.Instance)&&!s.Fight.IsFake&&ReferenceEquals(s.Epoch,s.Fight.TempVarsMap)&&ReferenceEquals(s.OwnerBody,RoleBody(s.Offer.Owner));
    private string? CaptureCarry(ScopeRef battle,OwnerRef player,string play,string physical,EffectRegistration current)
    {
        try
        {
            var spec=current.Spec;
            if(!localCarries.TryGetValue((battle,spec.DeploymentRule!),out var local)||!ActualCarryOwner(battle,local)||local.Notice is not CarryNotice n||
                !CanPlayCarry(battle,local,physical,spec.CardDefinition)||n.Signature!=current.Signature||
                cards?.Source is not NativeCombatCards native||local.Physical==null||native.OriginalPhysicalCard(physical) is not DataConfig cfg||
                !native.IsIssuedOriginal(local.Physical,physical,cfg))throw new InvalidOperationException("当前实物未获得本人原战斗的出战或收回凭据。");
            var p=new CarryPlay{Token=n.Token,Physical=physical,Unit=n.Unit,Room=room,Serial=n.Serial,Membership=roomGeneration,Batch=BatchOf(local.Fight)};
            if(n.Phase==CarryPhase.Recall)
            {
                var actor=Require(ForToken(battle,n.Unit));p.Body=RememberCarryBody(actor,true);
                foreach(var action in CarryActions(actor.Model!))
                {
                    if(!Guid.TryParse(action.Value.InstanceID,out var physicalAction))throw new InvalidOperationException("原持有人缺少技能牌实物身份。");
                    p.PhysicalActions.Add(action.Key,physicalAction.ToString("N"));
                }
            }
            carryPayments[(battle,play)]=p;local.Paying=play;local.LastIssue=play;local.PaymentDeadline=DateTime.UtcNow.AddSeconds(30);return CarryProof(current.Signature,p);
        }
        catch(Exception e){RoleIssue(play,e.GetBaseException().Message);return null;}
    }
    private bool CanPlayCarry(ScopeRef scope,LocalCarry l,string physical,string definition)
    {
        var n=l.Notice;if(n==null||n.Physical!=physical||l.Issued!=physical||l.Paying.Length!=0||!ActualCarryOwner(scope,l))return false;
        try{if(CarrySource(DataType.Card,definition)!=(n.Phase==CarryPhase.Deploy?l.Offer.TemplateDigest:l.Offer.RecallDigest))return false;}
        catch(Exception){return false;}
        if(n.Phase==CarryPhase.Deploy)
            return definition==l.Offer.Template&&!actors.Values.Any(a=>a.Unit.Battle.Equals(scope)&&a.Data.Owner==n.Owner&&
                a.Data.Collection==l.Offer.Load.Collection&&!a.Data.Retired);
        if(n.Phase!=CarryPhase.Recall||definition!=l.Offer.Recall)return false;
        var selected=ForToken(scope,n.Unit);return selected.IsSuccess&&selected.Value.Data.CarryId==n.Token&&selected.Value.Data.Owner==n.Owner&&!PendingSetSettlement(selected.Value);
    }
    internal string? GateCarryCard(CommonCardItem item)
    {
        if(item?.dataConfig?.data==null||Battle is not ScopeRef b||cards?.Source is not NativeCombatCards n)return null;
        string id=item.dataConfig.data.GetValueOrDefault("Id","");
        var candidates=localCarries.Where(k=>k.Key.Battle.Equals(b)&&(k.Value.Offer.Template==id||k.Value.Offer.Recall==id)).ToArray();
        if(candidates.Length==0)return cardRules.TryGetValue(id,out var rule)&&IsCarryCard(rule.Spec)?"本场没有由原出战编队签发的这张卡。":null;
        string physical=n.KnownControl(item)??"";
        foreach(var x in candidates)
            if(x.Value.Physical!=null&&n.IsIssuedOriginal(x.Value.Physical,physical,item.dataConfig)&&CanPlayCarry(b,x.Value,physical,id))return null;
        foreach(var pair in candidates)
            if(pair.Value.Notice is CarryNotice recall&&recall.Phase==CarryPhase.Recall&&recall.Physical==physical&&
                ForToken(b,recall.Unit) is {IsSuccess:true} original&&PendingSetSettlement(original.Value))
                return "原精灵的装备效果正在与房主对账，到账后可使用这张收回牌。";
        return "出战或收回实牌没有对应本人的空位、原精灵或本次签发记录。";
    }
    private Result<Unit> CheckCarryPlay(NetworkActionContext<EffectRequest> c,CompanionCardEffect spec,PublicCardPlay card)
    {
        var p=c.Payload.Carry;
        if(!card.NativeAdventure||p==null||OriginalCarry(c.Scope,c.Player.Id,p.Token) is not CarrySeat seat||!StillCarry(c.Scope,seat)||
            p.Room!=room||p.Membership!=roomGeneration||p.Serial!=seat.Notice.Serial||p.Unit!=seat.Notice.Unit||p.Physical!=seat.Notice.Physical||
            p.Batch!=BatchOf(seat.Fight)||seat.Fight.fightType!=FightType.Player||FightUI.IsReset||seat.Notice.Signature!=c.Payload.Signature)
            return Fail<Unit>(CoreErrorCode.ScopeClosed,"原卡、原持有人、房间、行动时点或个体已改变。");
        try
        {
            if(CarrySource(DataType.Card,spec.CardDefinition)!=(spec.Kind==CompanionCardEffectKind.DeployEntryCard?seat.Offer.TemplateDigest:seat.Offer.RecallDigest))
                return Fail<Unit>(CoreErrorCode.SourceUnavailable,"出战或收回实牌的原发布实现已经改变。");
        }
        catch(Exception e){return Fail<Unit>(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
        if(spec.Kind==CompanionCardEffectKind.DeployEntryCard)
        {
            if(seat.Notice.Phase!=CarryPhase.Deploy||p.Body!=null||actors.Values.Any(a=>a.Unit.Battle.Equals(c.Scope)&&!a.Data.Retired&&a.Data.Owner==c.Player.Id&&
                a.Data.Collection==seat.Blueprint.Collection))return Fail<Unit>(CoreErrorCode.Conflict,"本人的精灵已经出战。");
            return native!.CanAdd(c.Player,seat.Blueprint.Definition);
        }
        var who=ForToken(c.Scope,seat.Notice.Unit);
        if(seat.Notice.Phase!=CarryPhase.Recall||!who.IsSuccess||who.Value.Data.CarryId!=p.Token||p.Body==null||!p.Body.Valid())
            return Fail<Unit>(CoreErrorCode.SourceUnavailable,"原精灵或撤回前的真实状态缺失。");
        try
        {
            var host=RememberCarryBody(who.Value,false);
            if(host.SharedDigest()!=p.Body.SharedDigest()||p.PhysicalActions==null||p.PhysicalActions.Count!=host.ActionSources.Length||
                host.ActionSources.Any(k=>!p.PhysicalActions.TryGetValue(k,out var id)||!Guid.TryParseExact(id,"N",out _))||
                p.PhysicalActions.Values.Distinct(StringComparer.Ordinal).Count()!=p.PhysicalActions.Count)
                return Fail<Unit>(CoreErrorCode.StaleRevision,"房主尚未核到原精灵的身体、行动、具名技能槽及其原持有人凭据。");
        }catch(Exception e){return Fail<Unit>(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
        return CheckRelease(who.Value,CompanionExit.Withdrawn,true);
    }
    private void ApplyCarryPlay(NetworkActionContext<EffectRequest> c,CompanionCardEffect spec,string step,OperationId op)
    {
        var p=c.Payload.Carry!;var seat=OriginalCarry(c.Scope,c.Player.Id,p.Token)!;var n=seat.Notice;
        if(spec.Kind==CompanionCardEffectKind.RecallEntryCard)
        {
            var body=Require(ForToken(c.Scope,n.Unit));n.Body=CloneCarry(p.Body!);seat.Retiring=n.Unit;
            try
            {
                Remove(body,CompanionExit.Withdrawn);
                if(!body.Data.Retired||body.Data.Exit!=CompanionExit.Withdrawn)throw new InvalidOperationException("原精灵离场的最终结果待核实。");
            }
            catch(Exception e){ChangeCarry(seat,CarryPhase.Reconcile,c.Payload.Play);n.Reason=e.GetBaseException().Message;dirty=true;throw;}
            finally{seat.Retiring="";}
            return;
        }
        var next=CloneCarry(seat.Blueprint);next.Play=c.Payload.Play;next.Step=step;next.SourceCard=spec.CardDefinition;next.CarryId=n.Token;
        next.UseCarriedBody=n.Body!=null;
        try
        {
            Spawn(c.Scope,op,c.Player,next);n.Unit=op.Value;
            ChangeCarry(seat,n.Body==null?CarryPhase.Recall:CarryPhase.Restore,c.Payload.Play);
        }
        catch(Exception e){ChangeCarry(seat,CarryPhase.Reconcile,c.Payload.Play);n.Reason=e.GetBaseException().Message;throw;}
        finally{dirty=true;}
    }
    private void RetireCarry(ScopeRef scope,WireUnit d,CompanionExit reason)
    {
        if(d.CarryId==""||OriginalCarry(scope,d.Owner,d.CarryId) is not CarrySeat s||s.Notice.Unit!=d.Token)return;
        if(reason==CompanionExit.Withdrawn&&s.Retiring==d.Token&&s.Notice.Body!=null&&s.Notice.Phase==CarryPhase.Recall)
        {
            s.Notice.Exchanges=Math.Min(999,s.Notice.Exchanges+1);s.Notice.Cost=(int)Math.Min(int.MaxValue,(long)s.Notice.Exchanges*s.CostStep);
            ChangeCarry(s,CarryPhase.Deploy,d.ExitId);
        }
        else ChangeCarry(s,CarryPhase.Closed,d.ExitId);
        dirty=true;
    }
    private Result<Unit> CheckCarryApplied(NetworkActionContext<CarryApplied> c)
    {
        var p=c.Payload;
        var s=p==null?null:OriginalCarry(c.Scope,c.Player.Id,p.Token);
        if(p==null||s==null||!StillCarry(c.Scope,s)||s.Notice.Phase!=CarryPhase.Restore||s.Notice.Serial!=p.Serial||
            s.Notice.Unit!=p.Unit||s.Notice.Body==null||p.Result.Length>256)return Fail<Unit>(CoreErrorCode.ScopeClosed,"原恢复订单已经结束。");
        if(p.Result==s.Notice.Body.Digest())
        {
            var target=ForToken(c.Scope,s.Notice.Unit);
            if(!target.IsSuccess||target.Value.Data.CarryId!=p.Token)return Fail<Unit>(CoreErrorCode.ScopeClosed,"复出后的精灵已经离场。");
            var actual=RememberCarryBody(target.Value,false);var wanted=s.Notice.Body;
            if(actual.Maximum!=wanted.Maximum||actual.Health!=wanted.Health||actual.Defend!=wanted.Defend||!actual.Buffs.SequenceEqual(wanted.Buffs))
                return Fail<Unit>(CoreErrorCode.StaleRevision,"房主还未收到本人的原生身体恢复结果。");
        }
        return Ok();
    }
    private Result<string> StageCarryApplied(IStagingContext st,NetworkActionContext<CarryApplied> c)
    {
        var r=operations.StageMemory(authority!,st,"companion/entry-restore/"+c.Payload.Token,()=>CheckCarryApplied(c),()=>
        {
            var p=c.Payload;var s=OriginalCarry(c.Scope,c.Player.Id,p.Token)!;
            bool ok=p.Result==s.Notice.Body!.Digest();
            if(ok&&ForToken(c.Scope,s.Notice.Unit) is {IsSuccess:true} who){RestoreIntentState(who.Value,s.Notice.Body.Intent,s.Notice.Body.Magic);who.Value.LocalSlots=s.Notice.Body.Actions;
                who.Value.Data.SetCounters=new SortedDictionary<string,int>(s.Notice.Body.SetCounters,StringComparer.Ordinal);}
            ChangeCarry(s,ok?CarryPhase.Recall:CarryPhase.Reconcile,st.Operation.Value);
            if(!ok)s.Notice.Reason="本人实值恢复待核："+p.Result;
            dirty=true;
        });
        return r.IsSuccess?Result<string>.Success("{}"):Result<string>.Failure(r.Error);
    }
}
