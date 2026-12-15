#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Rewards;
using Aura.Core.Hosting.Modules;
using Aura.Core.Registration;
using Aura.Core.Rewards;
using Aura.Core.State.Transactions;

namespace Aura.Economy.Tests
{
    public static class RewardContractChecks
    {
        private static void Assert(bool condition,string detail)
        { if (!condition) throw new InvalidOperationException("Reward contract: " + detail); }
        private static T Take<T>(Result<T> value) => value.IsSuccess ? value.Value : throw new InvalidOperationException(value.Error.Code + ": " + value.Error.Message);
        private static void Fail<T>(Result<T> value,CoreErrorCode code) =>
            Assert(!value.IsSuccess && value.Error.Code == code,"expected " + code + (value.IsSuccess ? " (accepted)" : " got " + value.Error.Code));

        private sealed class Surface : IRewardSurface, IRewardGrantSource, IRewardAccount
        {
            internal Fixture World = null!;
            internal RewardLedger Ledger = null!;
            internal readonly Dictionary<RewardRow,string> Pending = new Dictionary<RewardRow,string>();
            internal readonly List<string> Bag = new List<string>(), Relics = new List<string>();
            internal readonly HashSet<string> PhysicalCards = new HashSet<string>(StringComparer.Ordinal);
            internal readonly List<float[]> DrawWeights = new List<float[]>();
            internal int Money, Capacity = 5, Draws, Attempts;
            internal bool Refuse, Empty;
            internal readonly WeightedRewardCard[] Native = {new WeightedRewardCard("one",8),new WeightedRewardCard("two",5),new WeightedRewardCard("three",2)};
            public IRewardAccount Account=>this;
            public string Save { get; set; } = "persistent-adventure";
            public string Player=>World.Scopes.LocalPlayer.Id;
            public int Wallet=>Money;
            public int CountInstance(RewardGrantKind kind,string id) => kind==RewardGrantKind.Card ? PhysicalCards.Count(c=>c==id) : Relics.Count(c=>c==id);
            public RewardGrantPlan? Describe(RewardRow row,RewardClaim claim)
            {
                if(claim.Slot>=0)return new RewardGrantPlan(RewardGrantKind.Card,claim.NativeId,"selected/"+row.Id+"/"+row.Version+"/"+claim.Slot,Money,row.Id);
                if(row.Item.Kind==RewardEntryKind.Money)return new RewardGrantPlan(RewardGrantKind.Money,null,null,Money+row.Item.Amount,row.Id);
                if(row.Item.Kind==RewardEntryKind.Relic)return new RewardGrantPlan(RewardGrantKind.Relic,row.Item.NativeId,Pending[row],Money,row.Id,Pending[row]);
                return null;
            }
            public Result<Unit> Verify(RewardEntrySpec item) => item.NativeId == "missing" ? RewardRules.Reject(CoreErrorCode.SourceUnavailable,"unknown relic") : RewardRules.Ok();
            public Result<Unit> Replace(IReadOnlyList<RowMutation> changes)
            {
                if (Refuse || changes.Any(c=>c.After?.Item.NativeId=="cannotBind")) return RewardRules.Reject(CoreErrorCode.Conflict,"native button binding rejected");
                var work = new Dictionary<RewardRow,string>(Pending);
                foreach (var change in changes)
                {
                    if (change.Before != null && !work.Remove(change.Before)) return RewardRules.Reject(CoreErrorCode.Conflict,"missing pending row");
                    if (change.After != null) work.Add(change.After,Guid.NewGuid().ToString("N"));
                }
                Pending.Clear(); foreach (var item in work) Pending.Add(item.Key,item.Value); return RewardRules.Ok();
            }
            public Result<Unit> CheckClaim(RewardRow row,RewardClaim claim) => claim.Slot >= 0 && Bag.Count >= Capacity ?
                RewardRules.Reject(CoreErrorCode.Conflict,"full") : claim.Slot < 0 && !Pending.ContainsKey(row) ?
                    RewardRules.Reject(CoreErrorCode.StaleRevision,"unavailable button") : RewardRules.Ok();
            public IReadOnlyList<WeightedRewardCard> ReadEligible(RewardRow row) => Empty ? Array.Empty<WeightedRewardCard>() : Native;
            public void Claim(RewardRow row,RewardClaim claim)
            {
                if (claim.Slot >= 0) { Bag.Add(claim.NativeId!);PhysicalCards.Add(Describe(row,claim)!.Instance!);return; }
                string physical = Pending[row]; Pending.Remove(row);
                if (row.Item.Kind == RewardEntryKind.Money) Money += row.Item.Amount;
                if (row.Item.Kind == RewardEntryKind.Relic) Relics.Add(physical);
                if (row.Item.Kind == RewardEntryKind.CardChoice)
                {
                    var cards = Draw(row,false);
                    if (cards.IsSuccess) World.Service.ChoiceBound(Ledger,row,cards.Value);
                    else World.Service.ChoiceClosed(Ledger,row);
                }
            }
            private Result<string[]> Draw(RewardRow row,bool refresh)
            {
                Attempts++;
                if (Empty) return Result<string[]>.Failure(CoreErrorCode.SourceUnavailable,"empty pool");
                var cards = World.Service.DrawWeights(Ledger,row,Native,refresh);
                DrawWeights.Add(cards.Select(c => c.Weight).ToArray());
                if (cards.Count == 0) return Result<string[]>.Failure(CoreErrorCode.InvalidInput,"empty");
                int start = Draws++;
                return Result<string[]>.Success(Enumerable.Range(0,3).Select(i => cards[(i+start)%cards.Count].NativeId).ToArray());
            }
            public Result<string[]> Refresh(RewardRow row) => Draw(row,true);
            public void Abandon(RewardRow row) { }
            internal int ExitBalance => Pending.Keys.Sum(x => x.Item.Kind == RewardEntryKind.Money ? x.Item.Amount :
                x.Item.Kind == RewardEntryKind.Relic ? 140 : x.Item.Kind == RewardEntryKind.CardChoice ? 10 : 0);
        }
        private sealed class Fixture
        {
            internal readonly ScopeCatalog Scopes;
            internal readonly SessionAccess A,B,Host;
            internal readonly RegistrationRegistry Hooks;
            internal readonly OperationCoordinator Ops;
            internal readonly RewardService Service;
            internal readonly ScopeRef Adventure,Battle;
            internal readonly IRewardApi ApiA,ApiB;
            internal readonly IOperationApi Commands;
            internal readonly List<string> Logs = new List<string>();
            internal readonly Surface Surface = new Surface();
            internal RewardLedger Ledger = null!;
            internal Fixture(string root)
            {
                Scopes = new ScopeCatalog("reward-fixture",1,Logs.Add);
                A = new SessionAccess(Scopes,"AtlasA","Runtime",Logs.Add); B = new SessionAccess(Scopes,"AtlasB","Runtime",Logs.Add);
                Host = new SessionAccess(Scopes,"Core","Runtime",Logs.Add);
                Hooks = new RegistrationRegistry(Scopes.Contains,Logs.Add,BattleRewardPoints.All);
                Ops = new OperationCoordinator(root,Logs.Add); Commands = Ops.Bind(A);
                Service = new RewardService(Scopes,Hooks,Ops,Host,Logs.Add,root); Surface.World = this;
                Service.CurrentAccount = () => Surface;
                ApiA = Service.Bind(A); ApiB = Service.Bind(B);
                Scopes.Released += Service.CloseScope;
                Adventure = Scopes.Open(ScopeKind.Adventure,Scopes.Root,OwnerRef.System,"map");
                Battle = Scopes.Open(ScopeKind.Battle,Adventure,OwnerRef.System,"fight");
            }
            internal RewardLedger Open(RewardOrigin origin = RewardOrigin.Victory)
            {
                Surface.Ledger = Ledger = Service.Open(Surface,Adventure,origin == RewardOrigin.Victory ? Battle : (ScopeRef?)null,
                    Guid.NewGuid().ToString("N"),origin,"Normal","");
                return Ledger;
            }
            internal RewardRow Native(string id,RewardEntryKind kind,int value = 0,string? nativeId = null)
            {
                var row = new RewardRow(id,"Game",new RewardEntrySpec(kind,value,nativeId));
                Surface.Pending.Add(row,Guid.NewGuid().ToString("N")); Service.NativeRow(Ledger,row); return row;
            }
            internal IWriteTransaction Begin(string intent) => Take(Commands.BeginOperation(new OperationRequest(Ledger.Scope,intent,Scopes.LocalPlayer,"RewardProbe"))).Transaction!;
            internal Receipt Commit(IWriteTransaction tx)
            { var r = Take(Commands.Commit(tx)); Assert(r.Status == OperationStatus.Committed,r.Reason); return r; }
            internal void Claim(RewardRow row,string intent,int slot = -1)
            {
                var tx = Begin(intent);
                Take(ApiA.ClaimReward(tx,new RewardClaim(row.Id,new Revision(row.Version),slot,slot < 0 ? null : row.Candidates[slot])));
                Commit(tx);
            }
            internal void Refresh(RewardRow row,string intent)
            { var tx = Begin(intent); Take(ApiA.RefreshChoice(tx,new ChoiceRefresh(row.Id,new Revision(row.Version)))); Commit(tx); }
            internal void Append(SessionAccess owner,IRewardApi api,string id,RewardEntrySpec item)
            {
                var registry = Hooks.Bind(owner);
                Take(registry.RegisterHandler(new HandlerSpec<string>("handler-" + id,Scopes.Root,"1"),ctx =>
                { var result = api.AppendReward(ctx.Staging,id,item); return result.IsSuccess ? RewardRules.Ok() : Result<Unit>.Failure(result.Error); }));
                Take(registry.RegisterHook(new HookDeclaration("append-" + id,Scopes.Root,"handler-" + id,"1",new[]{"Victory"}),
                    BattleRewardPoints.EntriesReady,ctx => Result<StepPlan>.Success(new StepPlan(PlannedStep.Create(id,new HandlerRef("handler-" + id,"1"),id)))));
            }
        }

