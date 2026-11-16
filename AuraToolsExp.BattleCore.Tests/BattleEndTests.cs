using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class BattleEndTests
{
    private sealed class Effects : INativeVitalEffects, INativeBattleEndEffects
    {
        internal SnapshotBuilder State=null!;
        internal readonly List<string> Trace=new();
        internal Action<string>? OnEvent;
        internal bool CreationBound=true;
        public void Emit(string name){Trace.Add(name);OnEvent?.Invoke(name);}
        public void Emit(string name,string type,IReadOnlyDictionary<string,StateValue> fields)=>Emit(name);
        public NativeDamageType DamageType(string name)=>throw new NotSupportedException();
        public void Enqueue(string name,long owner,IReadOnlyDictionary<string,StateValue> fields)=>Trace.Add("command:"+name);
        public void RolePropertyChanged(string name)=>Trace.Add("role:"+name);
        public void UpdateStatus(long owner)=>Trace.Add("update:"+owner);
        public void Resurrect(long owner,int percent)=>throw new NotSupportedException();
        public void ScheduleAfterHit(long owner)=>throw new NotSupportedException();
        public void CheckAllBuff(long owner,string way)=>throw new NotSupportedException();
        public void ClearStatusListeners(long owner)=>Trace.Add("clear-status:"+owner);
        public void ClearExecutor(long owner)=>Trace.Add("clear-executor:"+owner);
        public void RemovePartner(long owner)=>throw new NotSupportedException();
        public void BeginOtherDeathEffect(long owner)=>Trace.Add("fade:"+owner);
        public void AddEnemy(string id){Trace.Add("create:"+id);if(!CreationBound)throw new NotSupportedException("Unbound creation.");}
        public void EndCardSelection()=>Trace.Add("end-selection");
        public void CloseDeck()=>Trace.Add("close-deck");
        public void RequestWin()=>Trace.Add("request-win");
        public void ResetPlayerTurnDone()=>Trace.Add("reset-turn");
        public void ScheduleWinContinuation(long work)=>Trace.Add("wait-win");
        public void DestroyRemainingEnemy(long owner)=>Trace.Add("destroy:"+owner);
        public void NativeWarning(string code)=>Trace.Add("warning:"+code);
        public int SettlementScoreBonus(){Trace.Add("mode-score");return 7;}
        public void ClearFightEvents()=>Trace.Add("clear-fight-events");
        public void ShowChest()=>Trace.Add("chest");
        public void CloseFightUi(){Trace.Add("close-fight");State.Entities[2]=State.Entities[2].WithField("ui/present",StateValue.Boolean(false));}
    }
    private static (SnapshotBuilder State,Effects Hooks,NativeBattleEndRules End) Bind(SnapshotBuilder state)
    {var hooks=new Effects{State=state};return(state,hooks,new NativeBattleEndRules(state,new NativeVitalRules(state,hooks),hooks));}
    private static (SnapshotBuilder State,Effects Hooks,NativeBattleEndRules End) Start()
    {
        var state=VitalRuleTests.CreateState();
        void Set(long id,string key,StateValue value)=>state.Entities[id]=state.Entities[id].WithField(key,value);
        void Entity(long id,string definition,params (string Key,StateValue Value)[] fields)=>state.Entities[id]=new StateEntity(id,id==30?EntityKind.Card:EntityKind.StateBlock,definition,0,StateLifetime.Instance,fields.ToDictionary(x=>x.Key,x=>x.Value));
        foreach(var pair in new[]{("fight/present",StateValue.Boolean(true)),("fight/level",StateValue.Text("level_1")),("network/playerIsServer",StateValue.Boolean(true)),
            ("enemy/count",StateValue.Int32(1)),("enemy/wheelEnabled",StateValue.Boolean(false)),("enemy/pendingCount",StateValue.Int32(0)),("enemy/settlementMultiplier",StateValue.Int32(2)),
            ("roster/enemies",StateValue.References(new long[]{6})),("ui/isWin",StateValue.Boolean(false)),("ui/NowAnimation",StateValue.Boolean(true)),
            ("actionOrder",StateValue.References(new long[]{6})),("blessingRuntimeConfigs",StateValue.References(new long[]{30})),("win/rewardMultiplier",StateValue.Int32(0))})Set(2,pair.Item1,pair.Item2);
        Set(1,"role/enchantmentOrder",StateValue.References(new long[]{30}));Set(1,"role/sumFeat",StateValue.Int32(10));Set(1,"skillTime/skill",StateValue.Int32(3));Set(1,"role/InHighTide",StateValue.Boolean(false));
        Set(3,"ui/InIEn",StateValue.Boolean(true));Set(6,"unit/isOtherObj",StateValue.Boolean(true));Set(6,"status/hasDead",StateValue.Boolean(false));Set(6,"status/colliderPresent",StateValue.Boolean(true));Set(6,"config",StateValue.Reference(20));
        Entity(20,"enemy-config",("executor",StateValue.Reference(21)));Entity(21,"native:ScriptExecutor",("Self",StateValue.Reference(6)),("ObjectList",StateValue.Reference(22)));
        Entity(22,NativeStatusLists.Definition,("items",StateValue.References(new long[]{5})),("version",StateValue.Int32(0)));
        Entity(30,"card-config",("executor",StateValue.Reference(31)),("vars/ExCost",StateValue.Text("9")),("vars/permanentGrowth",StateValue.Text("2")));
        Entity(31,"native:ScriptExecutor",("Self",StateValue.Reference(5)),("status",StateValue.Reference(6)),("Target",StateValue.Reference(6)),("ObjectList",StateValue.Reference(32)));
        Entity(32,NativeStatusLists.Definition,("items",StateValue.References(new long[]{6,6})),("version",StateValue.Int32(0)));
        Entity(33,"native:Closure",("alias",StateValue.Reference(32)));
        state.Zones.Add(new CardZone(5,CardZoneKind.PermanentDeck,new long[]{30,30}));state.Zones.Add(new CardZone(5,CardZoneKind.Reserve,new long[]{30}));
        return Bind(state);
    }
    internal static int Run()
    {
        var checks=0;void Check(bool condition,string message){if(!condition)throw new InvalidOperationException(message);checks++;}
        Check(NativeEventBroadcast.ShouldSend("Winp",new[]{"p","e0"},false,System.Globalization.CultureInfo.InvariantCulture)&&
            !NativeEventBroadcast.ShouldSend("PerWin",new[]{"p","e0"},false,System.Globalization.CultureInfo.InvariantCulture)&&
            !NativeEventBroadcast.ShouldSend("Winp",new[]{"p"},true,System.Globalization.CultureInfo.InvariantCulture),"Only instance-scoped events broadcast, and remote replay never echoes them.");
        var run=Start();void Set(long id,string key,StateValue value)=>run.State.Entities[id]=run.State.Entities[id].WithField(key,value);
        int Int(long id,string key)=>run.State.Entities[id].Fields[key].AsInt32();
        run.End.EnemyDead(6);
        Check(run.Hooks.Trace.SequenceEqual(new[]{"OnEnemyDeadp","clear-status:6","clear-executor:21","fade:6","end-selection","close-deck","request-win","close-deck"}),"Native final-death order precedes one win request.");
        Check(Int(2,"enemy/count")==0&&run.State.Entities[2].Fields["roster/enemies"].AsReferences().Count==0&&run.State.Entities[6].Fields["status/hasDead"].AsBoolean(),"Finalization removes one roster occurrence and decrements count once.");
        var n=run.Hooks.Trace.Count;run.End.EnemyDead(6);Check(run.Hooks.Trace.Count==n,"Duplicate final death cannot double-count or repeat callbacks.");
        Check(run.State.Entities[2].Fields["fight/fightType"].AsInt64()==3,"Sending Win does not acknowledge server delivery.");
        Check(!run.State.Entities[3].Fields["ui/InIEn"].AsBoolean()&&Int(3,"ui/SpecialCount")==0&&run.State.Entities[3].Fields["ui/SelectType/isNull"].AsBoolean(),"Win cancels the native selection instance and resets choice flags.");
        var work=run.End.ReceiveWin();Check(work>0&&run.State.Entities[2].Fields["fight/fightType"].AsInt64()==0&&Int(1,"skillTime/skill")==3,"Win waits after PerWin and the None transition, before cooldown/reset work.");
        var before=SnapshotCodec.SemanticFingerprint(run.State.Build());Check(!run.End.TryCompleteWin(work)&&SnapshotCodec.SemanticFingerprint(run.State.Build())==before,"An animation wait cannot mutate or award early.");
        run=Bind(SnapshotCodec.Decode(SnapshotCodec.Encode(run.State.Build())).Fork());Set(2,"ui/NowAnimation",StateValue.Boolean(false));
        var sawFirstReset=false;
        run.Hooks.OnEvent=name=>{if(name=="Win"){sawFirstReset=run.State.Entities[30].Fields["vars/ExCost"].AsText()=="0"&&run.State.Entities[31].Fields["Self"].AsReference()==5;Set(30,"vars/ExCost",StateValue.Text("88"));Set(30,"vars/permanentGrowth",StateValue.Text("4"));Set(1,"role/sumFeat",StateValue.Int32(20));Set(2,"win/rewardMultiplier",StateValue.Int32(3));}};
        Check(run.End.TryCompleteWin(work)&&sawFirstReset,"A saved win wait resumes and resets card temporaries before Win listeners.");
        Check(Int(1,"skillTime/skill")==0&&Int(1,"role/sumFeat")==477,"Scoring reads RewardMul and score after callbacks, then adds mode bonus.");
        Check(run.State.Entities[30].Fields["vars/ExCost"].AsText()=="0"&&run.State.Entities[30].Fields["vars/permanentGrowth"].AsText()=="4","The second reset removes temporary callback changes while retaining permanent growth.");
        Check(NativeStatusLists.Read(run.State,run.State.Entities[33].Fields["alias"].AsReference()).Count==0&&run.State.Entities[31].Fields["Self"].AsReference()==0,"Executor clearing mutates the list shared with closures.");
        Check(run.Hooks.Trace.Count(x=>x=="clear-executor:31")==5,"Repeated physical cards across deck reserve enchantments and blessing runtime preserve each native cleanup occurrence.");
        Check(run.Hooks.Trace.Take(3).SequenceEqual(new[]{"Winlevel_1","Winp","Win"})&&run.Hooks.Trace.Contains("chest"),"Level, player and global win events precede chest handoff.");
        Check(!run.End.TryCompleteWin(work)&&!AdventureLabels.TryGetTerminalLabel(OutcomeKind.BattleWon,out _),"A consumed continuation is not replayed and battle victory is not an adventure label.");
        run=Start();Set(2,"enemy/wheelEnabled",StateValue.Boolean(true));Set(2,"enemy/pendingCount",StateValue.Int32(2));Set(2,"enemy/pending/0",StateValue.Text("next-a"));Set(2,"enemy/pending/1",StateValue.Text("next-b"));run.End.EnemyDead(6);
        Check(Int(2,"enemy/pendingCount")==1&&run.State.Entities[2].Fields["enemy/pending/0"].AsText()=="next-b"&&run.Hooks.Trace.Last()=="create:next-a"&&!run.Hooks.Trace.Contains("request-win"),"A wheel wave dequeues one definition and suppresses victory.");
        run=Start();run.Hooks.OnEvent=name=>{if(name=="OnEnemyDeadp")Set(2,"enemy/count",StateValue.Int32(1));};run.End.EnemyDead(6);
        Check(!run.Hooks.Trace.Contains("request-win"),"Enemy-death callbacks can prevent victory by changing the live count.");
        run=Start();Set(2,"network/serverActive",StateValue.Boolean(false));run.End.EnemyDead(6);
        Check(Int(2,"enemy/count")==1&&run.Hooks.Trace.SequenceEqual(new[]{"clear-executor:21","fade:6"}),"A remote client does not remove enemies or award victory.");
        foreach(var level in new[]{"level_*0","level_10046","level_10048","level_10051"})
        {
            run=Start();Set(2,"fight/level",StateValue.Text(level));Set(2,"ui/NowAnimation",StateValue.Boolean(false));work=run.End.ReceiveWin();run.End.TryCompleteWin(work);
            Check(run.State.Entities[1].Fields["role/InHighTide"].AsBoolean()&&run.Hooks.Trace.Contains("close-fight")&&!run.Hooks.Trace.Contains("chest"),"Special levels close combat without a normal chest.");
            Check(run.Hooks.Trace.Contains("Win"+(level=="level_10046"||level=="level_10051"?"level_*0":level)),"Only the native special level pair redirects the level win event.");
        }
        run=Start();Set(2,"enemy/wheelEnabled",StateValue.Boolean(true));Set(2,"enemy/pendingCount",StateValue.Int32(1));Set(2,"enemy/pending/0",StateValue.Text("unknown"));run.Hooks.CreationBound=false;
        var rejected=false;try{run.End.TrySpawnNextWheelEnemy();}catch(NotSupportedException){rejected=true;}Check(rejected,"An unresolved enemy creation cannot become a successful next wave.");
        run=Start();Set(2,"roster/enemies",StateValue.References(new long[]{0,6}));Set(2,"ui/NowAnimation",StateValue.Boolean(false));work=run.End.ReceiveWin();run.End.TryCompleteWin(work);
        Check(run.Hooks.Trace.Contains("warning:win-enemy-destruction")&&!run.Hooks.Trace.Contains("destroy:6")&&run.Hooks.Trace.Contains("Win"),"A native destruction fault aborts that loop but does not suppress later victory events.");
        return checks;
    }
}
