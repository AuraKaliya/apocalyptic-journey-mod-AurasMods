using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Wallets;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Data.Save;

namespace Aura.Core.Adventure.Wallets
{
    internal sealed partial class CardWalletService
    {
        private sealed class Declaration
        {
            internal string Provider="";
            internal long Revision;
            internal CardWalletRewardDefinition Spec=null!;
            internal readonly HashSet<SessionAccess> Holders=new HashSet<SessionAccess>();
        }
        private readonly ScopeCatalog scopes;
        private readonly CombatCardService cards;
        private readonly NetworkActionService network;
        private readonly OperationCoordinator operations;
        private readonly SessionAccess host;
        private readonly WalletJournal journal;
        private readonly Action<string> log;
        private readonly string process=Guid.NewGuid().ToString("N");
        private readonly Dictionary<(string Provider,string Id),Declaration> declarations=new Dictionary<(string,string),Declaration>();
        private readonly Dictionary<(ScopeRef Battle,string Actor,string Play),Declaration[]> admissions=new Dictionary<(ScopeRef,string,string),Declaration[]>();
        private readonly Dictionary<(ScopeRef Battle,string Signature),Declaration> pastRules=new Dictionary<(ScopeRef,string),Declaration>();
        private readonly Dictionary<string,WalletOrder> pendingAdmissions=new Dictionary<string,WalletOrder>(StringComparer.Ordinal);
        private readonly Dictionary<string,WalletOrder> orders=new Dictionary<string,WalletOrder>(StringComparer.Ordinal);
        private readonly Dictionary<string,WalletOrder> replica=new Dictionary<string,WalletOrder>(StringComparer.Ordinal);
        private readonly Dictionary<string,string> localReasons=new Dictionary<string,string>(StringComparer.Ordinal);
        private long revision,sequence;
        private string currentSave="",currentHost="";
        private ScopeRef? replicaScope;
        private TimeSpan next;
        internal CardWalletService(ScopeCatalog scopes,CombatCardService cards,NetworkActionService network,OperationCoordinator ops,string dataRoot,Action<string> log)
        {
            this.scopes=scopes;this.cards=cards;this.network=network;operations=ops;this.log=log;
            host=new SessionAccess(scopes,"Core","CardWalletRewards",log);journal=new WalletJournal(dataRoot,log);
            ConfigureNetwork();cards.CaptureWalletSources=CaptureTerms;cards.RecordPayment+=Paid;network.Ticked+=Tick;scopes.Released+=Released;
        }
        private bool Authority=>host.HasLocalPlayer&&scopes.IsAuthority&&Mirror.NetworkServer.active&&(!network.CurrentMembership.Connected||network.CurrentMembership.IsHost);
        internal ICardWalletRewardApi Bind(SessionAccess owner)=>new Bound(this,owner);
        private sealed class Bound:ICardWalletRewardApi
        {
            private readonly CardWalletService world;private readonly SessionAccess owner;
            internal Bound(CardWalletService world,SessionAccess owner){this.world=world;this.owner=owner;}
            public Result<Revision> Register(CardWalletRewardDefinition definition)=>world.Define(owner,definition,null);
            public Result<Revision> Update(CardWalletRewardDefinition definition,Revision expected)=>world.Define(owner,definition,expected);
            public Result<Unit> Withdraw(string localId,Revision expected)
            {
                var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
                var id=(owner.Provider.Value,localId);
                if(!world.declarations.TryGetValue(id,out var r))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Unknown owned card wallet reward.");
                if(expected.Value!=r.Revision)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"Wallet reward declaration changed.");
                world.KeepRule(r);world.declarations.Remove(id);return Result<Unit>.Success(Unit.Value);
            }
            public Result<IReadOnlyList<CardWalletReceipt>> ReadOwn(ScopeRef adventure)
            {
                var ok=owner.CheckRead(adventure);if(!ok.IsSuccess)return Result<IReadOnlyList<CardWalletReceipt>>.Failure(ok.Error);
                if(adventure.Kind!=ScopeKind.Adventure||!owner.HasLocalPlayer)return Result<IReadOnlyList<CardWalletReceipt>>.Failure(CoreErrorCode.ScopeClosed,"Original adventure or local player is unavailable.");
                IEnumerable<WalletOrder> rows=world.Authority?world.orders.Values:world.replicaScope.Equals(adventure)?world.replica.Values:Array.Empty<WalletOrder>();
                return Result<IReadOnlyList<CardWalletReceipt>>.Success(rows.Where(r=>r.Actor==owner.LocalPlayer.Id).OrderBy(r=>r.Sequence)
                    .Select(r=>r.Receipt(r.Status==CardWalletStatus.Completed?world.CheckCompleted(r):world.localReasons.TryGetValue(r.Id,out var error)?error:null)).ToArray());
            }
        }
        private static bool Name(string? value)=>!string.IsNullOrWhiteSpace(value)&&value!.Length<=180&&!value.Any(char.IsControl);
        private Result<Revision> Define(SessionAccess owner,CardWalletRewardDefinition d,Revision? expected)
        {
            var ok=owner.CheckContentControl();if(!ok.IsSuccess)return Result<Revision>.Failure(ok.Error);
            if(d==null||!Name(d.LocalId)||!Name(d.Version)||!Name(d.NativeCard)||d.Gold<0||d.Truth<0||d.Gold==0&&d.Truth==0)
                return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"An owned reward, native card, version and positive wallet reward are required.");
            var id=(owner.Provider.Value,d.LocalId);declarations.TryGetValue(id,out var prior);
            if(expected.HasValue&&(prior==null||prior.Revision!=expected.Value.Value))return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"Wallet reward declaration changed.");
            bool same=prior!=null&&prior.Spec.NativeCard==d.NativeCard&&prior.Spec.Gold==d.Gold&&prior.Spec.Truth==d.Truth&&prior.Spec.Version==d.Version;
            if(prior!=null&&!same&&!expected.HasValue)return Result<Revision>.Failure(CoreErrorCode.Conflict,"An incompatible wallet reward already exists.");
            if(prior!=null&&!same)KeepRule(prior);
            if(!same)declarations[id]=prior=new Declaration{Provider=owner.Provider.Value,Revision=++revision,Spec=d};
            var row=prior!;
            if(row.Holders.Add(owner))owner.OnClose(()=>{row.Holders.Remove(owner);if(row.Holders.Count==0&&declarations.TryGetValue(id,out var active)&&ReferenceEquals(row,active)){KeepRule(row);declarations.Remove(id);}});
            return Result<Revision>.Success(new Revision(row.Revision));
        }
        private static string Signature(Declaration r)=>WalletOrder.Hash(new[]{r.Provider,r.Spec.LocalId,r.Spec.NativeCard,r.Spec.Version,
            r.Spec.Gold.ToString(System.Globalization.CultureInfo.InvariantCulture),r.Spec.Truth.ToString(System.Globalization.CultureInfo.InvariantCulture)});
        private IEnumerable<Declaration> LiveTerms(string card)=>declarations.Values.Where(r=>r.Spec.NativeCard==card&&r.Holders.Any(h=>h.IsActive));
        private string[] CaptureTerms(string card)=>LiveTerms(card).Select(Signature).OrderBy(s=>s,StringComparer.Ordinal).ToArray();
        internal (int Gold,int Truth)[] SeatTerms(string card)=>LiveTerms(card).OrderBy(r=>r.Provider,StringComparer.Ordinal)
            .ThenBy(r=>r.Spec.LocalId,StringComparer.Ordinal).Select(r=>(r.Spec.Gold,r.Spec.Truth)).ToArray();
        private void KeepRule(Declaration r){foreach(var battle in scopes.OfKind(ScopeKind.Battle))pastRules[(battle,Signature(r))]=r;}
        private void Paid(ScopeRef battle,PublicCardPlay play)
        {
            if(!Authority||!play.NativeAdventure||!scopes.IsLive(battle)||battle.Kind!=ScopeKind.Battle||!cards.Current.Equals(battle)||
                cards.Source is not NativeCombatCards||FightManager.Instance==null||FightManager.Instance.IsFake||FightPlayer.Instance?.Status==null)return;
            try
            {
                var key=(battle,play.Player.Id,play.PlayId);
                if(!admissions.TryGetValue(key,out var rows))
                    admissions[key]=rows=declarations.Values.Concat(pastRules.Where(p=>p.Key.Battle.Equals(battle)).Select(p=>p.Value)).Where(r=>r.Spec.NativeCard==play.Definition)
                        .GroupBy(Signature).Where(g=>play.WalletSources.Contains(g.Key)).Select(g=>g.First()).OrderBy(r=>r.Provider,StringComparer.Ordinal).ThenBy(r=>r.Spec.LocalId,StringComparer.Ordinal).ToArray();
                if(rows.Length==0||play.SuccessfulEffectSteps.Count==0)return;
                var save=WalletNative.CurrentSave()??throw new InvalidOperationException("The original paid card has no native adventure.");
                EnsureHost(save);
                foreach(var rule in rows)foreach(int step in play.SuccessfulEffectSteps)
                {
                    var d=rule.Spec;var order=new WalletOrder{Save=currentSave,Host=currentHost,Actor=play.Player.Id,Play=play.PlayId,Step=step,Provider=rule.Provider,
                        LocalId=d.LocalId,Version=d.Version,Card=d.NativeCard,Gold=d.Gold,Truth=d.Truth};
                    order.Id=order.Identity();if(orders.ContainsKey(order.Id)||pendingAdmissions.ContainsKey(order.Id))continue;
                    order.Sequence=++sequence;pendingAdmissions[order.Id]=order;
                }
                PersistAdmissions();next=TimeSpan.MinValue;
            }
            catch(Exception error){Issue("payment/"+play.PlayId,error.GetBaseException().Message);}
        }
        private void PersistAdmissions()
        {
            foreach(var r in pendingAdmissions.Values.Where(p=>p.Save==currentSave&&p.Host==currentHost).OrderBy(p=>p.Sequence).ToArray())
            {
                journal.SaveOrder(r);orders[r.Id]=r;pendingAdmissions.Remove(r.Id);Diag.For(log, "wallet.admitted")?.Write(
                    ("operation", r.Id), ("player", r.Actor), ("play", r.Play),
                    ("step", r.Step));
                network.ProjectionsChanged();
            }
        }
        private void EnsureHost(SaveInfo save)
        {
            string id=WalletNative.SaveId(save),member=host.LocalPlayer.Id;if(id==currentSave&&member==currentHost)return;
            var restored=journal.List(member,id).ToArray();orders.Clear();foreach(var r in restored)orders[r.Id]=r;
            currentSave=id;currentHost=member;sequence=restored.Select(o=>o.Sequence).DefaultIfEmpty().Max();network.ProjectionsChanged();
        }
        private void Tick()
        {
            if(!host.HasLocalPlayer||RuntimeClock.Elapsed<next)return;next=RuntimeClock.AfterMilliseconds(450);
            try
            {
                var active=scopes.OfKind(ScopeKind.Adventure).LastOrDefault();if(active.Kind!=ScopeKind.Adventure)return;
                if(Authority)
                {
                    var save=WalletNative.CurrentSave();if(save==null)return;EnsureHost(save);PersistAdmissions();
                    foreach(var unsaved in unsealedJournal.ToArray())if(orders.TryGetValue(unsaved,out var original))Persist(original);
                    PollCompleted(save);
                    foreach(var row in orders.Values.Where(o=>o.Status!=CardWalletStatus.Completed&&o.Status!=CardWalletStatus.Cancelled).OrderBy(o=>o.Sequence).GroupBy(o=>o.Actor).Select(g=>g.First()).ToArray())
                    {
                        try{if(unsealedJournal.Contains(row.Id))Persist(row);HostStep(save,row);if(row.Actor==host.LocalPlayer.Id)PersonalStep(active,row);}
                        catch(Exception e){if(row.OriginalGoldBaseline){row.OriginalGoldBaseline=false;network.ProjectionsChanged();}Issue(row.Id,e.GetBaseException().Message);}
                    }
                }
                else if(replicaScope.Equals(active))
                {
                    var original=replica.Values.Where(o=>o.Status!=CardWalletStatus.Completed&&o.Status!=CardWalletStatus.Cancelled&&o.Actor==host.LocalPlayer.Id).OrderBy(o=>o.Sequence).FirstOrDefault();
                    if(original!=null)try{PersonalStep(active,original);}catch(Exception e){Issue(original.Id,e.GetBaseException().Message);}
                }
            }
            catch(Exception e){Issue("runtime",e.GetBaseException().Message);}
        }
        private void Issue(string key,string reason)
        {
            if(localReasons.TryGetValue(key,out var previous)&&previous==reason)return;
            localReasons[key]=reason;Diag.For(log, "wallet.needs-reconciliation")?.Write(("operation", key), ("reason", reason));
        }
        private void Persist(WalletOrder order)
        {
            unsealedJournal.Add(order.Id);journal.SaveOrder(order);unsealedJournal.Remove(order.Id);localReasons.Remove(order.Id);network.ProjectionsChanged();
            Diag.For(log, "wallet.phase")?.Write(
                ("operation", order.Id), ("player", order.Actor), ("save", order.Save),
                ("phase", order.Status), ("reason", order.Reason));
        }
        private void Released(ScopeRef scope)
        {
            foreach(var k in admissions.Keys.Where(k=>k.Battle.Equals(scope)).ToArray())admissions.Remove(k);
            foreach(var k in pastRules.Keys.Where(k=>k.Battle.Equals(scope)).ToArray())pastRules.Remove(k);
            if(scope.Kind==ScopeKind.Adventure){replica.Clear();replicaScope=null;reports.Clear();orders.Clear();completedGoldErrors.Clear();replicaErrors.Clear();nextAudit=TimeSpan.MinValue;currentSave="";currentHost="";}
        }
        internal void Close()
        {
            cards.CaptureWalletSources=null;cards.RecordPayment-=Paid;network.Ticked-=Tick;scopes.Released-=Released;projection.Dispose();CloseNative();host.Close();
            orders.Clear();pendingAdmissions.Clear();replica.Clear();declarations.Clear();admissions.Clear();reports.Clear();
        }
    }
}