        public static void Run(string root)
        {
            int i = 0;
            Fixture New() => new Fixture(Path.Combine(root,"rewards-" + ++i));
            foreach (bool reverse in new[]{false,true}) Edits(New(),reverse);
            foreach (bool weight in new[]{false,true}) foreach (bool append in new[]{false,true}) DrawMatrix(New(),weight,append);
            PersonalRefresh(New()); ChoiceLifecycle(New()); Recovery(New()); Sources(New()); Competing(New());
            foreach (bool reverse in new[]{false,true}) foreach(string failure in new[]{"missing","cannotBind","throws","malformed"})
                IndependentRejection(New(),reverse,failure);
            PreviousWeights(New());
            Console.WriteLine("Rewards: native liabilities, rollback, member identity, filtered sources, weighted draws, stale candidates, mixed transactions, refresh, capacity, abandonment and scoped hooks passed.");
        }
        public static void Interrupt(string root)
        {
            string data=Path.Combine(root,"reward-durable");
            var f=new Fixture(data);f.Open();
            var money=f.Native("Game/7",RewardEntryKind.Money,7);f.Claim(money,"pay-seven");
            var paid=money.GrantOperation!.Value;
            var missingClose=new OperationId("interrupted-exit");
            f.Service.BeginGrant(f.Ledger,"ExitConversion","Game","BattleRewardsUI",missingClose,
                new RewardGrantPlan(RewardGrantKind.ExitConversion,null,null,17,"Game/3"));
            var cut=new OperationId("interrupted-card");
            f.Service.BeginGrant(f.Ledger,"AtlasA/card","AtlasA","Runtime",cut,
                new RewardGrantPlan(RewardGrantKind.Card,"one","physical-card-8",7,"AtlasA/card","physical-card-8"));
            // The independent native save fixture is durable. Stop before completing the Core receipt.
            f.Surface.PhysicalCards.Add("physical-card-8");
            Directory.CreateDirectory(root);
            File.WriteAllLines(Path.Combine(root,"native-reward-account.txt"),new[]{paid.Value,missingClose.Value,cut.Value,"physical-card-8","17"});
            f.Service.End(f.Ledger);
            var receipt=Take(f.ApiA.GetGrantReceipt(f.Adventure,f.Scopes.LocalPlayer,paid));
            Assert(receipt.Status==RewardGrantStatus.Observed && receipt.WalletBefore==0 && receipt.WalletAfter==7 && receipt.Provider=="Game",
                "closed interaction lost its durable original payment");
            Console.WriteLine("Reward interruption fixture saved original operations and separate native state.");
        }
        public static void Reopen(string root)
        {
            var lines=File.ReadAllLines(Path.Combine(root,"native-reward-account.txt"));
            var f=new Fixture(Path.Combine(root,"reward-durable"));f.Surface.Money=int.Parse(lines[4]); f.Surface.PhysicalCards.Add(lines[3]);
            var paid=Take(f.ApiA.GetGrantReceipt(f.Adventure,f.Scopes.LocalPlayer,new OperationId(lines[0])));
            Assert(paid.Status==RewardGrantStatus.Observed && paid.WalletAfter==7 && paid.WalletNow==17 &&
                paid.Affected.Contains("Game/7")&&paid.CallerProvider=="AtlasA","reopen lost original amount, source or receiver");
            var card=Take(f.ApiA.GetGrantReceipt(f.Adventure,f.Scopes.LocalPlayer,new OperationId(lines[2])));
            Assert(card.Status==RewardGrantStatus.VerifiedAfterReopen&&card.InstanceId==lines[3]&&card.NativeId=="one"&&f.Surface.PhysicalCards.Count==1,
                "confirmed physical object must not be reissued");
            var exit=Take(f.ApiA.GetGrantReceipt(f.Adventure,f.Scopes.LocalPlayer,new OperationId(lines[1])));
            Assert(exit.Status==RewardGrantStatus.NeedsReconciliation && exit.ExpectedWallet==17 && exit.WalletNow==17 && f.Surface.Money==17,
                "fungible balance alone cannot replay or verify a missing exit completion");
            Fail(f.ApiA.GetGrantReceipt(f.Adventure,new OwnerRef(OwnerKind.Player,"someone-else"),new OperationId(lines[0])),CoreErrorCode.NotAuthorized);
            f.Surface.Save="other-save";
            Fail(f.ApiA.GetGrantReceipt(f.Adventure,f.Scopes.LocalPlayer,new OperationId(lines[0])),CoreErrorCode.SourceUnavailable);
            Console.WriteLine("Reward reopen verified historical payment, exact physical card, isolated save and beneficiary; ambiguous exit remained unissued.");
        }
        private static void Edits(Fixture f,bool reverse)
        {
            var l = f.Open();
            var a = f.Native("coinA",RewardEntryKind.Money,7);
            var b = f.Native("coinB",RewardEntryKind.Money,7);
            var oldRelic = f.Native("rA",RewardEntryKind.Relic,nativeId:"same");
            var keepRelic = f.Native("rB",RewardEntryKind.Relic,nativeId:"same");
            string kept = f.Surface.Pending[keepRelic];
            void Register(SessionAccess owner,IRewardApi api,string id,params RewardEntryEdit[] edits)
            {
                Take(f.Hooks.Bind(owner).RegisterHook(new HookDeclaration(id,f.Scopes.Root,id,"1"),BattleRewardPoints.EditEntries,
                    ctx => api.SetBattleRewardEntries(ctx.Edit,ctx.Revision,new RewardEntryChanges(edits))));
            }
            void A() => Register(f.A,f.ApiA,"edit",new RewardEntryEdit(a.Id),new RewardEntryEdit(oldRelic.Id,new RewardEntrySpec(RewardEntryKind.Money,13)));
            void B() => Register(f.B,f.ApiB,"edit",new RewardEntryEdit(b.Id,new RewardEntrySpec(RewardEntryKind.Relic,nativeId:"same")));
            if (reverse) { B(); A(); } else { A(); B(); }
            f.Service.EntriesReady(l); f.Service.EntriesReady(l);
            Assert(l.Rows.Count == 4 && a.State == RewardEntryState.Withdrawn && !f.Surface.Pending.ContainsKey(b) &&
                !f.Surface.Pending.ContainsKey(oldRelic) && f.Surface.Pending[keepRelic] == kept,"separate physical twins and source identities");
            Assert(f.Surface.ExitBalance == 293 && f.Surface.Money == 0,"native exit balance follows real replacements");
            Assert(!f.Service.NativeClick(l,new RewardClaim(a.Id,new Revision(1))) && !f.Service.NativeClick(l,new RewardClaim(b.Id,new Revision(1))),"old callbacks invalid");
            f.Claim(l.Find("rA")!,"coin"); f.Claim(l.Find("coinB")!,"relic");
            Assert(f.Surface.Money == 13 && f.Surface.ExitBalance == 140 && f.Surface.Relics.Count == 1 && f.Surface.Relics[0] != kept,"claim plus exit never pays both types");
            Assert(!Take(f.Commands.BeginOperation(new OperationRequest(l.Scope,"coin",f.Scopes.LocalPlayer,"RewardProbe"))).IsNew,"idempotent intent");
        }
        private static void DrawMatrix(Fixture f,bool weight,bool append)
        {
            f.Open(); var row = f.Native("choice",RewardEntryKind.CardChoice);
            if (weight) Take(f.Hooks.Bind(f.A).RegisterHook(new HookDeclaration("weight",f.Scopes.Root,"weight","1",new[]{"Victory"}),
                BattleRewardPoints.BeforeCardDraw,ctx => f.ApiA.SetCardWeights(ctx.Edit,ctx.Revision,new RewardWeights(new[]{new WeightedRewardCard("two",19)}))));
            if (append) f.Append(f.B,f.ApiB,"bonus",new RewardEntrySpec(RewardEntryKind.Money,2));
            f.Service.EntriesReady(f.Ledger);
            for (int i = 0; i < 3; i++)
            { Take(f.ApiA.GetBattleRewardEntries(new RewardQuery(f.Adventure))); Assert(Take(f.ApiA.GetCardPool(new RewardQuery(f.Adventure),row.Id)).LastApplied.Count == 0,"query performed a draw"); }
            Assert(f.Surface.Draws == 0 && f.Ledger.Rows.Count == (append ? 2 : 1),"read and append do not roll");
            f.Claim(row,"open"); Assert(f.Surface.Draws == 1 && row.Candidates.Length == 3 &&
                (weight ? row.Candidates.All(id => id == "two") : row.Candidates.Distinct().Count() == 3),"only authorized weights affect this draw");
            Assert(f.Surface.Native[1].Weight == 5,"global rows untouched");
        }
        private static void PersonalRefresh(Fixture f)
        {
            using var policy=Take(((IRewardRefreshPolicy)f.ApiA).RegisterRefreshLimit(_=>1));
            f.Open(RewardOrigin.Event);var other=f.Native("other",RewardEntryKind.CardChoice);
            f.Service.OfferReroll(f.Ledger,other);
            Assert(!other.ToolOffer,"special card rewards are not ordinary rerolls");
            f.Open();var row=f.Native("normal",RewardEntryKind.CardChoice);
            f.Service.EntriesReady(f.Ledger);f.Claim(row,"choose");f.Service.OfferReroll(f.Ledger,row);
            Assert(row.ToolOffer&&row.Snapshot(null).ToolOffer&&!other.Snapshot(null).ToolOffer&&row.Refreshes==1,"an enabled ordinary offer starts with its own allowance");
            var before=row.Candidates.ToArray();f.Surface.Empty=true;f.Refresh(row,"failure");
            Assert(row.Refreshes==1&&row.Candidates.SequenceEqual(before),"a failed tool refresh keeps the old offer and allowance");
            f.Surface.Empty=false;f.Refresh(row,"success");f.Service.OfferReroll(f.Ledger,row);
            Assert(row.Refreshes==0,"rebinding never replenishes an offer");
        }

