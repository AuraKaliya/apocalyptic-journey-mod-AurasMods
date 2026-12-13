using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Data.Save;

namespace Aura.Core.Companions.Collection
{
    internal sealed partial class CompanionCaptureService
    {
        private const string Provider="Core/Companions";
        private readonly ScopeCatalog scopes;
        private readonly NetworkActionService network;
        private readonly OperationCoordinator operations;
        private readonly CompanionCollectionService collections;
        private readonly ICompanionCollectionApi documents;
        private readonly ICombatEffectsApi effects;
        private readonly ICombatCardApi cards;
        private readonly SessionAccess owner;
        private readonly INetworkActionApi commands;
        private readonly CaptureLedger ledger;
        private readonly Action<string> log;
        private readonly IDisposable projection;
        private readonly Dictionary<string,Rule> rules=new Dictionary<string,Rule>(StringComparer.Ordinal);
        private readonly Dictionary<string,Target> targets=new Dictionary<string,Target>(StringComparer.Ordinal);
        private readonly Dictionary<string,(string Variant,string Token)> liveForms=new Dictionary<string,(string,string)>(StringComparer.Ordinal);
        private readonly Dictionary<string,CaptureOrder> inbox=new Dictionary<string,CaptureOrder>(StringComparer.Ordinal);
        private readonly Dictionary<string,NativeCaptureTarget> native=new Dictionary<string,NativeCaptureTarget>(StringComparer.Ordinal);
        private readonly Dictionary<string,ScopeRef> nativeScopes=new Dictionary<string,ScopeRef>(StringComparer.Ordinal);
        private readonly Dictionary<string,long> sends=new Dictionary<string,long>(StringComparer.Ordinal);
        private readonly Dictionary<string,CaptureOffer> replicaOffers=new Dictionary<string,CaptureOffer>(StringComparer.Ordinal);
        private CaptureBook? book;private string room="",save="",local="",lastError="";
        private bool enabled,dirty,closed,pumping;
        private NativeCaptureTerminal? terminal;
        private long nextTick;
        private sealed class Rule
        {
            internal readonly CapturePolicy Spec;internal readonly string Id,Signature;
            internal readonly HashSet<SessionAccess> Holders=new HashSet<SessionAccess>();
            internal Rule(string id,CapturePolicy spec)
            {
                Id=id;Spec=spec;var data=Newtonsoft.Json.Linq.JObject.FromObject(spec);
                if(spec.TerminalProfiles.Count==0&&!spec.RequireOriginalArtwork&&!spec.RequireOwnerDictionaryUnlock)
                {data.Remove(nameof(spec.TerminalProfiles));data.Remove(nameof(spec.RequireOriginalArtwork));data.Remove(nameof(spec.RequireOwnerDictionaryUnlock));}
                Signature=CaptureLedger.Key(id,data.ToString(Newtonsoft.Json.Formatting.None));
            }
        }
        private sealed class Target
        {
            public string Id="",Instance="",Enemy="",Variant="",Name="",Battle="";
            public int Hp,MaxHp;
        }
        internal CompanionCaptureService(ScopeCatalog scopes,OperationCoordinator operations,NetworkActionService network,CompanionCollectionService collections,
            ICombatEffectsApi effects,ICombatCardApi cards,string dataRoot,Action<string> log)
        {
            this.scopes=scopes;this.operations=operations;this.network=network;this.collections=collections;this.effects=effects;this.cards=cards;this.log=log;
            ledger=new CaptureLedger(dataRoot);owner=new SessionAccess(scopes,Provider,"Capture",log);documents=collections.Bind(owner);commands=network.Bind(owner);
            Register<Proposal>("RequestCapture",ScopeKind.Battle,ValidateRequest,StageRequest);
            Register<Acknowledgment>("CaptureFileProof",ScopeKind.Runtime,ValidateAck,StageAck);
            projection=network.RegisterMemberProjection("Companions.Capture.v1",Project,Apply);
            network.MembershipChanged+=Membership;network.Ticked+=Tick;scopes.Released+=Released;
        }
        private void Register<T>(string name,ScopeKind kind,Func<NetworkActionContext<T>,Result<Unit>> validate,Func<IStagingContext,NetworkActionContext<T>,Result<string>> stage)
        {
            var added=commands.RegisterNetworkAction(new NetworkActionSpec(name,1,kind,NetworkInitiator.RoomMember,"Companions.Authenticated."+name,"Companions."+name,"Companions.Capture.v1"),validate,stage);
            if(!added.IsSuccess)throw new InvalidOperationException(added.Error.Message);
        }
        internal ICompanionCaptureApi Bind(SessionAccess access)=>new Api(this,access,network.Bind(access));
        internal void AttachNative(){terminal??=new NativeCaptureTerminal(log);enabled=true;}
        internal void Close()
        {closed=true;network.MembershipChanged-=Membership;network.Ticked-=Tick;scopes.Released-=Released;terminal?.Dispose();projection.Dispose();Reset();owner.Close();rules.Clear();}
        private void Membership(NetworkMembership m)
        {if(room!=m.RoomId||local!=m.LocalMember){Reset();room=m.RoomId;local=m.LocalMember;}}
        private void Reset()
        {foreach(var job in replicaJobs.Values)CloseReplica(job);replicaJobs.Clear();observedOffers.Clear();book=null;save="";targets.Clear();liveForms.Clear();replicaOffers.Clear();inbox.Clear();native.Clear();nativeScopes.Clear();sends.Clear();observedRemoval.Clear();pendingCards.Clear();playedEffects.Clear();notices.Clear();history.Clear();paidOffers.Clear();dirty=true;nextTick=0;}
        private void Released(ScopeRef scope)
        {
            if(scope.Kind!=ScopeKind.Battle)return;
            foreach(var k in history.Keys.Where(k=>k.Item1.Equals(scope)).ToArray())history.Remove(k);
            foreach(var k in paidOffers.Keys.Where(k=>k.Item1.Equals(scope)).ToArray())paidOffers.Remove(k);
            foreach(var key in nativeScopes.Where(p=>p.Value.Equals(scope)).Select(p=>p.Key).ToArray())
            {native.Remove(key);nativeScopes.Remove(key);targets.Remove(key);}
            foreach(var job in replicaJobs.Values.Where(j=>j.Scope.Equals(scope)).ToArray())CloseReplica(job);
            foreach(var k in replicaOffers.Where(p=>p.Value.Battle.Equals(scope)).Select(p=>p.Key).ToArray())replicaOffers.Remove(k);
            foreach(var k in liveForms.Where(p=>!nativeScopes.ContainsKey(p.Value.Token)).Select(p=>p.Key).ToArray())liveForms.Remove(k);
            foreach(var entry in pendingCards.Values.Where(p=>p.Battle.Equals(scope)).ToArray())pendingCards.Remove(entry.Play);
            playedEffects.Clear();
            dirty=true;
        }
        private static Result<Unit> Ok()=>Result<Unit>.Success(Unit.Value);
        private static Result<T> Fail<T>(CoreErrorCode code,string why)=>Result<T>.Failure(code,why);
        private static bool Named(string? value,int max=150)=>!string.IsNullOrWhiteSpace(value)&&value!.Length<=max&&value==value.Trim()&&!value.Any(char.IsControl);
        private static bool LocalId(string? id)=>Named(id,100)&&id!.IndexOfAny(new[]{'/','\\'})<0;
        private bool Host=>network.CurrentMembership.Connected&&network.CurrentMembership.IsHost&&owner.IsAuthority;
        private ScopeRef? Battle=>scopes.OfKind(ScopeKind.Battle).Where(s=>s.Owner.Equals(OwnerRef.System)).Select(s=>(ScopeRef?)s).LastOrDefault();
        private bool Prepare()
        {
            var member=network.CurrentMembership;
            if(!enabled||!member.Connected||!owner.IsProfileReady||member.LocalMember!=owner.LocalPlayer.Id||RoleTable.Instance?.Id!=member.LocalMember)return false;
            Membership(member);
            if(!Host)return true;
            var active=GameSaveManager.GetNowSave();if(active==null||string.IsNullOrWhiteSpace(active.Name)||string.IsNullOrWhiteSpace(active.CreatedTime)){if(book!=null)Reset();return false;}
            string key=CaptureLedger.Key(member.HostMember,active.Name,active.CreatedTime);
            if(book==null||save!=key){Reset();book=ledger.Open(key,member.HostMember);save=key;dirty=true;}
            return true;
        }
        private void Store(CaptureOrder order)
        {
            var current=book??throw new InvalidOperationException("The original host save is unavailable.");
            if(current.Save!=order.Save||current.Host!=order.Host||!Host)throw new InvalidOperationException("The original authority changed.");
            current.Orders[order.Id]=order;
            try{ledger.Save(current);}catch{book=null;throw;}
            dirty=true;
            Diag.For(log, "capture.progress")?.Write(
                ("operation", order.Operation), ("capture", order.Id), ("player", order.Player),
                ("target", order.Target), ("state", order.Status), ("fileStep", order.Work),
                ("fileRevision", order.FileRevision), ("roll", order.Roll), ("actualCost", order.Cost),
                ("reason", order.Reason));
        }
        private void Tick()
        {
            if(closed||!enabled||pumping||System.Diagnostics.Stopwatch.GetTimestamp()<nextTick)return;
            nextTick=System.Diagnostics.Stopwatch.GetTimestamp()+System.Diagnostics.Stopwatch.Frequency/4;pumping=true;
            try
            {
                if(!Prepare())return;
                if(Host){ObserveTargets();AdvanceWorld();}
                else BindReplicas();
                AdvanceOwner();
                AdvanceCards();
                if(Host&&dirty){dirty=false;network.ProjectionsChanged();}
                lastError="";
            }
            catch(Exception ex){string reason=ex.GetBaseException().Message;if(reason!=lastError){Diag.For(log, "capture.deferred")?.Write(("reason", reason));lastError=reason;}}
            finally{pumping=false;}
        }
        private void ObserveTargets()
        {
            if(Battle is not ScopeRef b||rules.Count==0&&history.Count==0&&(book?.Orders.Count??0)==0)return;
            var snap=effects.GetCombatSnapshot(b);if(!snap.IsSuccess)return;
            // Once the roll has passed, the captured individual is reserved even if its
            // current phase changes while the owner persists the original form.
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var order in book!.Orders.Values.Where(o=>o.PinsIndividual&&o.Battle==b.InstanceId))
                if(native.TryGetValue(order.Target,out var held)&&held.SameBody)seen.Add(order.Target);
            foreach(var unit in snap.Value.Units.Where(u=>u.Team==CombatTeam.Enemies&&!u.Dead&&u.CurHp>0))
            {
                string source=CaptureLedger.Key(save,b.InstanceId,unit.InstanceId,unit.Unit.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture));
                NativeCaptureTarget? bound=null;
                if(liveForms.TryGetValue(source,out var form))native.TryGetValue(form.Token,out bound);
                if(bound!=null&&seen.Contains(form.Token)&&bound.Matches(unit.Unit))continue;
                if(bound==null||!bound.Live){var result=NativeCaptureTarget.Bind(effects,unit.Unit);if(!result.IsSuccess||!result.Value.Live)continue;bound=result.Value;}
                string variant=bound.Variant;
                if(form.Token==null||form.Variant!=variant||!ReferenceEquals(native[form.Token],bound))
                {
                    form=(variant,CaptureLedger.Key(source,variant,Guid.NewGuid().ToString("N")));liveForms[source]=form;native[form.Token]=bound;nativeScopes[form.Token]=b;
                }
                string key=form.Token;
                seen.Add(key);
                if(targets.TryGetValue(key,out var old)&&old.Hp==unit.CurHp&&old.MaxHp==unit.MaxHp)continue;
                targets[key]=new Target{Id=key,Instance=unit.InstanceId,Battle=b.InstanceId,Enemy=bound.Definition,Variant=bound.Variant,Hp=unit.CurHp,MaxHp=unit.MaxHp,Name=unit.Name};dirty=true;
            }
            foreach(var key in targets.Keys.Where(k=>!seen.Contains(k)).ToArray()){targets.Remove(key);dirty=true;}
            foreach(var key in liveForms.Where(p=>!seen.Contains(p.Value.Token)).Select(p=>p.Key).ToArray())liveForms.Remove(key);
        }
        private static int Chance(int basis,int bonus,Target t)=>basis+(int)((long)bonus*Math.Max(0,t.MaxHp-t.Hp)/Math.Max(1,t.MaxHp));
        private bool Occupied(string target)=>book!.Orders.Values.Any(o=>o.Target==target&&o.HoldsTarget);
        private int Remaining(string player,string battle,string policy,int budget)=>Math.Max(0,budget-(int)Math.Min(int.MaxValue,book!.Orders.Values.Where(o=>o.Battle==battle&&o.Player==player&&o.Policy==policy).Sum(o=>(long)o.Cost)));
    }
}
