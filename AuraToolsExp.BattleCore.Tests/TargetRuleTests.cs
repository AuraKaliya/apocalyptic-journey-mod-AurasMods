using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class TargetRuleTests
{
    private sealed class Dice : INativeTargetDice
    {
        internal readonly Queue<int> Keys = new(new[] { 10, 2, 2, 99 });
        internal int Wrapped, Direct;
        public int WrappedDefault() { Wrapped++; return Keys.Dequeue(); }
        public int DirectRange(int minimum, int maximum) { Direct++; return maximum; }
    }
    internal static int Run()
    {
        var count = 0; void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); count++; }
        Dictionary<string,StateValue> Fields(params (string Key, StateValue Value)[] values) => values.ToDictionary(x => x.Key, x => x.Value);
        var entities = new List<StateEntity>
        {
            new(1,EntityKind.Adventure,"native:adventure",0,StateLifetime.Adventure,Fields((NativeDifficultyPrograms.CultureField,StateValue.Text("en-US")))),
            new(2,EntityKind.Battle,"native:battle",0,StateLifetime.Battle,Fields(("localPlayer",StateValue.Reference(5)),("roster/players",StateValue.References(new long[]{5,5,6})),
                ("roster/partners",StateValue.References(new long[]{7,8,5})),("roster/enemies",StateValue.References(new long[]{9,10,11})),("status/p",StateValue.Reference(5)))),
            new(3,EntityKind.Interaction,"native:interaction",0,StateLifetime.Battle,Fields()),new(4,EntityKind.ControlBudget,"native:control",0,StateLifetime.Battle,Fields()),
            new(20,EntityKind.Card,"native:card",5,StateLifetime.Instance,Fields(("executor",StateValue.Reference(21)))),
            new(21,EntityKind.StateBlock,"native:executor",20,StateLifetime.Instance,Fields(("Self",StateValue.Reference(5)),("Target",StateValue.Reference(0)),("ObjectList",StateValue.Reference(22)))),
            new(22,EntityKind.StateBlock,NativeStatusLists.Definition,20,StateLifetime.Instance,Fields(("items",StateValue.References(new long[]{10})),("version",StateValue.Int32(0)))),
            new(23,EntityKind.StateBlock,"native:Closure",20,StateLifetime.Instance,Fields(("alias",StateValue.Reference(22))))
        };
        for(var id=5;id<=11;id++) entities.Add(new StateEntity(id,EntityKind.Unit,"native:unit",0,StateLifetime.Battle,Fields(("unit/InstanceId",StateValue.Text(id==5?"p":id.ToString())),
            ("unit/isEnemy",StateValue.Boolean(id>=9)),("unit/isFightPlayer",StateValue.Boolean(id==5)),("unit/isPartner",StateValue.Boolean(id==7||id==8)),
            ("unit/enabled",StateValue.Boolean(id!=9)),("status/_state",StateValue.Int64(id==6||id==8||id==10?2:0)))));
        var source=new BattleSnapshot(new RuleIdentity(new string('a',64),new string('b',64),new string('c',64)),new ExecutionStamp("r","b","c",0),DecisionBoundary.Action,
            entities,Array.Empty<CardZone>(),Array.Empty<RandomStreamState>(),Array.Empty<KeyValuePair<string,int>>(),Array.Empty<ContinuationFrame>());
        var state=source.Fork();
        Check(NativeTargetRules.Select(state,20,"SelfExSelf").SequenceEqual(new long[]{5}),"Self early return precedes ExSelf filtering.");
        Check(state.Entities[22].Fields["version"].AsInt32()==3,"Self performs the native initial clear, final clear and range insertion.");
        Check(NativeTargetRules.Select(state,20,"Target").SequenceEqual(new long[]{9}),"Single Target chooses the first enemy without the multi-target enabled filter.");
        Check(NativeTargetRules.Select(state,20,"AllTarget").SequenceEqual(new long[]{11}),"AllTarget filters disabled and dead enemies.");
        Check(NativeTargetRules.Select(state,20,"AllFriends").SequenceEqual(new long[]{5,5,6,7}),"Friendly roster keeps player order/dead players/duplicates and filters partner duplicates and death.");
        Check(NativeTargetRules.Select(state,20,"AllExSelf").SequenceEqual(new long[]{11,6,7}),"All orders enemies before friends and removes every Self occurrence.");
        var dice=new Dice();
        Check(NativeTargetRules.Select(state,20,"AllRandom2Friends",dice).SequenceEqual(new long[]{5,6})&&dice.Wrapped==4&&dice.Direct==0,"Random selection samples every candidate and retains stable key ties.");
        dice=new Dice();Check(NativeTargetRules.Select(state,20,"AllRandom0Friends",dice).Count==0&&dice.Wrapped==4,"Native Take(0) still evaluates every random sort key.");
        state.Entities[21]=state.Entities[21].WithField("Self",StateValue.Reference(11));
        Check(NativeTargetRules.Select(state,20,"Target").SequenceEqual(new long[]{5,5,6,7})&&state.Entities[21].Fields["Target"].AsReference()==5,"Enemy Target redirects to the entire friendly roster and stores the local player.");
        Check(NativeTargetRules.Select(state,20,"AllFriendsExSelf").Count==0,"Enemy friends select active enemies before excluding Self.");
        state=source.Fork();state.Entities[20]=state.Entities[20].WithField("vars/IsAllFriend",StateValue.Text("True"));dice=new Dice();
        Check(NativeTargetRules.Select(state,20,"Target",dice).SequenceEqual(new long[]{7})&&dice.Direct==1&&dice.Wrapped==0,"Friend-override Target uses direct ranged Dice, not DiceWrapper callbacks.");
        state.Entities[21]=state.Entities[21].WithField("Target",StateValue.Reference(10));
        Check(NativeTargetRules.Select(state,20,"Target",dice).SequenceEqual(new long[]{10})&&dice.Direct==1,"An existing single target is not filtered or rerolled.");
        NativeTargetRules.SelectById(state,20,"missing");Check(NativeStatusLists.Read(state,22).Single()==10,"Missing SetStatusById leaves Object unchanged.");
        NativeTargetRules.SelectById(state,20,"p");Check(NativeStatusLists.Read(state,22).Single()==5,"SetStatusById replaces Object when found.");
        Check(source.Entities.Single(x=>x.Id==22).Fields["items"].AsReferences().Single()==10,"Target selection mutates only the branch.");
        Check(NativeStatusLists.Read(state,state.Entities[23].Fields["alias"].AsReference()).Single()==5,"A closure alias observes in-place changes to the same physical list.");
        var restored=SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();NativeStatusLists.Clear(restored,22);
        Check(NativeStatusLists.Read(restored,restored.Entities[21].Fields["ObjectList"].AsReference()).Count==0&&NativeStatusLists.Read(state,22).Count==1,"List aliases survive transport and remain isolated between branches.");
        var emptyVersion=restored.Entities[22].Fields["version"].AsInt32();NativeStatusLists.Clear(restored,22);
        Check(restored.Entities[22].Fields["version"].AsInt32()==emptyVersion+1,"Clearing an already empty list still invalidates native enumerators.");
        Check(NativeTargetRules.NeedsDiceBinding("ExSelfAllRandom2Target")&&NativeTargetRules.NeedsDiceBinding("Target3ExSelf")&&!NativeTargetRules.NeedsDiceBinding("AllTargetExSelf"),"Compiler admission normalizes target modifiers before deciding whether dice binding is required.");
        return count;
    }
}
