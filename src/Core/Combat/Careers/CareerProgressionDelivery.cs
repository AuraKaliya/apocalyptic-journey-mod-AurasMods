using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Witch.Core;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        internal sealed class RankOrder
        {
            public string Id="",Track="",Player="",Room="",Seat="",Buff="",Action="";
            public string Target="",OriginalHolder="",HeldCareer="",Event="",Offset="";
            public string BuffSource="";
            public int StackPeriod;
            public string EventStep="";
            public int? MaximumStatus;
            public bool OpeningAdjust;
            public string OpeningMode="";
            public string[] PhysicalTags=Array.Empty<string>();
            [JsonIgnore] internal string? MarkerField, Marker;
            [JsonIgnore] internal int? GeneratedCost;
            public bool DrawCards;
            public long Members,Sequence;
            public int Birth,Amount,Before,After;
            public RankBenefit Kind;
            public int[] CapsBefore=Array.Empty<int>(),CapsAfter=Array.Empty<int>();
        }
        internal sealed class RankOrderResult
        {
            public string Id="",Player="",Room="",Seat="",Outcome="";public long Members;public int Before,After;
            public string? HandOperation;
            public int? Primary;
            public int Birth,StackAmount;
            public string EventStep="",Action="";
            public string[]? Entries;
        }
        private sealed class RankResultDelivery
        {
            internal RankOrderResult Result=null!;
            internal NetworkTicket? Ticket;
            internal double RetryAt;
        }
        private readonly Dictionary<(ScopeRef Scope,string Key),RankOrder> rankOrders=new Dictionary<(ScopeRef,string),RankOrder>();
        private readonly Dictionary<(ScopeRef Scope,string Key),RankOrder> rankInbox=new Dictionary<(ScopeRef,string),RankOrder>();
        private readonly Dictionary<(ScopeRef Scope,string Key),RankOrderResult> rankResults=new Dictionary<(ScopeRef,string),RankOrderResult>();
        private readonly Dictionary<(ScopeRef Scope,string Key),RankResultDelivery> rankOutbox=new Dictionary<(ScopeRef,string),RankResultDelivery>();
        private readonly Dictionary<(ScopeRef Scope,string Seat,string Member),long> rankHead=new Dictionary<(ScopeRef,string,string),long>();
        private readonly Dictionary<(ScopeRef Scope,string Seat,string Member),long> rankRead=new Dictionary<(ScopeRef,string,string),long>();
        private readonly Dictionary<(ScopeRef Scope,string Key,string Player),RankView> rankPublic=new Dictionary<(ScopeRef,string,string),RankView>();
        private readonly Dictionary<(ScopeRef Scope,string Key,string Player),IBuffItem> rankMarkers=new Dictionary<(ScopeRef,string,string),IBuffItem>();
        private readonly HashSet<(ScopeRef Scope,string Track,string Member,string Signature,int Level,string Seat)> rankPrepared=new HashSet<(ScopeRef,string,string,string,int,string)>();
        private IDisposable? rankProjection;

        private void ConfigureRanks()
        {
            ConfigureRankProof();
            ConfigureRankHistory();
            scopes.Changed+=RankScopeChanged;
            Result<Unit> Validate(NetworkActionContext<RankOrderResult> c)
            {
                var p=c.Payload;var room=network.CurrentMembership;
                if(p==null||p.Id==null||p.Id.Length!=64||!room.IsHost||!room.Connected||c.Player.Id!=p.Player||c.IntentId!="rank-result/"+p.Id||
                    !rankOrders.TryGetValue((c.Scope,p.Id),out var order)||p.Player!=order.Player||p.Room!=order.Room||p.Seat!=order.Seat||
                    p.Members!=order.Members||!RankSeat(c.Scope,p.Seat,p.Room,p.Members)||
                    !new[]{"Applied","OriginalUnavailable","NeedsReconciliation"}.Contains(p.Outcome)&&!(order.OpeningAdjust&&p.Outcome=="OpeningExpired")||
                    !ValidOpeningHandReport(order,p)||!ValidStackReply(order,p))return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Unknown original progression order.");
                if(rankResults.TryGetValue((c.Scope,p.Id),out var previous)&&JsonConvert.SerializeObject(previous)!=JsonConvert.SerializeObject(p))
                    return Result<Unit>.Failure(CoreErrorCode.Conflict,"The original progression outcome differs.");
                return Result<Unit>.Success(Unit.Value);
            }
            var registered=commands.RegisterNetworkAction<RankOrderResult>(new NetworkActionSpec("ReportCareerProgression",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
                "Career.ProgressionOwner.v1","Career.ConfirmProgression.v1","Career.ProgressionResult.v1"),Validate,(stage,c)=>{
                    var actual=c.Payload;
                    var stored=transactions.StageMemory(system,stage,"career/progression/"+actual.Id,()=>Validate(c),()=>FinishRankOrder(c.Scope,actual));
                    return stored.IsSuccess?NetworkCommandWire.TextReceipt(actual.Id):Result<string>.Failure(stored.Error);
                });
            if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
            rankProjection=network.RegisterMemberProjection("Career.Progression.v1",PublishRanks,ReceiveRanks);
            cards.RecordPayment+=CaptureRankPlay;
        }
        private IReadOnlyDictionary<string,string> PublishRanks(ScopeRef scope,string member)
        {
            var answer=new Dictionary<string,string>();
            if(scope.Kind!=ScopeKind.Battle||!IsFieldAuthority)return answer;
            foreach(var state in rankRoster.Where(p=>p.Key.Scope.Equals(scope)).Select(p=>p.Value))
                if(RankSeat(scope,state.Seat,state.Room,state.Members))answer["v/"+RankHash(state.Track,state.Player)]=JsonConvert.SerializeObject(state);
            foreach(var p in rankOrders.Where(p=>p.Key.Scope.Equals(scope)&&p.Value.Player==member&&!rankResults.ContainsKey(p.Key)))
                if(RankSeat(scope,p.Value.Seat,p.Value.Room,p.Value.Members))answer["o/"+p.Value.Id]=JsonConvert.SerializeObject(p.Value);
            return answer;
        }
        private void ReceiveRanks(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
        {
            var m=network.CurrentMembership;if(scope.Kind!=ScopeKind.Battle||!m.Connected||m.IsHost)return;
            foreach(var wire in delta)
            {
                if(wire.Key.StartsWith("v/",StringComparison.Ordinal))
                {
                    if(wire.Value==null)
                    {
                        foreach(var k in rankPublic.Keys.Where(k=>k.Scope.Equals(scope)&&"v/"+RankHash(k.Key,k.Player)==wire.Key).ToArray())
                        {rankPublic.Remove(k);if(k.Player==m.LocalMember)rankViews.Remove((scope,k.Key));ClearRankMarker(k);}
                        continue;
                    }
                    var state=JsonConvert.DeserializeObject<RankView>(wire.Value);
                    if(state==null||state.Room!=m.RoomId||state.Members!=m.Generation||!m.Members.Contains(state.Player)||state.Birth<1||state.Level<0||
                        state.Level>state.Maximum||wire.Key!="v/"+RankHash(state.Track,state.Player)||!rankTracks.TryGetValue(state.Track,out var track)||track.Signature!=state.Signature)continue;
                    rankPublic[(scope,state.Track,state.Player)]=state;if(state.Player==m.LocalMember)rankViews[(scope,state.Track)]=state;
                    continue;
                }
                if(wire.Value==null||!wire.Key.StartsWith("o/",StringComparison.Ordinal))continue;
                var row=JsonConvert.DeserializeObject<RankOrder>(wire.Value);
                if(row==null||row.Room!=m.RoomId||row.Members!=m.Generation||row.Player!=m.LocalMember||row.Id==null||row.Id.Length!=64||
                    row.Birth<1||row.Sequence<1||wire.Key!="o/"+row.Id||rankResults.ContainsKey((scope,row.Id))||rankOutbox.ContainsKey((scope,row.Id)))continue;
                rankInbox[(scope,row.Id)]=row;
            }
        }
        private void OrderRankCaps(RankMember member,string original,int[] before,int[] after)
        {
            var o=new RankOrder{Id=RankHash(original,"native-caps"),Action=original,CapsBefore=before,CapsAfter=after};
            PlaceRank(member,o);
        }
        private sealed class RankHealthProof
        {
            public string Operation="",Player="";public int Before,After,SanBefore,SanAfter;
        }
        private static bool RankWritesMaximum(RankBenefit kind)=>kind==RankBenefit.MaxHealth||kind==RankBenefit.MaxHealthThenHeal;
        private int CurrentRankMaximum(OriginalBody member)
        {
            int observed=member.Body.MaxHp;
            foreach(var issued in rankOrders.Where(p=>p.Key.Scope.Equals(member.Scope)&&p.Value.Player==member.Player&&
                p.Value.Birth==member.Birth&&p.Value.Seat==member.Seat&&RankWritesMaximum(p.Value.Kind)&&
                (!rankResults.TryGetValue(p.Key,out var done)||done.Outcome=="Applied")).OrderBy(p=>p.Value.Sequence))
                if(issued.Value.Before==observed)observed=issued.Value.After;
            if(observed!=member.Role.maxSan)throw new InvalidOperationException("The native original maximum and its issued changes differ.");
            return observed;
        }
        private void OrderRankBenefit(OriginalBody member,CareerRankEffect effect,int amount,string original,string buffSource="",bool openingAdjust=false,int? maximumStatus=null)
        {
            var order=new RankOrder{Id=original,Action=original,Kind=effect.Benefit,Amount=amount,Buff=effect.Buff,BuffSource=buffSource,OpeningAdjust=openingAdjust,MaximumStatus=maximumStatus};
            if(RankWritesMaximum(effect.Benefit))
            {
                string key="Aura.CareerRank.Health/"+original;
                var role=member.Role;var save=member.Save;if(!ReferenceEquals(save,Data.Save.GameSaveManager.GetNowSave()))return;
                if(save.GameVars.TryGetValue(key,out var existing))
                {
                    var old=JsonConvert.DeserializeObject<RankHealthProof>(existing);
                    if(old==null||old.Operation!=original||old.Player!=member.Player)throw new InvalidOperationException("The health evidence belongs to another original.");
                    order.Before=old.Before;order.After=old.After;
                }
                else
                {
                    int before=role.maxSan,after=(int)Math.Min(int.MaxValue,(long)before+amount),priorSan=role.san;
                    CurrentRankMaximum(member);
                    var proof=new RankHealthProof{Operation=original,Player=member.Player,Before=before,After=after,SanBefore=priorSan,
                        SanAfter=(int)Math.Min(after,(long)priorSan+after-before)};
                    try
                    {
                        role.maxSan=after;role.san=proof.SanAfter;save.GameVars[key]=JsonConvert.SerializeObject(proof);NativeAdventureSave.Write(save);
                    }
                    catch{role.maxSan=before;role.san=priorSan;save.GameVars.Remove(key);throw;}
                    order.Before=before;order.After=after;
                }
            }
            PlaceRank(member,order);
        }
        private void PlaceRank(OriginalBody m,RankOrder o)
        {
            if(!RankSeat(m.Scope,m.Seat,m.Room,m.Members))return;
            var k=(m.Scope,o.Id);if(rankOrders.ContainsKey(k))return;
            var stream=(m.Scope,m.Seat,m.Player);rankHead.TryGetValue(stream,out long n);o.Sequence=checked(n+1);rankHead[stream]=o.Sequence;
            o.Track=m.Track;o.Player=m.Player;o.Room=m.Room;o.Members=m.Members;o.Seat=m.Seat;o.Birth=m.Birth;
            rankOrders.Add(k,o);
            if(o.Player==scopes.LocalPlayer.Id){rankInbox[k]=o;SettleRankInbox(m.Scope);}
            else network.ProjectionsChanged();
        }
        private void FinishRankOrder(ScopeRef scope,RankOrderResult done)
        {
            if(!rankResults.TryAdd((scope,done.Id),done))return;
            if(IsFieldAuthority)
                try{ConfirmOpeningEnemy(scope,done);}catch(Exception e){RankWarn(scope,done.Id+" "+e.GetBaseException().Message);}
            Diag.For(log, "career.rank-benefit")?.Write(
                ("original", done.Id), ("player", done.Player), ("before", done.Before),
                ("after", done.After), ("result", done.Outcome));
            if(IsFieldAuthority)network.ProjectionsChanged();
        }
        private bool applyingRank;
        private void SettleRankInbox(ScopeRef scope)
        {
            if(applyingRank)return;applyingRank=true;
            try
            {
                foreach(var pair in rankInbox.Where(p=>p.Key.Scope.Equals(scope)).OrderBy(p=>p.Value.Sequence).ToArray())
                {
                    var o=pair.Value;
                    if(!RankSeat(scope,o.Seat,o.Room,o.Members))continue;
                    var stream=(scope,o.Seat,o.Player);rankRead.TryGetValue(stream,out long n);
                    if(o.Sequence<=n){rankInbox.Remove(pair.Key);continue;}if(o.Sequence!=n+1)continue;
                    bool? ready=o.OpeningAdjust?CanOpenBenefit(scope,o):true;
                    var answer=new RankOrderResult{Id=o.Id,Player=o.Player,Room=o.Room,Members=o.Members,Seat=o.Seat,Outcome="OriginalUnavailable"};
                    if(o.StackPeriod>0){answer.Action=o.Action;answer.EventStep=o.EventStep;answer.Birth=o.Birth;}
                    bool hand=o.OpeningMode=="Hand";
                    if(!ready.HasValue&&!(hand&&openingHands.ContainsKey(pair.Key)))continue;
                    try
                    {
                        if(hand){if(!SettleOpeningHand(scope,o,answer,ready))continue;}
                        else if(ready!=true){answer.Outcome="OpeningExpired";}
                        else if(o.Event.Length>0){ApplyGearTrigger(scope,o,answer);}
                        else
                        {
                        var native=FightPlayer.Instance?.Status as StatusManager;
                        if(native!=null&&RoleTable.Instance?.Id==o.Player&&IsLocalBuffOwner(native)&&FightManager.Instance is FightManager fight&&Living(fight,native))
                        {
                            ObserveFieldBody(native);
                            if(fieldBodies.TryGetValue((scope,o.Player),out var birth)&&ReferenceEquals(birth.Status,native)&&birth.Birth==o.Birth)
                                ApplyRankOrder(o,answer,native,RoleTable.Instance);
                        }
                        }
                    }
                    catch(Exception error){answer.Outcome="NeedsReconciliation";RankWarn(scope,o.Id+" "+error.GetBaseException().Message);}
                    rankRead[stream]=o.Sequence;rankInbox.Remove(pair.Key);
                    if(IsFieldAuthority)FinishRankOrder(scope,answer);else rankOutbox[pair.Key]=new RankResultDelivery{Result=answer};
                }
            }
            finally{applyingRank=false;}
        }
        private void ApplyRankOrder(RankOrder order,RankOrderResult result,StatusManager body,RoleTable role)
        {
            if(order.OpeningMode=="EnemyWitness"){result.Outcome="Applied";return;}
            if(order.OpeningMode=="PercentHealing")
            {
                result.Before=body.CurHp;
                int amount=Math.Max(1,(int)((long)body.MaxHp*order.Amount/100));
                body.Heal(amount,"Heal");result.After=body.CurHp;result.Outcome="Applied";return;
            }
            if(order.OpeningMode=="Energy")
            {
                var actor=FightPlayer.Instance;
                result.Before=actor.CurPowerCount;
                if(body.MirrorSc is ScriptExecutor executor)
                {
                    var targets=executor.Object.ToArray();var prior=executor.status;
                    try{executor.SetStatus(new[]{body});executor.status=body;executor.ChangePower(order.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture));}
                    finally{executor.Object.Clear();executor.Object.AddRange(targets);executor.status=prior;}
                }
                else actor.CurPowerCount=checked(Math.Max(0,result.Before)+order.Amount);
                result.After=actor.CurPowerCount;result.Outcome="Applied";return;
            }
            if(order.OpeningAdjust&&order.Kind==RankBenefit.Healing)
            {
                result.Before=body.CurHp;
                int after=(int)Math.Min(Math.Max(1,body.MaxHp),(long)Math.Max(0,result.Before)+order.Amount);
                if(after!=result.Before)
                {
                    body.CurHp=after;
                    role.san=Math.Max(1,body.CurHp);
                    body.UpdateStatus(true);
                }
                result.After=body.CurHp;result.Outcome="Applied";return;
            }
            if(order.OpeningAdjust&&order.Kind==RankBenefit.Shield)
            {
                result.Before=body.Defend;body.Defend=(int)Math.Min(int.MaxValue,(long)Math.Max(0,result.Before)+order.Amount);
                result.After=body.Defend;body.UpdateStatus(true);result.Outcome="Applied";return;
            }
            if(order.DrawCards)
            {
                if(role.Career?.scriptExecutor is not ScriptExecutor executor||!ReferenceEquals(executor.Self,body))return;
                var targets=executor.Object.ToArray();var status=executor.status;
                try{executor.SetStatus(new[]{body});executor.status=body;executor.DrawCount(order.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture));}
                finally{executor.Object.Clear();executor.Object.AddRange(targets);executor.status=status;}
                result.Outcome="Applied";return;
            }
            if(order.CapsAfter.Length==3&&order.CapsBefore.Length==3)
            {
                var current=RankCaps(role);result.Before=current[0];
                if(current.SequenceEqual(order.CapsBefore))SetRankCaps(role,order.CapsAfter);
                result.After=RankCaps(role)[0];result.Outcome=RankCaps(role).SequenceEqual(order.CapsAfter)?"Applied":"NeedsReconciliation";return;
            }
            switch(order.Kind)
            {
                case RankBenefit.Buff:
                    if(order.StackPeriod>0&&(!cyclingBuffs.TryGetValue(order.Buff,out var cycle)||cycle.Spec.StackPeriod!=order.StackPeriod||
                        cycle.Spec.Career!=order.Track||cycle.Handlers.Keys.All(s=>!s.IsActive)))return;
                    if(order.BuffSource.Length>0&&!OpeningBuffMatches(body,order.Buff,order.BuffSource)){result.Outcome="OriginalUnavailable";return;}
                    result.Before=body.GetBuff(order.Buff)?.buffConfig?.Level??0;
                    if(!NativeBuffExists(order.Buff)){result.Outcome="OriginalUnavailable";return;}
                    if(order.MaximumStatus is int required&&body.GetBuff(order.Buff)?.buffConfig is BuffItemConfig previous&&previous.UpperBound<required)
                    {result.Outcome="OriginalUnavailable";return;}
                    var parent=trackingGrant;
                    var grant=new GrantPrimary{Body=body,Status=order.Buff,Parent=Effects.NativeCombatEffects.CurrentBuffFrame,OwnerStack=order.StackPeriod>0};
                    if(order.MaximumStatus.HasValue&&result.Before>=order.MaximumStatus.Value)grant.Observed=result.Before;
                    trackingGrant=grant;
                    try
                    {
                        if(body.AddBuff(order.Buff,order.Amount)==null){result.Outcome="NeedsReconciliation";return;}
                    }
                    finally
                    {
                        trackingGrant=parent;
                        result.Primary=grant.Observed;
                        result.After=body.GetBuff(order.Buff)?.buffConfig?.Level??0;
                    }
                    if(order.MaximumStatus.HasValue&&!result.Primary.HasValue){result.Outcome="NeedsReconciliation";return;}
                    if(order.StackPeriod>0&&!ConfirmOwnerStack(order,result,grant.CompletedStack)){result.Outcome="NeedsReconciliation";return;}
                    break;
                case RankBenefit.Power:
                    result.Before=FightPlayer.Instance.CurPowerCount;
                    FightPlayer.Instance.CurPowerCount=(int)Math.Min(int.MaxValue,(long)result.Before+order.Amount);
                    result.After=FightPlayer.Instance.CurPowerCount;break;
                case RankBenefit.Shield:
                    result.Before=body.Defend;body.Defend=(int)Math.Min(int.MaxValue,(long)result.Before+order.Amount);result.After=body.Defend;break;
                case RankBenefit.Healing:
                    result.Before=body.CurHp;body.Heal(order.Amount,"Heal");result.After=body.CurHp;break;
                case RankBenefit.MaxHealth:
                case RankBenefit.MaxHealthThenHeal:
                    result.Before=body.MaxHp;
                    if(result.Before!=order.Before){result.After=result.Before;result.Outcome="NeedsReconciliation";return;}
                    body.MaxHp=order.After;
                    result.After=body.MaxHp;
                    if(result.After!=order.After){result.Outcome="NeedsReconciliation";return;}
                    if(order.Kind==RankBenefit.MaxHealthThenHeal&&result.After>result.Before)
                    {
                        if(body.CurHp<=0||body.state==IStatusManager.State.Dead||!ReferenceEquals(body,FightPlayer.Instance?.Status)||!ReferenceEquals(role,RoleTable.Instance))
                        {result.Outcome="OriginalUnavailable";return;}
                        body.Heal(order.Amount,"Heal");
                    }
                    body.UpdateStatus(true);
                    break;
                default:result.Outcome="NeedsReconciliation";return;
            }
            result.Outcome="Applied";
        }
        private void PumpRankResults(ScopeRef scope)
        {
            foreach(var kv in rankOutbox.Where(p=>p.Key.Scope.Equals(scope)).ToArray())
            {
                var delivery=kv.Value;var p=delivery.Result;
                if(!RankSeat(scope,p.Seat,p.Room,p.Members)){rankOutbox.Remove(kv.Key);continue;}
                if(UnityEngine.Time.realtimeSinceStartup<delivery.RetryAt)continue;delivery.RetryAt=UnityEngine.Time.realtimeSinceStartup+.4;
                if(delivery.Ticket!=null)
                {
                    var status=commands.GetNetworkResult(delivery.Ticket);
                    if(status.IsSuccess&&status.Value.Status==OperationStatus.Committed){FinishRankOrder(scope,p);rankOutbox.Remove(kv.Key);continue;}
                    if(status.IsSuccess&&status.Value.Status!=OperationStatus.Accepted){RankWarn(scope,p.Id+" receipt "+status.Value.Status);rankOutbox.Remove(kv.Key);continue;}
                }
                var request=commands.SubmitNetworkAction(new NetworkActionRequest<RankOrderResult>(system.Provider.Value+"/ReportCareerProgression",1,scope,"rank-result/"+p.Id,p));
                if(request.IsSuccess)delivery.Ticket=request.Value;
            }
        }
    }
}
