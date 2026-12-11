using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Hosting;
using HarmonyLib;
using Witch.Core;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        private sealed class EnemyLease
        {
            internal BattlePolicy Rule=null!;
            internal ExpeditionEnemyTerms Terms=null!;
            internal Enemy Body=null!;
            internal StatusManager Status=null!;
            internal object Epoch=null!;
            internal ScopeRef? Battle;
            internal string Seed="";
            internal int Round;
        }
        private sealed class SpawnReceipt {internal bool Issued,Complete;internal int Base;internal readonly List<string> Instances=new();}
        private sealed class EnemyActionCall
        {
            internal readonly EnemyLease Origin;
            internal bool Observed;
            internal EnemyActionCall(EnemyLease origin){Origin=origin;}
        }
        [ThreadStatic] private static EnemyActionCall? enemyAction;
        private readonly ConditionalWeakTable<StatusManager,EnemyLease> expeditionEnemies=new ConditionalWeakTable<StatusManager,EnemyLease>();
        private readonly ConditionalWeakTable<object,SpawnReceipt> expeditionSpawns=new ConditionalWeakTable<object,SpawnReceipt>();
        private readonly List<EnemyLease> unboundEnemies=new();
        private static readonly System.Reflection.FieldInfo LoadingEnemies=AccessTools.Field(typeof(EnemyManager),"InitLoad");
        private static readonly System.Reflection.FieldInfo WheelEnemies=AccessTools.Field(typeof(EnemyManager),"wheelBattleEnabled");
        private static readonly System.Reflection.FieldInfo ExpeditionBuffBar=AccessTools.Field(typeof(StatusManager),"buffBarUI");

        private void AttachExpeditionEnemies()
        {
            AttachCardHealth();
            patches.Patch(AccessTools.Method(typeof(ObjectAction),nameof(ObjectAction.ActionExecute)),prefix:
                new HarmonyMethod(typeof(NativeModes),nameof(BeginDeckAction)),finalizer:new HarmonyMethod(typeof(NativeModes),nameof(EndDeckAction)));
            patches.Patch(AccessTools.Method(typeof(EnemyManager),"LoadRes",new[]{typeof(string)}),
                prefix:new HarmonyMethod(typeof(NativeModes),nameof(BeginOriginalRoster)),finalizer:new HarmonyMethod(typeof(NativeModes),nameof(EndOriginalRoster)));
            const string init = "UserCode_Init__String__Byte[]__Byte[]__Single__Single";
            var initializeFight = AccessTools.DeclaredMethod(typeof(FightManager), init,
                new[] { typeof(string), typeof(byte[]), typeof(byte[]), typeof(float), typeof(float) })
                ?? throw new MissingMethodException(nameof(FightManager), init);
            patches.Patch(initializeFight, finalizer: new HarmonyMethod(typeof(NativeModes), nameof(EndOriginalFightInit)));
            patches.Patch(AccessTools.Method(typeof(EnemyManager),"AddEnemy",new[]{typeof(string)}),postfix:
                new HarmonyMethod(typeof(NativeModes),nameof(ExpeditionEnemyAdded)));
            patches.Patch(AccessTools.Method(typeof(OtherObj),"DoAction",Type.EmptyTypes),postfix:
                new HarmonyMethod(typeof(NativeModes),nameof(ExpeditionEnemyAction)));
            patches.Patch(AccessTools.Method(typeof(EventCenter),"EventTrigger",new[]{typeof(string),typeof(bool)}),prefix:
                new HarmonyMethod(typeof(NativeModes),nameof(ExpeditionEnemyRound)));
        }
        private static bool BodyAlive(EnemyLease lease)
        {
            var f=lease.Rule.Fight;
            return lease.Rule.IsCurrent(lease.Rule.Adventure)&&ReferenceEquals(lease.Epoch,f.TempVarsMap)&&!f.IsFake&&
                lease.Status!=null&&lease.Body!=null&&ReferenceEquals(lease.Body.Status,lease.Status)&&lease.Status.CurHp>0&&
                lease.Status.state!=IStatusManager.State.Dead&&f.enemyManager?.enemyList?.Contains(lease.Body)==true&&
                f.statuses.TryGetValue(lease.Status.InstanceId,out var live)&&ReferenceEquals(live,lease.Status);
        }
        private bool CanRunEnemyAction(EnemyLease lease)
        {
            var phase=lease.Rule.Fight.fightType;
            return lease.Battle.HasValue&&lease.Battle.Equals(World.EncounterBattle)&&phase!=FightType.None&&phase!=FightType.Init&&
                phase!=FightType.Win&&phase!=FightType.Escape&&phase!=FightType.Loss&&BodyAlive(lease);
        }
        private void BindExpeditionEnemies(ScopeRef scope)
        {
            foreach(var lease in unboundEnemies)if(BodyAlive(lease))lease.Battle=scope;
            unboundEnemies.Clear();
        }
        private bool SameEnemySource(DataType type,ExpeditionTableEntry item)
        {
            try{return item.Source==ObservedEnemySource(type,item.Id);}
            catch(Exception){return false;}
        }
        private void ApplyEnemyBuff(EnemyLease lease,ExpeditionTableEntry entry,int amount)
        {
            if(!BodyAlive(lease)||amount<=0)return;
            if(!SameEnemySource(DataType.Buff,entry)){Diag.For(World.Log, "mode.expedition-buff-unavailable")?.Write(("id", entry.Id));return;}
            int before=lease.Status.GetBuff(entry.Id)?.buffConfig.Level??0;
            lease.Status.AddBuff(entry.Id,amount);
            int after=lease.Status.GetBuff(entry.Id)?.buffConfig.Level??0;
            Diag.For(World.Log, "mode.expedition-buff")?.Write(
                ("unit", lease.Status.InstanceId), ("buff", entry.Id), ("requested", amount),
                ("before", before), ("after", after));
        }
        private static void ExpeditionEnemyAdded(EnemyManager __instance,string __result)
        {
            var h=ActiveExpedition();var policy=CurrentBattlePolicy();var node=policy?.Expedition;var terms=node?.EnemyTerms;
            if(h==null||policy==null||node==null||terms==null||!ReferenceEquals(__instance,EnemyManager.Instance)||policy.Fight.TempVarsMap==null||
                __result==null||!policy.Fight.statuses.TryGetValue(__result,out var status)||status==null||status.fatherObject is not Enemy body||
                !__instance.enemyList.Contains(body)||!ReferenceEquals(body.Status,status))return;
            try{h.AddOriginalDeckIntent(policy,node,body,status);}
            catch(Exception error)
            {
                var token=h.OriginalRosterToken();if(token!=null)h.StopOriginalRoster(token);
                throw new RosterFault("无法安装原敌人的意图。",error);
            }
            try
            {
                if(policy.Fight.isServer&&PlayerManager.Instance?.isServer==true&&ExpeditionBuffBar.GetValue(status) is BuffBarUI bar&&!bar.isDisplay&&
                    !h.expeditionEnemies.TryGetValue(status,out _))
                {
                    var lease=new EnemyLease{Rule=policy,Body=body,Status=status,Terms=terms,Epoch=policy.Fight.TempVarsMap,
                        Seed=node.Run+"/"+node.Floor+"/"+node.Position+"/"+node.Destination+"/"+status.InstanceId};
                    h.expeditionEnemies.Add(status,lease);
                    if(policy.Fight.fightType==FightType.Init||!policy.Battle.HasValue)h.unboundEnemies.Add(lease);
                    else lease.Battle=policy.Battle;
                    if(terms.Pressure!=null)h.ApplyEnemyBuff(lease,terms.Pressure,node.Pressure);
                    if(terms.Evolution.Length>0)
                        for(int i=0;i<node.Evolution&&BodyAlive(lease);i++)
                        {
                            var entry=ExpeditionEnemyTerms.Pick(terms.Evolution,lease.Seed+"/evolution/"+i);
                            h.ApplyEnemyBuff(lease,entry,entry.Amount);
                        }
                }
            }
            catch(Exception error){h.ExpeditionProblem(error);}
            h.MaterializeReinforcements(__instance,policy,terms);
        }
        private void MaterializeReinforcements(EnemyManager enemies,BattlePolicy policy,ExpeditionEnemyTerms terms)
        {
            if(terms.Reinforcements.Length==0||!ReferenceEquals(policy.Fight,FightManager.Instance)||
                !(bool)LoadingEnemies.GetValue(enemies)||enemies.LevelId!=policy.Level||!policy.IsCurrent(policy.Adventure))return;
            var rows=EnemyManager.levelData;
            if(rows==null||!rows.TryGetValue("EnemyIds",out var list))return;
            var baseRoster=list.Split(',').Select(s=>s.Trim()).Where(s=>s.Length!=0).ToArray();
            if((bool)WheelEnemies.GetValue(enemies))baseRoster=baseRoster.Take(1).ToArray();
            if(!enemies.enemyList.Select(e=>e.dataConfig.data["Id"]).SequenceEqual(baseRoster,StringComparer.Ordinal))return;
            var issued=expeditionSpawns.GetValue(policy.Fight.TempVarsMap,_=>new SpawnReceipt());
            if(issued.Issued)return;issued.Issued=true;issued.Base=enemies.enemyList.Count;
            var originals=approvedRoster??throw new RosterFault("缺少增援准入原件。");
            for(int index=0;index<originals.Rows.Length;index++)
            {
                CheckOriginalRoster(originals);
                var entry=originals.Rows[index];string actual=enemies.AddEnemy(entry.Id);
                if(!policy.Fight.statuses.TryGetValue(actual,out var status)||status.fatherObject is not Enemy original||
                    enemies.enemyList.Count!=issued.Base+index+1||!ReferenceEquals(enemies.enemyList[issued.Base+index],original)||
                    NativeRowDigest(original.dataConfig)!=originals.NativeRows[index]||original.dataConfig.data["Id"]!=entry.Id)
                    throw new RosterFault("增援原件没有注册到所批准的宿主位置　"+entry.Id);
                issued.Instances.Add(actual);Diag.For(World.Log, "mode.expedition-spawn")?.Write(("id", entry.Id), ("unit", actual));
            }
            CheckOriginalRoster(originals);issued.Complete=true;
        }
        private static void ExpeditionEnemyAction(OtherObj __instance,ref IEnumerator __result)
        {
            var h=ActiveExpedition();
            if(h==null||__result==null||__instance is not Enemy enemy||enemy.Status is not StatusManager status||
                !h.expeditionEnemies.TryGetValue(status,out var lease)||!h.CanRunEnemyAction(lease))return;
            __result=ObserveOriginalAction(__result,new EnemyActionCall(lease));
        }
        private static IEnumerator ObserveOriginalAction(IEnumerator native,EnemyActionCall original)
        {
            try
            {
                while(true)
                {
                    var prior=enemyAction;bool more;
                    try{enemyAction=original;more=native.MoveNext();}finally{enemyAction=prior;}
                    if(!more)yield break;
                    yield return native.Current;
                }
            }
            finally{(native as IDisposable)?.Dispose();}
        }
        private static void ExpeditionEnemyRound(string __0,bool __1)
        {
            var h=ActiveExpedition();var call=enemyAction;var source=call?.Origin;
            if(h==null||source==null||call!.Observed||__1||__0!="StartRound"+source.Status.InstanceId||
                !source.Rule.Fight.isServer||FightUI.IsReset||!h.CanRunEnemyAction(source))return;
            call.Observed=true;
            try
            {
                int round=checked(++source.Round),stacks=source.Terms.Pressure==null?0:source.Status.GetBuff(source.Terms.Pressure.Id)?.buffConfig.Level??0;
                var pool=source.Terms.Turn;
                for(int i=0;i<stacks&&pool.Length>0&&h.CanRunEnemyAction(source);i++)
                {
                    var entry=ExpeditionEnemyTerms.Pick(pool,source.Seed+"/turn/"+round+"/"+i);
                    h.ApplyEnemyBuff(source,entry,entry.Amount);
                }
                foreach(var program in source.Terms.Programs)
                {
                    var trait=source.Terms.Evolution.FirstOrDefault(t=>t.Id==program.Trait);
                    if(trait==null||!h.CanRunEnemyAction(source)||(source.Status.GetBuff(trait.Id)?.buffConfig.Level??0)<=0)continue;
                    var deps=ExpeditionEnemyTerms.Dependencies(program).ToHashSet(StringComparer.Ordinal);
                    var originalBuffs=source.Terms.ProgramBuffs.Where(b=>deps.Contains(b.Id)).ToArray();
                    bool SourcesReady()=>originalBuffs.All(b=>h.SameEnemySource(DataType.Buff,b));
                    if(!SourcesReady())
                    {Diag.For(h.World.Log, "mode.expedition-program-unavailable")?.Write(("trait", program.Trait));continue;}
                    if(source.Status.MirrorSc is ScriptExecutor e&&ReferenceEquals(e.Self,source.Status))
                        Execute(e,program.StartRound,()=>h.CanRunEnemyAction(source)&&ReferenceEquals(e.Self,source.Status)&&SourcesReady());
                }
            }
            catch(Exception error){h.ExpeditionProblem(error);}
        }
    }
}
