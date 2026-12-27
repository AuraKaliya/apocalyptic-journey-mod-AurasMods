using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Witch.Core;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        private sealed class ApprovedRoster
        {
            internal string Token="";
            internal IDataConfig[] Originals=Array.Empty<IDataConfig>();
            internal string[] NativeRows=Array.Empty<string>();
            internal ExpeditionTableEntry[] Rows=Array.Empty<ExpeditionTableEntry>();
            internal ExpeditionTableEntry[] Buffs=Array.Empty<ExpeditionTableEntry>();
            internal ExpeditionIntentSource[] Intents=Array.Empty<ExpeditionIntentSource>();
        }
        private sealed class RosterFault:Exception
        {
            internal RosterFault(string message,Exception? inner=null):base(message,inner){}
        }
        private ApprovedRoster? approvedRoster;
        private string stoppedRoster="",reportedRosterFault="",lastMissing="";
        private TimeSpan nextRosterCheck;
        private void ClearEnemyRoster()
        {approvedRoster=null;stoppedRoster=reportedRosterFault=lastMissing="";nextRosterCheck=TimeSpan.MinValue;unboundEnemies.Clear();}
        private bool AcceptOriginalRoster(ExpeditionFloor floor,string token)
        {
            var terms=floor.Visited?.EnemyTerms;
            if(terms==null)return true;
            var rows=terms.Reinforcements;
            if(stoppedRoster==token||OriginalRosterToken()!=token)return false;
            if(approvedRoster?.Token==token)return true;
            if(lastMissing==token&&RuntimeClock.Elapsed<nextRosterCheck)return false;
            try
            {
                var originals=new IDataConfig[rows.Length];
                for(int i=0;i<rows.Length;i++)
                {
                    var row=rows[i];
                    if(!SameEnemySource(DataType.Enemy,row)||!GameConfigManager.Instance.DataConfigCache.TryGetValue(row.Id,out var original))
                        throw new InvalidOperationException("本机未备齐本节点的原生敌人定义，请恢复该版本　"+row.Id);
                    originals[i]=original;
                }
                var buffs=terms.Turn.Concat(terms.Evolution).Concat(terms.ProgramBuffs).Concat(terms.Pressure==null?
                    Array.Empty<ExpeditionTableEntry>():new[]{terms.Pressure}).GroupBy(x=>x.Id,StringComparer.Ordinal).Select(g=>g.First()).ToArray();
                foreach(var buff in buffs)if(!SameEnemySource(DataType.Buff,buff))
                    throw new InvalidOperationException("本机未备齐本节点的状态原型，请恢复该版本　"+buff.Id);
                foreach(var item in terms.DeckIntents)CheckIntentSource(item);
                approvedRoster=new ApprovedRoster{Token=token,Rows=rows,Originals=originals,NativeRows=originals.Select(NativeRowDigest).ToArray(),Buffs=buffs,Intents=terms.DeckIntents};lastMissing="";
                return true;
            }
            catch(Exception e){lastMissing=token;nextRosterCheck=RuntimeClock.AfterSeconds(1);ExpeditionProblem(e);return false;}
        }
        internal void StopOriginalRoster(string token)
        {
            if(token.Length!=64||token!=OriginalRosterToken()||stoppedRoster==token)return;
            stoppedRoster=token;
            ExpeditionProblem(new InvalidOperationException("本次战斗的原生敌人队列未完整建立，战斗已中止。恢复相同发布原件后，从原存档重新进入房间。"));
            if(!World.IsRemote)World.PublishFinale();
        }
        private void CheckOriginalRoster(ApprovedRoster roster,bool includeBuffs=false)
        {
            if(stoppedRoster==roster.Token||roster.Token!=OriginalRosterToken())
                throw new RosterFault("原战斗或房间代次已经关闭。");
            for(int i=0;i<roster.Rows.Length;i++)
            {
                var rule=roster.Rows[i];
                if(!GameConfigManager.Instance.DataConfigCache.TryGetValue(rule.Id,out var original)||
                    !ReferenceEquals(original,roster.Originals[i])||!SameEnemySource(DataType.Enemy,rule))
                    throw new RosterFault("本机原生增援物料在进入节点后变更　"+rule.Id);
            }
            if(includeBuffs)
            {
                foreach(var item in roster.Intents)CheckIntentSource(item);
                foreach(var buff in roster.Buffs)if(!SameEnemySource(DataType.Buff,buff))
                    throw new RosterFault("本机原生状态物料在进入节点后变更　"+buff.Id);
        }
        }
        private void CheckIntentSource(ExpeditionIntentSource item)
        {
            if(!SameEnemySource(DataType.EnemyCard,item.Intent)||!SameEnemySource(DataType.Card,item.Card))
                throw new RosterFault("本机的敌方意图或其永久卡原件发生变化　"+item.Intent.Id);
        }
        private static void BeginOriginalRoster(EnemyManager __instance,string __0,out ApprovedRoster? __state)
        {
            __state=null;var h=ActiveExpedition();var policy=CurrentBattlePolicy();
            if(h==null||policy?.Expedition?.EnemyTerms==null||policy.Level!=__0||
                !ReferenceEquals(__instance,policy.Fight.enemyManager))return;
            var token=h.OriginalRosterToken();
            __state=h.approvedRoster;
            if(__state==null||__state.Token!=token)
            {if(token!=null)h.StopOriginalRoster(token);throw new RosterFault("未取得本房间与原节点的整组增援准入。");}
            h.CheckOriginalRoster(__state,true);
        }
        private static Exception? EndOriginalRoster(EnemyManager __instance,ApprovedRoster? __state,Exception? __exception)
        {
            if(__state==null)return __exception;
            var h=ActiveExpedition();var fight=FightManager.Instance;
            if(h==null||fight==null)return __exception;
            if(__exception==null&&__state.Rows.Length==0)return null;
            if(__exception==null&&h.expeditionSpawns.TryGetValue(fight.TempVarsMap,out var done)&&done.Complete&&
                __instance.enemyList.Count>=__state.Rows.Length)
            {
                var tail=__instance.enemyList.Skip(done.Base).Take(__state.Rows.Length).ToArray();
                if(tail.Select(x=>x.Status.InstanceId).SequenceEqual(done.Instances,StringComparer.Ordinal)&&
                    tail.Select(x=>x.dataConfig.data["Id"]).SequenceEqual(__state.Rows.Select(x=>x.Id),StringComparer.Ordinal))return null;
            }
            h.StopOriginalRoster(__state.Token);
            return new RosterFault("本组原生敌人未通过完整出场核对。",__exception);
        }
        private static Exception? EndOriginalFightInit(Exception? __exception)
        {
            if(__exception is not RosterFault fault)return __exception;
            var h=ActiveExpedition();var token=h?.OriginalRosterToken();
            if(h!=null&&token!=null){Diag.For(h.World.Log, "mode.expedition-roster-aborted")?.Write(("detail", fault.Message));h.StopOriginalRoster(token);}
            // The ordinary Init stack unwound before ActionQueue population and ReadyToStart.
            return null;
        }
    }
}