        private static void ChoiceLifecycle(Fixture f)
        {
            f.Open(); f.Native("coin",RewardEntryKind.Money,3);
            var pool = new RewardPoolSpec("theme",new[]{new WeightedRewardCard("one",8),new WeightedRewardCard("two",5)},2);
            var existing = Take(f.ApiA.RegisterRewardPool(f.Scopes.Root,pool));
            Assert(ReferenceEquals(existing,Take(f.ApiA.RegisterRewardPool(f.Scopes.Root,pool))),"equivalent pool lease");
            Fail(f.ApiA.RegisterRewardPool(f.Scopes.Root,new RewardPoolSpec("theme")),CoreErrorCode.Conflict);
            Take(f.ApiB.RegisterRewardPool(f.Scopes.Root,new RewardPoolSpec("theme",new[]{new WeightedRewardCard("three",1)})));
            f.Append(f.A,f.ApiA,"offer",new RewardEntrySpec(RewardEntryKind.CardChoice,poolId:"theme"));
            f.Append(f.B,f.ApiB,"offer",new RewardEntrySpec(RewardEntryKind.CardChoice,poolId:"theme"));
            f.Service.EntriesReady(f.Ledger);
            var a = f.Ledger.Find("AtlasA/offer")!; var b = f.Ledger.Find("AtlasB/offer")!;
            Assert(a != null && b != null && a.Refreshes == 2 && b.Refreshes == 0,"qualified pool and append owners");
            var updated = Take(f.ApiA.UpdateRewardPool(existing,existing.Revision,new RewardPoolSpec("theme",new[]{new WeightedRewardCard("three",1)},0)));
            Take(f.ApiA.UnregisterRewardPool(updated,updated.Revision));
            f.Claim(a!,"open-old"); Assert(a!.Candidates.Distinct().Count() == 2 && a.Refreshes == 2,"in-flight pool uses the original registration");
            var old = new RewardClaim(a.Id,new Revision(a.Version),0,a.Candidates[0]);
            f.Refresh(a,"roll"); Assert(a.Refreshes == 1 && f.Surface.Draws == 2,"refresh consumed once");
            var stale = f.Begin("stale"); Fail(f.ApiA.ClaimReward(stale,old),CoreErrorCode.StaleRevision);
            f.Surface.Empty = true; var previous = a.Candidates.ToArray(); f.Refresh(a,"empty");
            Assert(a.Refreshes == 0 && a.Candidates.SequenceEqual(previous) && f.Logs.Any(x => x.Contains("reward.refresh-consumed")),"failed refresh consumed, previous display retained");
            f.Surface.Empty = false; f.Surface.Capacity = 0;
            var full = f.Begin("full"); Fail(f.ApiA.ClaimReward(full,new RewardClaim(a.Id,new Revision(a.Version),0,a.Candidates[0])),CoreErrorCode.Conflict);
            Assert(a.State == RewardEntryState.Choosing && f.Surface.Bag.Count == 0,"capacity rejection preserves choice");
            f.Surface.Capacity = 1; f.Claim(a,"after-organize",0);
            Assert(a.State == RewardEntryState.Claimed && f.Surface.Bag.Count == 1,"organize then claim exact once");
            f.Claim(b!,"open-b"); Assert(b!.Candidates.All(x => x == "three"),"second provider independently dispatches the same local ID");
            var abandon = f.Begin("abandon"); Take(f.ApiB.GetBattleRewardEntries(new RewardQuery(f.Ledger.Scope)));
            Take(f.ApiA.AbandonChoice(abandon,new RewardTarget(b.Id,new Revision(b.Version)))); f.Commit(abandon);
            Assert(f.Surface.Bag.Count == 1 && b.State == RewardEntryState.Abandoned,"abandoned choice does not gain a card");
        }
        private static void Recovery(Fixture f)
        {
            f.Open(); var row = f.Native("gold",RewardEntryKind.Money,10); var other = f.Native("other",RewardEntryKind.Money,5);
            Take(f.Hooks.Bind(f.A).RegisterHook(new HookDeclaration("fix",f.Scopes.Root,"fix","1"),BattleRewardPoints.EditEntries,ctx =>
                f.ApiA.SetBattleRewardEntries(ctx.Edit,ctx.Revision,new RewardEntryChanges(new RewardEntryEdit(row.Id,new RewardEntrySpec(RewardEntryKind.Relic,nativeId:"new"))))));
            f.Surface.Refuse = true; f.Service.EntriesReady(f.Ledger); f.Surface.Refuse = false;
            Assert(f.Surface.Pending.ContainsKey(row) && f.Surface.ExitBalance == 15 && row.Version == 1,"failed materialization restores pending identity and balance");
            var mixed = f.Begin("mixed"); Take(f.ApiA.ClaimReward(mixed,new RewardClaim(row.Id,new Revision(1))));
            Fail(f.ApiA.ClaimReward(mixed,new RewardClaim(other.Id,new Revision(1))),CoreErrorCode.UnsupportedBoundary);
            Take(f.Ops.StageMemory(f.A,mixed,"unrelated",RewardRules.Ok,()=>throw new InvalidOperationException("must not run")));
            Fail(f.Commands.Commit(mixed),CoreErrorCode.UnsupportedBoundary);
            Assert(Take(f.Commands.GetOperationResult(mixed.Operation)).Status == OperationStatus.Rejected && f.Surface.Money == 0,"mixed native/other writes rejected before either effect");
            var pending = f.Begin("closing"); Take(f.ApiA.ClaimReward(pending,new RewardClaim(row.Id,new Revision(1))));
            f.Service.End(f.Ledger); Fail(f.Commands.Commit(pending),CoreErrorCode.SourceUnavailable);
            Assert(f.Surface.Money == 0,"closed reward prevents delayed writes");
        }
        private static void Sources(Fixture f)
        {
            f.Append(f.A,f.ApiA,"victory",new RewardEntrySpec(RewardEntryKind.Money,1));
            foreach (var origin in new[]{RewardOrigin.Event,RewardOrigin.Unattributed,RewardOrigin.Victory})
            {
                f.Open(origin); f.Native("base",RewardEntryKind.CardChoice);
                f.Service.EntriesReady(f.Ledger);
                Assert(f.Ledger.Rows.Count == (origin == RewardOrigin.Victory ? 2 : 1),"verified sources only " + origin);
                f.Service.End(f.Ledger);
            }
            Fail(f.ApiA.GetBattleRewardEntries(new RewardQuery(f.Adventure)),CoreErrorCode.SourceUnavailable);
            Assert(f.Surface.Draws == 0,"shop/other queries cannot dispatch a reward draw");
        }
        private static void Competing(Fixture f)
        {
            f.Open(); var row = f.Native("same",RewardEntryKind.Money,4); var choice = f.Native("choice",RewardEntryKind.CardChoice);
            foreach (var owner in new[]{f.B,f.A})
            {
                var api = owner == f.A ? f.ApiA : f.ApiB;
                var hooks = f.Hooks.Bind(owner);
                Take(hooks.RegisterHook(new HookDeclaration("edit",f.Scopes.Root,"edit","1"),BattleRewardPoints.EditEntries,ctx =>
                    api.SetBattleRewardEntries(ctx.Edit,ctx.Revision,new RewardEntryChanges(new RewardEntryEdit(row.Id)))));
                Take(hooks.RegisterHook(new HookDeclaration("invalid",f.Scopes.Root,"invalid","1"),BattleRewardPoints.BeforeCardDraw,ctx =>
                    api.SetCardWeights(ctx.Edit,ctx.Revision,new RewardWeights(new[]{new WeightedRewardCard("invented",float.NaN)}))));
            }
            f.Service.EntriesReady(f.Ledger); f.Claim(choice,"draw");
            Assert(f.Surface.Pending.ContainsKey(row) && f.Logs.Any(x => x.Contains("edit-conflict")) && choice.Candidates.Distinct().Count() == 3,"conflicts and invalid weights preserve the last safe baseline");
        }
        private static void IndependentRejection(Fixture f,bool reverse,string failure)
        {
            f.Open();
            var keep = f.Native("Game/4",RewardEntryKind.Money,10);
            var bad = f.Native("Game/5",RewardEntryKind.Money,7);
            var good = f.Native("Game/6",RewardEntryKind.Money,7);
            var validOwner = reverse ? f.B : f.A; var brokenOwner = reverse ? f.A : f.B;
            var validApi = reverse ? f.ApiB : f.ApiA; var brokenApi = reverse ? f.ApiA : f.ApiB;
            var validRegistry = f.Hooks.Bind(validOwner); var brokenRegistry = f.Hooks.Bind(brokenOwner);
            Take(brokenRegistry.RegisterHook(new HookDeclaration("part1",f.Scopes.Root,"part1","1"),BattleRewardPoints.EditEntries,
                ctx => brokenApi.SetBattleRewardEntries(ctx.Edit,ctx.Revision,new RewardEntryChanges(new RewardEntryEdit(keep.Id)))));
            Take(validRegistry.RegisterHook(new HookDeclaration("single",f.Scopes.Root,"single","1"),BattleRewardPoints.EditEntries,
                ctx => validApi.SetBattleRewardEntries(ctx.Edit,ctx.Revision,new RewardEntryChanges(new RewardEntryEdit(good.Id)))));
            Take(brokenRegistry.RegisterHook(new HookDeclaration("part2",f.Scopes.Root,"part2","1"),BattleRewardPoints.EditEntries,
                ctx => failure=="throws" ? throw new InvalidOperationException("bad callback for Game/5") : brokenApi.SetBattleRewardEntries(ctx.Edit,ctx.Revision,
                    new RewardEntryChanges(new RewardEntryEdit(bad.Id, failure=="malformed" ? new RewardEntrySpec(RewardEntryKind.Money,-1) :
                        new RewardEntrySpec(RewardEntryKind.Relic,nativeId:failure))))));
            // Existing all-or-nothing consumers still fail a frame on the first failed Transform.
            if (failure=="throws" || failure=="malformed")
            {
                var frame=f.Hooks.Capture(f.Ledger.Scope,new OperationId("strict"),new Revision(f.Ledger.Version),"Victory");
                Assert(!frame.Transform(BattleRewardPoints.EditEntries,f.Ledger.Snapshot).IsSuccess,"default transform no longer reports callback errors");
            }
            f.Service.EntriesReady(f.Ledger);
            Assert(f.Surface.ExitBalance==17 && !f.Surface.Pending.ContainsKey(good) && f.Surface.Pending.ContainsKey(keep) &&
                f.Surface.Pending.ContainsKey(bad),"valid provider survives an independently rejected atomic provider group: "+failure);
            Assert(f.Logs.Any(x=>x.Contains("reward.edit-rejected")&&x.Contains("provider="+brokenOwner.Provider.Value)&&
                (x.Contains("Game/5")||x.Contains("part2"))),"missing source/entry diagnostics");
        }
        private static void PreviousWeights(Fixture f)
        {
            f.Open(); var row=f.Native("choice",RewardEntryKind.CardChoice);
            var a=f.Hooks.Bind(f.A); var b=f.Hooks.Bind(f.B);
            var first=Take(a.RegisterHook(new HookDeclaration("one",f.Scopes.Root,"one","1"),BattleRewardPoints.BeforeCardDraw,
                ctx=>f.ApiA.SetCardWeights(ctx.Edit,ctx.Revision,new RewardWeights(new[]{new WeightedRewardCard("one",11)}))));
            Assert(f.Service.DrawWeights(f.Ledger,row,f.Surface.Native,false).Single().Weight==11,"first resolved table");
            var second=Take(b.RegisterHook(new HookDeclaration("two",f.Scopes.Root,"two","1"),BattleRewardPoints.BeforeCardDraw,
                ctx=>f.ApiB.SetCardWeights(ctx.Edit,ctx.Revision,new RewardWeights(new[]{new WeightedRewardCard("two",12)}))));
            Assert(f.Service.DrawWeights(f.Ledger,row,f.Surface.Native,true).Single().NativeId=="one","conflict lost prior effective table");
            Take(a.Unregister(first,first.Revision));Take(b.Unregister(second,second.Revision));
            Assert(f.Service.DrawWeights(f.Ledger,row,f.Surface.Native,true).Count==3,"unregister must release prior weight override");
        }
    }
}
