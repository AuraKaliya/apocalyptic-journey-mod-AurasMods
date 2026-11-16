using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private sealed class TargetDice : INativeTargetDice
    {
        internal PooledRandom Random = null!;
        internal int Minimum, Maximum, WrappedCalls, DirectCalls, CallbackCalls;
        internal Func<bool>? EmptyAtCallback;
        private bool pending = true;
        public int WrappedDefault()
        {
            WrappedCalls++; var value = Random.RollDefault("fight/default", Minimum, Maximum).Value;
            if (pending) { pending = false; CallbackCalls++;if(EmptyAtCallback!=null&&!EmptyAtCallback())throw new InvalidOperationException("Target callback observed a stale shared list."); } return value;
        }
        public int DirectRange(int minimum, int maximum) { DirectCalls++; return Random.RollDefault("fight/default", minimum, maximum).Value; }
    }
    private IEnumerator TargetCase()
    {
        var enemies = EnemyManager.Instance.enemyList;
        var enemyDefinition = enemies.First().data["Id"];
        while (enemies.Count < 3) EnemyManager.Instance.AddEnemy(enemyDefinition);
        yield return Stable();
        var player = (StatusManager)FightPlayer.Instance.Status;
        var first = enemies[0]; var second = enemies[1];
        var secondState = typeof(StatusManager).GetField("_state", All)!;
        var originalState = secondState.GetValue(second.Status); var originalEnabled = first.enabled;
        var roles = FightManager.Instance.roleQueue.ToArray(); var originalPool = TempDataManager.seeds;
        var wrapper = FightManager.Instance.DefaultDice;
        var originalCallback = wrapper.OnRoll;
        var sourceDice = (Dice)wrapper.GetType().GetField("dice", All)!.GetValue(wrapper);
        var filters = new[] { "Self", "SelfExSelf", "Target", "AllTarget", "AllFriends", "All", "AllExSelf", "AllFriendsExSelf", "AllRandom2Target", "AllRandom2Friends", "AllRandom0Target", "AllRandom99Target", "AllRandom1Self", "unknown" };
        var cases = 0; var direct = 0; var wrapped = 0;
        try
        {
            // A duplicate role entry exercises native list multiplicity and the
            // ranged friend-target branch without fabricating an extra player.
            FightManager.Instance.roleQueue.Add(roles[0]);
            foreach (var tied in new[] { false, true })
            {
                TempDataManager.seeds = tied ? Enumerable.Repeat(.5f, originalPool.Length).ToArray() : originalPool;
                foreach (var variant in new[] { 0, 1, 2 })
                {
                    first.enabled = variant != 1;
                    secondState.SetValue(second.Status, variant == 2 ? IStatusManager.State.Dead : originalState);
                    var capture = BattleCaptureRuntime.Capture(); var baseline = capture.Snapshot;
                    var parentRandom = CapturedRandom(capture);
                    var battle = baseline.Entities.Single(x => x.Kind == EntityKind.Battle);
                    long Unit(IStatusManager? status) => status == null ? 0 : baseline.Entities.Single(x => x.Kind == EntityKind.Unit && x.Fields["unit/InstanceId"].AsText() == status.InstanceId).Id;
                    foreach (var self in new IStatusManager[] { player, first.Status })
                    foreach (var target in new IStatusManager?[] { null, second.Status, player })
                    foreach (var friend in new[] { false, true })
                    foreach (var filter in filters)
                    {
                        var config = new DataConfig("card_1", DataType.Card); var executor = (ScriptExecutor)config.scriptExecutor;
                        executor.Self = self; executor.Target = target; executor.Object.Add(second.Status);
                        config.Vars["IsAllFriend"] = friend ? "True" : "False";
                        var model = baseline.Fork(); var configId = model.Entities.Keys.Max() + 1; var executorId = configId + 1;
                        model.Entities[configId] = new StateEntity(configId, EntityKind.Card, "native:target-fixture", Unit(self), StateLifetime.Instance,
                            new Dictionary<string,StateValue> { ["executor"] = StateValue.Reference(executorId), ["vars/IsAllFriend"] = StateValue.Text(config.Vars["IsAllFriend"]) });
                        model.Entities[executorId] = new StateEntity(executorId, EntityKind.StateBlock, "native:ScriptExecutor", configId, StateLifetime.Instance,
                            new Dictionary<string,StateValue> { ["Self"] = StateValue.Reference(Unit(self)), ["Target"] = StateValue.Reference(Unit(target)), ["ObjectList"] = StateValue.Reference(executorId+1) });
                        model.Entities[executorId+1]=new StateEntity(executorId+1,EntityKind.StateBlock,NativeStatusLists.Definition,configId,StateLifetime.Instance,
                            new Dictionary<string,StateValue>{["items"]=StateValue.References(new[]{Unit(second.Status)}),["version"]=StateValue.Int32((int)typeof(List<IStatusManager>).GetField("_version",All)!.GetValue(executor.Object))});
                        var random = new TargetDice { Random = parentRandom.Fork(), Minimum = battle.Fields["randomAlias/fight/default/min"].AsInt32(), Maximum = battle.Fields["randomAlias/fight/default/max"].AsInt32(),EmptyAtCallback=()=>NativeStatusLists.Read(model,executorId+1).Count==0 };
                        var expected = NativeTargetRules.Select(model, configId, filter, random);
                        var callbacks = 0;var listWasEmpty=true;var sharedList=executor.Object; wrapper.OnRoll = _ => {callbacks++;listWasEmpty&=sharedList.Count==0&&ReferenceEquals(sharedList,executor.Object);};
                        var actual = executor.SetStatus(filter).Select(Unit).ToArray();
                        if (!actual.SequenceEqual(expected) || model.Entities[executorId].Fields["Target"].AsReference() != Unit(executor.Target) ||
                            random.Random.Position("fight/default") != NativeCursor(sourceDice) || callbacks != random.CallbackCalls || !listWasEmpty ||
                            model.Entities[executorId+1].Fields["version"].AsInt32()!=(int)typeof(List<IStatusManager>).GetField("_version",All)!.GetValue(executor.Object))
                            throw new InvalidOperationException("Native target selection differs: " + filter + "/tied=" + tied + "/variant=" + variant + "/friend=" + friend +
                                "/actual=" + string.Join(",", actual) + "/expected=" + string.Join(",", expected) + "/callbacks=" + callbacks + ":" + random.CallbackCalls +
                                "/cursor=" + NativeCursor(sourceDice) + ":" + random.Random.Position("fight/default"));
                        parentRandom = random.Random; cases++; direct += random.DirectCalls; wrapped += random.WrappedCalls;
                    }
                }
            }
        }
        finally
        {
            first.enabled = originalEnabled; secondState.SetValue(second.Status, originalState);
            FightManager.Instance.roleQueue.Clear(); FightManager.Instance.roleQueue.AddRange(roles);
            TempDataManager.seeds = originalPool; wrapper.OnRoll = originalCallback;
        }
        Check(cases == 1008 && direct > 0 && wrapped > 0, "native target filters order duplicates state and random callbacks match");
        details["targetCases"] = cases; details["targetDirectRolls"] = direct; details["targetWrappedRolls"] = wrapped;
        var configs=RoleTable.Instance.cardList.Take(2).ToArray();var a=(ScriptExecutor)configs[0].scriptExecutor;var b=(ScriptExecutor)configs[1].scriptExecutor;
        var oldA=a.Object;var oldB=b.Object;var oldSelf=a.Self;
        try
        {
            a.Object=new List<IStatusManager>{second.Status};b.Object=a.Object;a.Self=player;
            var captured=Capture("target-list-aliases");var state=captured.Snapshot.Fork();
            long Config(DataConfig config)=>state.Entities.Values.Single(x=>x.Fields.TryGetValue("vars/InstanceID",out var id)&&id.AsText()==config.InstanceID).Id;
            var configA=Config(configs[0]);var configB=Config(configs[1]);var executorA=state.Entities[configA].Fields["executor"].AsReference();var executorB=state.Entities[configB].Fields["executor"].AsReference();
            var listA=NativeStatusLists.ObjectList(state,executorA);var listB=NativeStatusLists.ObjectList(state,executorB);
            Check(listA==listB,"native capture preserves target-list identity across executors");
            var predicted=NativeTargetRules.Select(state,configA,"Self");var native=a.SetStatus("Self");
            Check(ReferenceEquals(native,b.Object)&&ReferenceEquals(b.Object.Single(),player)&&NativeStatusLists.Read(state,listB).SequenceEqual(predicted),"native in-place target changes reach every captured alias");
        }
        finally{a.Object=oldA;b.Object=oldB;a.Self=oldSelf;}
        Capture("targets-after");
    }
}
