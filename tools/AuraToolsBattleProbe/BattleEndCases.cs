using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using UnityEngine;
using Witch;
using Witch.UI;
using Witch.UI.Window;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private sealed class EndEffects : VitalEffects,INativeBattleEndEffects
    {
        internal NativeBattleEndRules End=null!;
        internal readonly Dictionary<long,NativeStatusRecord> Records=new();
        internal readonly List<long> PendingDestruction=new();
        internal readonly List<string> CreationRequests=new();
        internal bool CreationStub;
        internal long WinWait;
        public override void EnemyDead(long owner)=>End.EnemyDead(owner);
        public override void Enqueue(string name,long owner,IReadOnlyDictionary<string,StateValue> fields)
        {
            base.Enqueue(name,owner,fields);
            if(name=="CurHp"||name=="MaxHp"||name=="Defend")Records[owner]=NativeStatusRecords.Apply(Records[owner],name,fields["value"].AsInt32()).Last();
        }
        public void Emit(string name)=>base.Emit(name,"",NativeVitalObservation.Fields());
        public void ClearStatusListeners(long owner)=>Trace.Add("clear-status:"+owner);
        public void ClearExecutor(long executor)=>Trace.Add("clear-executor:"+executor);
        public void RemovePartner(long owner)=>throw new NotSupportedException("Partner removal is outside this enemy fixture.");
        public void BeginOtherDeathEffect(long owner){Trace.Add("fade:"+owner);PendingDestruction.Add(owner);}
        public void AddEnemy(string id){if(!CreationStub)throw new NotSupportedException("Enemy creation requires its content closure.");CreationRequests.Add(id);}
        public void EndCardSelection()=>Trace.Add("end-selection");
        public void CloseDeck(){if(State.Frames.Count!=0)throw new NotSupportedException("Unbound native selection cancellation.");Trace.Add("close-deck");}
        public void RequestWin()=>Trace.Add("request-win");
        public void ResetPlayerTurnDone()=>Trace.Add("reset-turn");
        public void ScheduleWinContinuation(long work)=>WinWait=work;
        public void DestroyRemainingEnemy(long owner)=>throw new NotSupportedException("Unexpected surviving enemy at victory.");
        public void NativeWarning(string code)=>throw new InvalidOperationException("Unexpected native fault in the complete fixture: "+code);
        public int SettlementScoreBonus()=>0; // Verified ordinary-mode default; other modes require their own rule.
        public void ClearFightEvents()=>Trace.Add("clear-fight-events");
        public void ShowChest()=>Trace.Add("chest");
        public void CloseFightUi(){Trace.Add("close-fight");var battle=State.Entities.Values.Single(x=>x.Kind==EntityKind.Battle);State.Entities[battle.Id]=battle.WithField("ui/present",StateValue.Boolean(false));}
        internal static EndEffects Create(BattleSnapshot snapshot)
        {
            var result=new EndEffects{State=snapshot.Fork()};result.Vital=new NativeVitalRules(result.State,result);result.Death=new LegacyDeathOracle(result.State,result.Vital,result);
            result.End=new NativeBattleEndRules(result.State,result.Vital,result);
            var battle=result.State.Entities.Values.Single(x=>x.Kind==EntityKind.Battle);
            foreach(var field in battle.Fields.Where(x=>x.Key.StartsWith("authoritativeStatus/",StringComparison.Ordinal)))
            {
                var id=field.Key.Substring("authoritativeStatus/".Length);
                if(battle.Fields.TryGetValue("status/"+id,out var owner))result.Records[owner.AsReference()]=NativeStatusRecord.Read(result.State.Entities[field.Value.AsReference()]);
            }
            return result;
        }
    }
    private IEnumerator BattleEndCase()
    {
        var manager=EnemyManager.Instance;var definition=manager.enemyList.First().data["Id"];
        while(manager.enemyList.Count<2)manager.AddEnemy(definition);
        yield return Stable();
        Check(MapManager.Instance.ModeMapManager is NormalMapManager&&MapManager.Instance.ModeMapManager.GetCurrentSettlementScoreBonus()==0,"ordinary mode settlement default is bound");
        var player=(StatusManager)FightPlayer.Instance.Status;var enemies=manager.enemyList.ToArray();
        using var events=new NativeVitalObservation(new[]{player}.Concat(enemies.Select(x=>(StatusManager)x.Status)).ToArray());
        using var lifecycle=new NativeBattleEndObservation(events);
        var wheel=typeof(EnemyManager).GetField("wheelBattleEnabled",All)!;var pending=(Queue<string>)typeof(EnemyManager).GetField("pendingEnemyQueue",All)!.GetValue(manager);
        var savedWheel=(bool)wheel.GetValue(manager);var savedPending=pending.ToArray();var waveCases=0;
        try
        {
            lifecycle.SuppressCreation=true;
            foreach(var configuration in new[]{(Enabled:false,Count:2),(Enabled:true,Count:0),(Enabled:true,Count:2)})
            {
                wheel.SetValue(manager,configuration.Enabled);pending.Clear();for(var i=0;i<configuration.Count;i++)pending.Enqueue(definition);
                var captured=BattleCaptureRuntime.Capture();var model=EndEffects.Create(captured.Snapshot);model.CreationStub=true;lifecycle.CreationRequests.Clear();
                var predicted=model.End.TrySpawnNextWheelEnemy();var actual=manager.TrySpawnNextWheelEnemy();
                var battle=model.State.Entities.Values.Single(x=>x.Kind==EntityKind.Battle);
                if(actual!=predicted||pending.Count!=battle.Fields["enemy/pendingCount"].AsInt32()||!model.CreationRequests.SequenceEqual(lifecycle.CreationRequests))throw new InvalidOperationException("Native wheel request differs.");
                waveCases++;
            }
        }
        finally{lifecycle.SuppressCreation=false;wheel.SetValue(manager,savedWheel);pending.Clear();foreach(var id in savedPending)pending.Enqueue(id);}
        Check(waveCases==3,"native wheel queue and creation request ordering match");details["wheelRequestCases"]=waveCases;
        foreach(var enemy in enemies)
        {
            var status=(StatusManager)enemy.Status;status.maxHp=100;status.curHp=60;status.defend=0;
            status.dynamicVariables["liveCount"]=0;status.dynamicVariables["MaxChangeHp"]=1;status.dynamicVariables["thisHP"]=0;status.dynamicVariables["AttackedDefaultDamage"]=0;status.dynamicVariables["AttackedPercentDamage"]=1;status.DamageFilter.Clear();
            FightManager.Instance.statusData[status.InstanceId]=new StatusDataTransfer(status);
        }
        var card=RoleTable.Instance.cardList.First();var executor=(ScriptExecutor)card.scriptExecutor;executor.Self=player;executor.Object.Clear();executor.Object.Add(enemies[0].Status);
        var sharedTargets=executor.Object;
        card.Vars["ExCost"]="15";card.Vars["auraPersistent"]="5";RoleTable.Instance.SkillTime["careercard_1"]=4;
        var levelId=FightManager.Instance.level;
        foreach(var name in new[]{"OnEnemyDead"+player.InstanceId,"PerWin","Win"+levelId,"Win"+player.InstanceId,"Win"})events.ObserveEvent(name);
        var before=Capture("battle-end-before");var simulation=EndEffects.Create(before.Snapshot);
        var battleId=simulation.State.Entities.Values.Single(x=>x.Kind==EntityKind.Battle).Id;
        var adventureId=simulation.State.Entities.Values.Single(x=>x.Kind==EntityKind.Adventure).Id;
        long Unit(StatusManager status)=>simulation.State.Entities.Values.Single(x=>x.Kind==EntityKind.Unit&&x.Fields["unit/InstanceId"].AsText()==status.InstanceId).Id;
        long Config(DataConfig config)=>simulation.State.Entities.Values.Single(x=>x.Fields.TryGetValue("vars/InstanceID",out var id)&&id.AsText()==config.InstanceID).Id;
        var nativeIdentities=new Dictionary<object,long>();
        foreach(var unit in new[]{player}.Concat(enemies.Select(x=>(StatusManager)x.Status)))nativeIdentities[unit]=Unit(unit);
        void Bind(DataConfig config){var id=Config(config);if(config.scriptExecutor!=null)nativeIdentities[config.scriptExecutor]=simulation.State.Entities[id].Fields["executor"].AsReference();}
        foreach(var config in RoleTable.Instance.cardList.Concat(RoleTable.Instance.UnCardList).Concat(RoleTable.Instance.enchasedDict.Values))Bind(config);
        foreach(var enemy in enemies)Bind(enemy.dataConfig);
        foreach(var config in (IEnumerable<DataConfig>)typeof(BlessingRelic).GetField("DataConfigs",All)!.GetValue(Singleton<BlessingRelic>.Instance))Bind(config);
        lifecycle.Identity=value=>nativeIdentities.TryGetValue(value,out var id)?id:(long?)null;
        var cardId=Config(card);var observedFirstReset=false;var predictedFirstReset=false;var completed=false;
        events.Callback=(name,type,data)=>{if(name=="Win"){observedFirstReset=card.Vars["ExCost"]=="0"&&ReferenceEquals(executor.Self,player);card.Vars["ExCost"]="88";card.Vars["auraPersistent"]="7";}};
        simulation.Callback=(name,type,data)=>{if(name=="Win"){predictedFirstReset=simulation.State.Entities[cardId].Fields["vars/ExCost"].AsText()=="0";simulation.State.Entities[cardId]=simulation.State.Entities[cardId].WithField("vars/ExCost",StateValue.Text("88")).WithField("vars/auraPersistent",StateValue.Text("7"));}};
        lifecycle.BeforeWin=()=>simulation.End.ReceiveWin();
        lifecycle.BeforeWinLogic=()=>
        {
            // Replay the externally observed animation-ready barrier, not future gameplay values.
            simulation.State.Entities[battleId]=simulation.State.Entities[battleId].WithField("ui/NowAnimation",StateValue.Boolean(false));
            if(!simulation.End.TryCompleteWin(simulation.WinWait))throw new InvalidOperationException("Win continuation did not finish.");
        };
        lifecycle.AfterReset=()=>completed=true;
        events.Reset(false);
        for(var i=0;i<enemies.Length;i++)
        {
            var enemy=(StatusManager)enemies[i].Status;var owner=Unit(enemy);
            simulation.Vital.Hit(owner,200,"Normal","aura-fixture",player.InstanceId);
            simulation.Records[owner]=LegacyStatusResolutionOracle.Resolve(simulation.State,owner,simulation.Records[owner],simulation.Death);
            enemy.Hit(200,"Normal","aura-fixture",player.InstanceId);
            var expectedRemaining=enemies.Length-i-1;
            yield return Until(()=>EnemyManager.enemyCount==expectedRemaining,"native enemy finalization");
        }
        yield return Until(()=>completed||lifecycle.Error!=null,"native victory settlement",30);
        events.Recording=false;
        if(lifecycle.Error!=null)throw lifecycle.Error;if(events.Error!=null)throw events.Error;
        if(!simulation.Trace.SequenceEqual(events.Trace))throw new InvalidOperationException("Battle end sequence differs\nexpected:"+string.Join("\n",simulation.Trace)+"\nactual:"+string.Join("\n",events.Trace));
        Check(observedFirstReset&&predictedFirstReset&&card.Vars["ExCost"]=="0"&&card.Vars["auraPersistent"]=="7"&&sharedTargets.Count==0&&executor.Self==null,"native victory resets temporary card state twice and clears shared target aliases");
        Check(RoleTable.Instance.SkillTime.Values.All(x=>x==0)&&simulation.State.Entities[adventureId].Fields["role/sumFeat"].AsInt32()==RoleTable.Instance.sumFeat&&FightManager.Instance.fightType==FightType.None,
            "native victory cooldown score and battle-none transition match");
        Check(EnemyManager.enemyCount==0&&manager.enemyList.Count==0&&simulation.Trace.Count(x=>x=="request-win")==1,"real lethal hits remove enemies and request victory once");
        details["battleEndTrace"]=events.Trace.ToArray();details["enemyFinalizations"]=enemies.Length;details["laterDestructionObservations"]=lifecycle.LaterDestructions.ToArray();
        Check(!AdventureLabels.TryGetTerminalLabel(OutcomeKind.BattleWon,out _),"battle victory remains separate from adventure terminal labels");
        var settled=Capture("battle-end-settled");
        Check(settled.Snapshot.Boundary==DecisionBoundary.BattleSettlement&&settled.Snapshot.Execution.RunId==before.Snapshot.Execution.RunId&&
            settled.Snapshot.Execution.BattleId==before.Snapshot.Execution.BattleId&&settled.Snapshot.Execution.ControlSessionId=="manual-settlement",
            "settlement capture retains battle identity without reopening combat control");
    }
}
