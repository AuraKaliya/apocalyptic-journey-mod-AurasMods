#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Combat.Cards
{
    internal sealed partial class CombatCardService
    {
        private const string Channel="Combat.CardPlays";
        private const string Protocol="Core";
        private const string PaymentAction="CardPayments.Observe";
        private sealed class Payment
        {
            public string Play="",Definition="",VisualAction="",VisualBirth="";
            public string? Target;
            public string? TargetGeneration;
            public int Debit,Effects;
            public bool Delayed,HandCondition,NativeAdventure;
            public int[] Successful=Array.Empty<int>();public string[] WalletSources=Array.Empty<string>(),ProgressionSources=Array.Empty<string>();
            public string? OwnerObservations,FormTarget;
            public string? CompanionSource;
            public string[] CaptureSources=Array.Empty<string>();
            public int CaptureStep;
            public int CompanionStep;
            [JsonProperty(NullValueHandling=NullValueHandling.Ignore)]
            public Dictionary<int,string>? CompanionGrants;
            public string[] CheckedOutcomes=Array.Empty<string>();
            public int PrizeStep;
        }
        private sealed class Outbox
        {
            internal ScopeRef Scope;
            internal Payment Payment=null!;
            internal TimeSpan TryAfter;
            internal NetworkTicket? Ticket;
        }
        private NetworkActionService? transport;
        private INetworkActionApi? sender;
        private SessionAccess? networkOwner;
        private IDisposable? projection;
        private readonly Dictionary<(ScopeRef,string),PublicCardPlay> publicRows=new Dictionary<(ScopeRef,string),PublicCardPlay>();
        private readonly Dictionary<(ScopeRef,string),Outbox> outbox=new Dictionary<(ScopeRef,string),Outbox>();
        private string room="";
        internal event Action<ScopeRef,PublicCardPlay>? RecordPayment;
        internal event Action<ScopeRef,string,int[],string>? PaymentProofRefused;
        internal event Action<ScopeRef,IReadOnlyList<PublicCardPlay>>? PublicPaymentsReceived;
        private readonly HashSet<ScopeRef> observedPublicPayments=new();
        internal bool HasPublicPayments(ScopeRef scope)=>observedPublicPayments.Contains(scope);
        internal Func<ScopeRef,OwnerRef,string,string,string?>? CapturePhysicalForm;
        internal event Action<ScopeRef,PublicCardPlay>? LocalFormPayment;
        internal Func<string,string[]>? CaptureWalletSources;
        internal Func<ScopeRef,OwnerRef,string,string,string[]>? CaptureProgressionSources;
        internal Func<ScopeRef,OwnerRef,string,string,string[]>? CaptureTradeSources;
        internal Func<string,string[]>? CaptureAttributeSources;
        internal Func<ScopeRef,OwnerRef,string,string,string,(string? Source,bool GrantsRole)>? CaptureCompanionSource;
        internal Func<ScopeRef,OwnerRef,string,int,string?>? CaptureCompanionGrant;
        internal Func<ScopeRef,OwnerRef,string,string,string?,string[]>? CaptureTargetPolicies;
        internal Func<ScopeRef,string,bool>? ReadOriginalHandCondition;
        internal Func<ScopeRef,string,string?>? ReadOriginalOwnerObservations;
        internal Action<ScopeRef,OwnerRef,string,string>? ReceiveOriginalOwnerObservations;
        internal event Action<ScopeRef,OwnerRef,string,string,string,string?>? RecordPhysicalPlay;
        internal event Action<ScopeRef,OwnerRef,string,string,string>? RecordDenial;
        internal void AttachNetwork(NetworkActionService network)
        {
            if(ReferenceEquals(network,transport))return;
            if(transport!=null)throw new InvalidOperationException("Card payments are already bound to a transport.");
            networkOwner=new SessionAccess(scopes,Protocol,"Payments",Log);transport=network;sender=network.Bind(networkOwner);
            var spec=new NetworkActionSpec(PaymentAction,1,ScopeKind.Battle,NetworkInitiator.RoomMember,"PaymentEvidence.v1","StoreAcceptedPlay.v1","PublicCardPlay.v1");
            var registered=sender.RegisterNetworkAction<Payment>(spec,ValidatePayment,AcceptPayment);
            if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
            projection=network.RegisterProjection(Channel,PublicSnapshot,ApplyPublic);
            network.MembershipChanged+=Membership;network.Ticked+=Flush;Membership(network.CurrentMembership);
        }
        private void Membership(NetworkMembership membership)
        {
            if(room!=membership.RoomId){publicRows.Clear();observedPublicPayments.Clear();outbox.Clear();room=membership.RoomId;}
        }
        private void CloseNetwork()
        {
            if(transport!=null){transport.MembershipChanged-=Membership;transport.Ticked-=Flush;}
            projection?.Dispose();networkOwner?.Close();transport=null;sender=null;networkOwner=null;publicRows.Clear();observedPublicPayments.Clear();outbox.Clear();
        }
        private void ClosePublished(ScopeRef scope)
        {observedPublicPayments.Remove(scope);foreach(var k in publicRows.Keys.Where(k=>k.Item1.Equals(scope)).ToArray())publicRows.Remove(k);foreach(var k in outbox.Keys.Where(k=>k.Item1.Equals(scope)).ToArray())outbox.Remove(k);}
        internal static bool ValidGrantSteps(IReadOnlyDictionary<int,string>? grants,int[] successful)=>
            grants==null||grants.Count<=successful.Length&&grants.All(g=>Array.BinarySearch(successful,g.Key)>=0&&NetworkCommandWire.Digest(g.Value));
        internal static bool PreservesGrants(IReadOnlyDictionary<int,string>? before,IReadOnlyDictionary<int,string>? after,IReadOnlyList<int> previousSteps)=>
            (before==null||after!=null&&before.All(x=>after.TryGetValue(x.Key,out var value)&&value==x.Value))&&
            (after==null||after.Keys.All(step=>!previousSteps.Contains(step)||before?.ContainsKey(step)==true));
        private static bool ValidPayment(Payment? p)=>p!=null&&Guid.TryParseExact(p.Play,"N",out _)&&p.Definition!=null&&p.Definition.Length>0&&p.Definition.Length<=180&&
            (p.VisualAction is "" or "Attack" or "Skill" or "Other")&&(p.VisualBirth==""||NetworkCommandWire.Digest(p.VisualBirth))&&!p.Definition.Any(char.IsControl)&&(p.Target==null||p.Target.Length>0&&p.Target.Length<=150&&!p.Target.Any(char.IsControl))&&
            (p.FormTarget==null||p.FormTarget.Length>0&&p.FormTarget.Length<=220&&!p.FormTarget.Any(char.IsControl))&&
            (p.TargetGeneration==null||p.Target!=null&&NetworkCommandWire.Digest(p.TargetGeneration))&&(p.OwnerObservations==null||p.OwnerObservations.Length<=8192)&&p.Debit>=0&&p.Effects>=0&&p.Effects<=4096&&
            p.Successful!=null&&p.Successful.Length<=p.Effects&&p.Successful.All(i=>i>=1&&i<=p.Effects)&&p.Successful.SequenceEqual(p.Successful.Distinct().OrderBy(i=>i))&&
            (p.PrizeStep==0||p.Successful.Contains(p.PrizeStep))&&p.CheckedOutcomes!=null&&p.CheckedOutcomes.Length<=128&&(p.PrizeStep>0||p.CheckedOutcomes.Length==0)&&
            p.CheckedOutcomes.All(NetworkCommandWire.Digest)&&p.CheckedOutcomes.Distinct().Count()==p.CheckedOutcomes.Length&&
            p.ProgressionSources!=null&&p.ProgressionSources.Length<=128&&p.ProgressionSources.All(NetworkCommandWire.Digest)&&p.ProgressionSources.Distinct().Count()==p.ProgressionSources.Length&&
            p.CaptureSources!=null&&p.CaptureSources.Length<=128&&p.CaptureSources.All(NetworkCommandWire.Digest)&&p.CaptureSources.Distinct().Count()==p.CaptureSources.Length&&
            (p.CaptureSources.Length==0||p.Successful.Length==0?p.CaptureStep==0:p.Successful.Contains(p.CaptureStep))&&
            (p.CompanionSource==null?p.CompanionStep==0&&p.CompanionGrants==null:NetworkCommandWire.Digest(p.CompanionSource)&&ValidGrantSteps(p.CompanionGrants,p.Successful)&&
                (p.Successful.Length==0?p.CompanionStep==0:p.Successful.Contains(p.CompanionStep)))&&
            p.WalletSources!=null&&p.WalletSources.Length<=128&&p.WalletSources.All(NetworkCommandWire.Digest)&&p.WalletSources.Distinct().Count()==p.WalletSources.Length;
        private static string PaymentIntent(Payment p)=>"card-pay/"+p.Play+"/"+p.Effects+(p.Successful.Length==0?"":"/"+p.Successful.Length);
        private static string Identity(OwnerRef player,string play)=>player.Id+"/"+play;
        private Result<Unit> ValidatePayment(NetworkActionContext<Payment> command)
        {
            var p=command.Payload;
            if(command.Scope.Kind!=ScopeKind.Battle || !scopes.IsLive(command.Scope) || !ValidPayment(p) || command.Player.Kind!=OwnerKind.Player ||
                command.IntentId!=PaymentIntent(p) || transport?.CurrentMembership.Members.Contains(command.Player.Id)!=true)
                return CostLedger.Fail(CoreErrorCode.NotAuthorized,"The payment evidence is outside the authenticated actor's current battle.");
            var key=(command.Scope,Identity(command.Player,p.Play));
            if(publicRows.TryGetValue(key,out var old) && (old.Definition!=p.Definition || old.VisualAction!=p.VisualAction || old.VisualBirth!=p.VisualBirth || old.Paid!=p.Debit || old.Delayed!=p.Delayed||old.TargetInstance!=p.Target||old.TargetGeneration!=p.TargetGeneration||old.OriginalHandCondition!=p.HandCondition||old.NativeAdventure!=p.NativeAdventure))
                return CostLedger.Fail(CoreErrorCode.Conflict,"The original accepted card or debit differs.");
            if(old!=null&&(old.OriginalFormTarget!=p.FormTarget||!old.CaptureSources.SequenceEqual(p.CaptureSources)||old.CaptureStep>0&&old.CaptureStep!=p.CaptureStep||old.CompanionSource!=p.CompanionSource||old.CompanionStep>0&&p.CompanionStep!=old.CompanionStep||
                p.Effects>=old.ExecutedEffects&&!PreservesGrants(old.CompanionGrants,p.CompanionGrants,old.SuccessfulEffectSteps)||
                old.CheckedStep>0&&old.CheckedStep!=p.PrizeStep||p.Effects>=old.ExecutedEffects&&old.CheckedOutcomes.Except(p.CheckedOutcomes).Any()||!old.WalletSources.SequenceEqual(p.WalletSources)||!old.ProgressionSources.SequenceEqual(p.ProgressionSources)||p.Effects>=old.ExecutedEffects&&old.SuccessfulEffectSteps.Except(p.Successful).Any()))
                return CostLedger.Fail(CoreErrorCode.Conflict,"The original card reward admission or successful steps differ.");
            return CostLedger.Ok();
        }
        private Result<string> AcceptPayment(IStagingContext stage,NetworkActionContext<Payment> c)
        {
            var p=c.Payload;var key=(c.Scope,Identity(c.Player,p.Play));var row=new PublicCardPlay(c.Player,p.Play,p.Definition,p.Debit,p.Effects,p.Delayed,p.Target,p.TargetGeneration,p.HandCondition,p.NativeAdventure,p.Successful,p.WalletSources,p.ProgressionSources,p.CompanionSource,p.CompanionStep,p.CaptureSources,p.CaptureStep,p.FormTarget){VisualAction=p.VisualAction,VisualBirth=p.VisualBirth,CheckedOutcomes=Array.AsReadOnly(p.CheckedOutcomes),CheckedStep=p.PrizeStep};
            row.CompanionGrants=p.CompanionGrants;
            var staged=operations.StageMemory(networkOwner!,stage,"combat/public-card/"+key.Item2,()=>ValidatePayment(c),()=>
            {
                if(!publicRows.TryGetValue(key,out var old)||old.ExecutedEffects<p.Effects||old.ExecutedEffects==p.Effects&&old.SuccessfulEffectSteps.Count<p.Successful.Length)publicRows[key]=row;
            },()=>{if(p.OwnerObservations!=null)ReceiveOriginalOwnerObservations?.Invoke(c.Scope,c.Player,p.Play,p.OwnerObservations);
                RecordPayment?.Invoke(c.Scope,publicRows[key]);transport?.ProjectionsChanged();Diag.For(Log, "combat.public-card-accepted")?.Write(
                    ("scope", c.Scope.InstanceId), ("player", c.Player.Id), ("play", p.Play),
                    ("effects", p.Effects));});
            return staged.IsSuccess?Result<string>.Success(new JObject{["play"]=p.Play,["effects"]=p.Effects}.ToString(Formatting.None)):Result<string>.Failure(staged.Error);
        }
        private void Publish(PlayAttempt attempt)
        {
            var b=attempt.Battle;
            RecordPhysicalPlay?.Invoke(b.Scope,b.Owner,attempt.Play,attempt.Cost.InstanceId,attempt.Definition,attempt.Target);
            var p=new Payment{Play=attempt.Play,Definition=attempt.Definition,VisualAction=attempt.VisualAction,VisualBirth=attempt.VisualBirth,Debit=attempt.Debit,Effects=attempt.Steps.Count,Delayed=attempt.Delayed,Target=attempt.Target,TargetGeneration=attempt.TargetGeneration,
                HandCondition=ReadOriginalHandCondition?.Invoke(b.Scope,attempt.Play)==true,OwnerObservations=ReadOriginalOwnerObservations?.Invoke(b.Scope,attempt.Play),NativeAdventure=attempt.NativeAdventure,
                PrizeStep=attempt.PrizeStep,CheckedOutcomes=attempt.CheckedOutcomes.ToArray(),Successful=attempt.Successful.ToArray(),WalletSources=attempt.WalletSources,ProgressionSources=attempt.ProgressionSources,CompanionSource=attempt.CompanionSource,CompanionStep=attempt.CompanionStep,CaptureSources=attempt.CaptureSources,CaptureStep=attempt.CaptureStep,FormTarget=attempt.FormTarget};
            var paid=new PublicCardPlay(b.Owner,p.Play,p.Definition,p.Debit,p.Effects,p.Delayed,p.Target,p.TargetGeneration,p.HandCondition,p.NativeAdventure,p.Successful,p.WalletSources,p.ProgressionSources,p.CompanionSource,p.CompanionStep,p.CaptureSources,p.CaptureStep,p.FormTarget){VisualAction=p.VisualAction,VisualBirth=p.VisualBirth,CheckedOutcomes=Array.AsReadOnly(p.CheckedOutcomes),CheckedStep=p.PrizeStep};
            // A later delayed step must not mutate an already submitted payment.
            if(attempt.CompanionGrants!=null)paid.CompanionGrants=p.CompanionGrants=new Dictionary<int,string>(attempt.CompanionGrants);
            if(p.FormTarget!=null)
                try{LocalFormPayment?.Invoke(b.Scope,paid);}catch(Exception error){Diag.For(Log, "career.form-payment")?.Write(("scope", b.Scope.InstanceId), ("play", p.Play), ("reason", error.GetBaseException()));}
            if(transport==null || !transport.CurrentMembership.Connected || transport.CurrentMembership.IsHost)
            {
                publicRows[(b.Scope,Identity(b.Owner,p.Play))]=paid;RecordPayment?.Invoke(b.Scope,paid);
                transport?.ProjectionsChanged();return;
            }
            if(transport.CurrentMembership.LocalMember!=b.Owner.Id)return;
            var key=(b.Scope,p.Play);
            if(!outbox.TryGetValue(key,out var pending) || pending.Payment.Effects<p.Effects||pending.Payment.Effects==p.Effects&&pending.Payment.Successful.Length<p.Successful.Length)
                outbox[key]=new Outbox{Scope=b.Scope,Payment=p};
            Flush();
        }
        private void Flush()
        {
            native?.CheckPaidContinuation();
            if(sender==null || transport==null || !transport.CurrentMembership.Connected || transport.CurrentMembership.IsHost)return;
            var now=RuntimeClock.Elapsed;
            foreach(var pair in outbox.ToArray())
            {
                var row=pair.Value;if(now<row.TryAfter || !scopes.IsLive(row.Scope))continue;row.TryAfter=now.Add(TimeSpan.FromSeconds(1));
                if(row.Ticket!=null)
                {
                    var result=sender.GetNetworkResult(row.Ticket);
                    if(result.IsSuccess && result.Value.Status==OperationStatus.Committed){outbox.Remove(pair.Key);continue;}
                    if(result.IsSuccess && result.Value.Status!=OperationStatus.Accepted)
                    {
                        string reason=result.Value.Error?.Message??result.Value.Status.ToString();
                        Diag.For(Log, "combat.public-card-rejected")?.Write(("play", row.Payment.Play), ("reason", reason));
                        outbox.Remove(pair.Key);PaymentProofRefused?.Invoke(row.Scope,row.Payment.Play,row.Payment.Successful,reason);continue;
                    }
                }
                var p=row.Payment;var sent=sender.SubmitNetworkAction(new NetworkActionRequest<Payment>(Protocol+"/"+PaymentAction,1,row.Scope,PaymentIntent(p),p));
                if(sent.IsSuccess)row.Ticket=sent.Value;
            }
        }
        private IReadOnlyDictionary<string,string> PublicSnapshot(ScopeRef scope)=>publicRows.Where(p=>p.Key.Item1.Equals(scope)).ToDictionary(p=>p.Key.Item2,p=>
            new JObject{["actor"]=p.Value.Player.Id,["play"]=p.Value.PlayId,["definition"]=p.Value.Definition,["visualAction"]=p.Value.VisualAction,["visualBirth"]=p.Value.VisualBirth,["paid"]=p.Value.Paid,["effects"]=p.Value.ExecutedEffects,["resolved"]=new JArray(p.Value.SuccessfulEffectSteps),["delayed"]=p.Value.Delayed,["target"]=p.Value.TargetInstance,["targetGeneration"]=p.Value.TargetGeneration}.ToString(Formatting.None));
        private void ApplyPublic(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
        {
            if(scope.Kind!=ScopeKind.Battle)return;
            var changes=new List<(string key,PublicCardPlay? value)>();
            foreach(var pair in delta)
            {
                if(pair.Value==null){changes.Add((pair.Key,null));continue;}
                var data=JObject.Parse(pair.Value);var p=new Payment{Play=(string)data["play"]!,Definition=(string)data["definition"]!,VisualAction=(string?)data["visualAction"]??"",VisualBirth=(string?)data["visualBirth"]??"",Debit=(int)data["paid"]!,
                    Effects=(int)data["effects"]!,Delayed=(bool)data["delayed"]!,Target=(string?)data["target"],TargetGeneration=(string?)data["targetGeneration"]};string member=(string)data["actor"]!;
                if(!ValidPayment(p)||string.IsNullOrWhiteSpace(member)||member+"/"+p.Play!=pair.Key)throw new InvalidOperationException("Invalid host public card summary.");
                p.Successful=data["resolved"]?.ToObject<int[]>()??Array.Empty<int>();
                if(!ValidPayment(p))throw new InvalidOperationException("Invalid successful effect identities.");
                changes.Add((pair.Key,new PublicCardPlay(new OwnerRef(OwnerKind.Player,member),p.Play,p.Definition,p.Debit,p.Effects,p.Delayed,p.Target,p.TargetGeneration,successful:p.Successful){VisualAction=p.VisualAction,VisualBirth=p.VisualBirth}));
            }
            foreach(var c in changes)if(c.value==null)publicRows.Remove((scope,c.key));else publicRows[(scope,c.key)]=c.value;
            observedPublicPayments.Add(scope);
            if(PublicPaymentsReceived!=null)foreach(Action<ScopeRef,IReadOnlyList<PublicCardPlay>> listener in PublicPaymentsReceived.GetInvocationList())
                try{listener(scope,changes.Where(c=>c.value!=null).Select(c=>c.value!).ToArray());}
                catch(Exception e){Diag.For(Log, "combat.payment-observer-failed")?.Write(("reason", e.GetBaseException()));}
        }
        private sealed partial class Bound
        {
            public Result<IReadOnlyList<PublicCardPlay>> GetPublishedPlays(ScopeRef scope)
            {
                var allowed=access.CheckRead(scope);if(!allowed.IsSuccess)return Result<IReadOnlyList<PublicCardPlay>>.Failure(allowed.Error);
                if(scope.Kind!=ScopeKind.Battle)return Result<IReadOnlyList<PublicCardPlay>>.Failure(CoreErrorCode.InvalidInput,"Expect a live battle scope.");
                return Result<IReadOnlyList<PublicCardPlay>>.Success(world.publicRows.Where(x=>x.Key.Item1.Equals(scope)).OrderBy(x=>x.Key.Item2,StringComparer.Ordinal).Select(x=>x.Value).ToArray());
            }
        }
    }
}
