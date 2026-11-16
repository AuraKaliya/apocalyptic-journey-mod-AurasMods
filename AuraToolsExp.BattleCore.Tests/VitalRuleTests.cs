using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using System.Text.Json;

internal static class VitalRuleTests
{
    internal static BattleSnapshot CreateSnapshot() => Start().State.Build();
    private sealed class Hooks : INativeDeathEffects
    {
        internal NativeVitalRules Vital = null!;
        internal LegacyDeathOracle Death = null!;
        internal readonly List<string> Trace = new();
        internal readonly List<(string Name, long Owner, IReadOnlyDictionary<string, StateValue> Data)> Commands = new();
        internal Action<string, string, IReadOnlyDictionary<string, StateValue>>? Callback;
        internal readonly Dictionary<string,NativeDamageType> Types = new() { ["Normal"]=new(false,true,"normal"), ["Heal"]=new(false,true,"heal"), ["True"]=new(true,false,"true") };
        public NativeDamageType DamageType(string name) => Types.TryGetValue(name,out var type) ? type : throw new NotSupportedException(name);
        public void Emit(string name, string type, IReadOnlyDictionary<string, StateValue> payload) { Trace.Add(name + ":" + type); Callback?.Invoke(name, type, payload); }
        public void Enqueue(string name, long owner, IReadOnlyDictionary<string, StateValue> data) { Trace.Add("command:" + name); Commands.Add((name, owner, data)); }
        public void RolePropertyChanged(string name) => Trace.Add("role:" + name);
        public void UpdateStatus(long owner) => Trace.Add("update:" + owner);
        public void Resurrect(long owner, int percent) => Death.Resurrect(owner, percent);
        public void ScheduleAfterHit(long owner) => Trace.Add("after-hit:" + owner);
        public void CheckAllBuff(long owner, string way) => Trace.Add("buff:" + owner + ":" + way);
        public void ScheduleResurrectionFinish(long owner, int ms) => Trace.Add("revive:" + owner + ":" + ms);
        public void EnemyDead(long owner) => throw new NotSupportedException("The fixture deliberately has no enemy-finalization binding.");
        public void MarkRoleDead(string id) => throw new NotSupportedException("Unbound role terminal.");
        public void ResolveFakeDefeat(long owner) => throw new NotSupportedException("Unbound fake fight restoration.");
        public void TurnEnd() => throw new NotSupportedException("Unbound turn.");
        public void SchedulePlayerDeathCheck(long owner, int ms) => throw new NotSupportedException("Unbound loss.");
    }
    private static Dictionary<string, StateValue> F(params (string Key, StateValue Value)[] fields) => fields.ToDictionary(x => x.Key, x => x.Value);
    private static (SnapshotBuilder State, Hooks Hooks) Start()
    {
        var entities = new List<StateEntity>
        {
            new(1, EntityKind.Adventure, "fixture", 0, StateLifetime.Adventure, F((NativeDifficultyPrograms.CultureField, StateValue.Text("en-US")),
                ("role/san", StateValue.Int32(100)), ("role/maxSan", StateValue.Int32(100)), ("role/isDead", StateValue.Boolean(false)))),
            new(2, EntityKind.Battle, "fixture", 0, StateLifetime.Battle, F(("fight/fightType", StateValue.Int64(3)), ("fight/IsFake", StateValue.Boolean(false)),
                ("network/serverActive", StateValue.Boolean(true)), ("network/clientActive", StateValue.Boolean(true)), ("localPlayer", StateValue.Reference(5)),
                ("status/p", StateValue.Reference(5)), ("status/e", StateValue.Reference(6)), ("roster/players", StateValue.References(new long[]{5})),
                ("temporaryAttributes/Perceive", StateValue.Int32(0)), ("debug/playerDefendGainMultiplier", StateValue.Float32(1)), ("debug/playerHealMultiplier", StateValue.Float32(1)), ("ui/present", StateValue.Boolean(true)))),
            new(3, EntityKind.Interaction, "fixture", 0, StateLifetime.Continuation, F(("ui/InIEn", StateValue.Boolean(false)), ("card/canUse", StateValue.Boolean(false)))),
            new(4, EntityKind.ControlBudget, "fixture", 0, StateLifetime.Battle, F())
        };
        foreach (var id in new long[]{5,6}) entities.Add(new StateEntity(id, EntityKind.Unit, "fixture", 0, StateLifetime.Battle, F(
            ("unit/InstanceId", StateValue.Text(id == 5 ? "p" : "e")), ("unit/isFightPlayer", StateValue.Boolean(id == 5)), ("unit/isEnemy", StateValue.Boolean(id == 6)),
            ("unit/isPartner", StateValue.Boolean(false)), ("unit/destroyed", StateValue.Boolean(false)), ("unit/enabled", StateValue.Boolean(true)),
            ("status/curHp", StateValue.Int32(100)), ("status/maxHp", StateValue.Int32(100)), ("status/defend", StateValue.Int32(10)), ("status/_state", StateValue.Int64(0)),
            ("status/IsApplyingAuthoritativeStatus", StateValue.Boolean(false)), ("status/_NetEnqueue", StateValue.Boolean(false)), ("status/LastStatusDataVersion", StateValue.Int32(0)),
            ("status/localControlled", StateValue.Boolean(id == 5)), ("status/isResurrecting", StateValue.Boolean(false)), ("status/isCommittingResurrection", StateValue.Boolean(false)),
            ("status/firstDeadReviveMarked", StateValue.Boolean(false)), ("status/firstDeadReviveConsumed", StateValue.Boolean(false)),
            ("status/hasStatusBar", StateValue.Boolean(true)), ("status/hasPendingHitReaction", StateValue.Boolean(false)), ("status/pendingHitReactionFullyDefended", StateValue.Boolean(false)),
            ("status/destroyed", StateValue.Boolean(false)), ("status/isNull", StateValue.Boolean(false)),
            ("status/dynamic/MaxChangeHp", StateValue.Float32(1)), ("status/dynamic/thisHP", StateValue.Float32(0)), ("status/dynamic/ConversionRate", StateValue.Float32(0)),
            ("status/dynamic/liveCount", StateValue.Float32(0)), ("buffs", StateValue.References(Array.Empty<long>())))));
        var snapshot = new BattleSnapshot(new RuleIdentity(new string('a',64), new string('b',64), new string('c',64)), new ExecutionStamp("r", "b", "c", 0), DecisionBoundary.Action,
            entities, Array.Empty<CardZone>(), Array.Empty<RandomStreamState>(), Array.Empty<KeyValuePair<string,int>>(), Array.Empty<ContinuationFrame>());
        var state = snapshot.Fork(); var hooks = new Hooks(); hooks.Vital = new NativeVitalRules(state, hooks); hooks.Death = new LegacyDeathOracle(state, hooks.Vital, hooks);
        return (state, hooks);
    }
    internal static SnapshotBuilder CreateState() => Start().State;
    internal static int Run()
    {
        var count = 0; void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); count++; }
        var run = Start();
        void Set(long id, string field, StateValue value) => run.State.Entities[id] = run.State.Entities[id].WithField(field, value);
        int I(long id, string field) => run.State.Entities[id].Fields[field].AsInt32();
        Set(6, "status/damageFilter/card", StateValue.Float32(50));
        var hit = run.Hooks.Vital.Hit(6, 20, "Normal", "card", "p");
        Check(hit.Original == 10 && hit.Amount == 20 && I(6,"status/curHp") == 90 && I(6,"status/defend") == 0, "Native filters do not replace the actual Hit input.");
        Check(run.Hooks.Trace.SequenceEqual(new[]{"command:Defend", "HpChangee:", "command:CurHp", "Hurte:HurtData", "command:DamageText", "after-hit:6"}), "Shield, HP, Hurt and deferred duration follow native order.");
        Check(!run.Hooks.Trace.Any(x => x.StartsWith("buff:")), "A hit never eagerly decrements per-attacked buffs.");
        run.Hooks.Vital.FinishHitAtEndOfFrame(6); Check(run.Hooks.Trace.Last() == "buff:6:ReducePerAttacked", "A surviving target is checked at the explicit end-of-frame boundary.");
        Set(6,"status/_state",StateValue.Int64(2)); var before = run.Hooks.Trace.Count; run.Hooks.Vital.FinishHitAtEndOfFrame(6);
        Check(run.Hooks.Trace.Count == before, "End-of-frame observes death after intervening authoritative settlement.");
        run = Start(); Set(6,"status/damageFilter/Normal",StateValue.Float32(100));
        Check(run.Hooks.Vital.Hit(6,20,"Normal","card","p").Disposition == NativeHitDisposition.Immune && run.Hooks.Trace.Count == 0, "Immune hits do not load assets or schedule duration.");
        run = Start(); Set(6,"status/dynamic/AttackedDefaultDamage",StateValue.Float32(-30));
        Check(run.Hooks.Vital.Hit(6,20,"Normal","card","p").Disposition == NativeHitDisposition.Resisted && run.Hooks.Trace.Count == 0, "Negative received damage is resisted.");
        run = Start(); run.Hooks.Vital.Hit(6,5,"Normal","card","p");
        Check(!run.Hooks.Trace.Any(x=>x.StartsWith("Hurte")) && I(6,"status/curHp") == 100 && I(6,"status/defend") == 5, "Fully shielded damage has no Hurt event.");
        Check(run.State.Entities[6].Fields["status/pendingHitReactionFullyDefended"].AsBoolean(), "The first shield-only hit records defence reaction.");
        run.Hooks.Vital.Hit(6,10,"Normal","card","p");
        Check(!run.State.Entities[6].Fields["status/pendingHitReactionFullyDefended"].AsBoolean(), "Any unshielded hit overrides a pending defence reaction.");
        run = Start(); run.Hooks.Vital.SetCurHp(6,-500);
        Check(I(6,"status/curHp") == -500 && run.State.Entities[6].Fields["status/_state"].AsInt64()==0 && run.Hooks.Commands.Single().Data["value"].AsInt32()==-100, "Overkill keeps negative local HP, clamps command delta, and defers death.");
        run = Start(); run.Hooks.Callback = (name, type, payload) => { if(name=="HealOute") Set(6,"status/maxHp",StateValue.Int32(120)); };
        run.Hooks.Vital.SetCurHp(6,110);
        Check(I(6,"status/curHp")==120 && run.Hooks.Commands.Last().Data["value"].AsInt32()==20,"Overflow rereads maximum after HealOut callbacks.");
        run = Start(); Set(6,"status/dynamic/ConversionRate",StateValue.Float32(.5f)); run.Hooks.Vital.SetCurHp(6,110);
        Check(I(6,"status/defend")==15 && I(6,"status/curHp")==100 && run.Hooks.Commands.Last().Data["value"].AsInt32()==0,"Overflow shield precedes the HP event, including zero delta commands.");
        run = Start(); Set(6,"status/dynamic/MaxChangeHp",StateValue.Float32(.125f)); Set(6,"status/dynamic/thisHP",StateValue.Float32(17.5f)); Set(6,"status/curHp",StateValue.Int32(70));
        hit = run.Hooks.Vital.Hit(6,20,"True","card","p");
        Check(hit.Amount==-5 && I(6,"status/curHp")==75 && run.State.Entities[6].Fields["status/dynamic/thisHP"].AsFloat32()==12.5f,"Native exhausted cap can yield a negative application, not a fabricated clamp.");
        run = Start(); Set(6,"status/curHp",StateValue.Int32(80)); run.Hooks.Vital.Heal(6,5,"Heal");
        Check(run.Hooks.Trace.SequenceEqual(new[]{"Heale:HealData","command:DamageText","HpChangee:","command:CurHp","Heale:"}),"Typed Heal precedes mutation; untyped Heal follows mutation.");
        run = Start(); run.Hooks.Vital.SetCurHp(5,80); Check(I(1,"role/san")==80,"Player HP persists to adventure role health.");
        run.Hooks.Vital.SetRoleMaxSan(120); Check(I(1,"role/maxSan")==120 && I(5,"status/maxHp")==120 && I(5,"status/curHp")==120,"Role-to-status max growth follows recursive native setter order.");
        run = Start(); Set(6,"status/dynamic/liveCount",StateValue.Float32(1));
        var resolved = LegacyStatusResolutionOracle.Resolve(run.State,6,new NativeStatusRecord("e",100,-10,0,0,4),run.Hooks.Death);
        Check(resolved.Current==100 && resolved.Status==0 && resolved.Version==5 && run.State.Entities[6].Fields["status/dynamic/liveCount"].AsFloat32()==0,"Server death settlement consumes one life and publishes resurrected state.");
        Check(run.Hooks.Trace.Take(3).SequenceEqual(new[]{"BeforeDeade:","Deade:","command:DynamicVariableSync"}) && !run.Hooks.Commands.Any(x=>x.Name=="CurHp"||x.Name=="State"),"Authoritative resurrection emits ordered events without echo HP/state commands.");
        Check(run.State.Entities[6].Fields["status/isResurrecting"].AsBoolean() && run.Hooks.Trace.Last()=="revive:6:200", "Resurrection leaves its delayed completion explicit.");
        run.Hooks.Death.FinishResurrection(6);
        Check(run.Hooks.Trace.TakeLast(2).SequenceEqual(new[]{"Resurrectione:","ResurrectionEnde:"}) && run.State.Entities[6].Fields["status/dynamic/ResurrectionSource"].AsFloat32()==0, "Completion emits both events before clearing the source.");
        Check(!run.State.Entities[6].Fields["status/IsApplyingAuthoritativeStatus"].AsBoolean() && !run.State.Entities[6].Fields["status/_NetEnqueue"].AsBoolean(),"Server resolution restores flags.");
        run = Start(); Set(6,"status/_state",StateValue.Int64(2)); run.Hooks.Death.Resurrect(6,150);
        Check(I(6,"status/curHp")==150,"Resurrection raw write can exceed the maximum after the clamping setter.");
        run = Start(); run.Hooks.Callback = (name, type, payload) => { if(name=="BeforeDeade") Set(6,"status/dynamic/liveCount",StateValue.Float32(1)); };
        resolved = LegacyStatusResolutionOracle.Resolve(run.State,6,new NativeStatusRecord("e",100,0,0,0,9),run.Hooks.Death);
        Check(resolved.Current==100,"BeforeDead can create the life consumed by the same death check.");
        run = Start(); var unsupported=false;
        try { LegacyStatusResolutionOracle.Resolve(run.State,6,new NativeStatusRecord("e",100,0,0,0,9),run.Hooks.Death); } catch(NotSupportedException) { unsupported=true; }
        Check(unsupported && !run.State.Entities[6].Fields["status/IsApplyingAuthoritativeStatus"].AsBoolean(),"Unbound final death fails closed and restores authority flags.");
        var record = new NativeStatusRecord("e",100,130,4,0,7); var replacements = NativeStatusRecords.Apply(record,"MaxHp",20);
        Check(replacements.Count==2 && replacements[0].Maximum==120 && replacements[1].Maximum==100 && replacements[1].Current==100 && replacements.All(x=>x.Version==8),"Native MaxHp second replacement uses the original copy and repeats its version.");
        Check(NativeStatusRecords.Apply(new NativeStatusRecord("e",100,50,0,0,0),"MaxHp",-60).Single().Current==50,"Server MaxHp does not eagerly clamp an initially valid current HP to the new maximum.");
        Check(NativeStatusRecords.Apply(record,"CurHp",-200).Single().Current==-70 && NativeStatusRecords.Apply(record,"Defend",-10).Single().Defend==-6,"Native server HP/shield records retain negative values.");
        run=Start();run.Hooks.Callback=(name,type,data)=>{if(name=="HpChangee")run.Hooks.Vital.SetCurHp(6,I(6,"status/curHp")==0?1:0);};
        var bounded=false;try{run.Hooks.Vital.SetCurHp(6,0);}catch(RuleBudgetExceededException){bounded=true;}
        Check(bounded,"Cyclic synchronous HP callbacks stop before overflowing the host stack; their branch must be discarded.");
        run=Start();Set(6,"status/isNull",StateValue.Boolean(true));
        Check(run.Hooks.Vital.Hit(6,10,"Normal","card","p").Disposition==NativeHitDisposition.Ignored,"A missing status component is distinct from its still-live parent unit.");
        run=Start();run.Hooks.Callback=(name,type,data)=>{if(name=="HpChangee")Set(6,"status/destroyed",StateValue.Boolean(true));};run.Hooks.Vital.SetCurHp(6,50);
        Check(!run.Hooks.Commands.Any(),"A status destroyed by its HP callback cannot enqueue a later attribute command.");
        using var golden=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Fixtures/native-vital-v25641160.json")));
        foreach(var row in golden.RootElement.EnumerateArray())
        {
            run=Start();
            float Float(string key)=>BitConverter.Int32BitsToSingle(row.GetProperty(key).GetInt32());
            var type=row.GetProperty("damageType").GetString()!;run.Hooks.Types[type]=new NativeDamageType(row.GetProperty("ignoreDefend").GetBoolean(),false,"fixture");
            Set(6,"status/curHp",StateValue.Int32(60));Set(6,"status/defend",StateValue.Int32(row.GetProperty("shield").GetInt32()));
            Set(6,"status/dynamic/MaxChangeHp",StateValue.Float32(Float("capBits")));Set(6,"status/dynamic/thisHP",StateValue.Float32(15));Set(6,"status/damageFilter/aura-fixture",StateValue.Float32(Float("filterBits")));
            hit=run.Hooks.Vital.Hit(6,row.GetProperty("amount").GetInt32(),type,"aura-fixture","p");
            Check(I(6,"status/curHp")==row.GetProperty("hp").GetInt32()&&I(6,"status/defend")==row.GetProperty("defend").GetInt32()&&run.State.Entities[6].Fields["status/dynamic/thisHP"].AsFloat32Bits()==row.GetProperty("thisHpBits").GetInt32(),"External runtime matches native Hit golden state.");
            var nativeHit=row.GetProperty("hit");
            Check(nativeHit.ValueKind==JsonValueKind.Null? !run.Hooks.Commands.Any(x=>x.Name=="DamageText"):hit.Amount==nativeHit.GetInt32(),"External runtime matches native reported Hit amount.");
        }
        return count;
    }
}
