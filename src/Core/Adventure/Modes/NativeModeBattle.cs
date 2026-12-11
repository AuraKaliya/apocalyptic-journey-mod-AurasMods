using System;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class AdventureModeService
    {
        internal static Result<Unit> ValidateBattleRules(ModeSpec mode)
        {
            var rules=mode.BattleRules;
            if(rules==null)return Ok();
            if(rules.EnemyInitialHealthPercent<1||rules.EnemyInitialHealthPercent>100000)
                return No(CoreErrorCode.InvalidInput,"敌方初始生命须为原生值的 1% 至 100000%。");
            var relics=rules.VictoryRelics;
            if(relics!=null&&(relics.Count<1||relics.Count>16||relics.ExcludedRarities.Count>64||relics.ExcludedRarities.Any(r=>r<0)||
                relics.ExcludedDefinitions.Count>256||relics.ExcludedDefinitions.Any(id=>string.IsNullOrWhiteSpace(id)||id.Length>220||id.Any(char.IsControl))||
                mode.Sections.Any(s=>s.Section==ModeSection.BattleReward&&s.Behavior==ModeBehavior.Replace)))
                return No(CoreErrorCode.InvalidInput,"原生胜利奖励追加需要有效的遗物数量、筛选项与可保留的普通奖励。");
            return Ok();
        }
    }

    internal sealed partial class NativeModes
    {
        internal sealed class BattlePolicy
        {
            private readonly NativeModes host;
            private readonly AdventureModeService.ModeLifetime origin;
            internal readonly ModePlan Plan;
            internal readonly ScopeRef Adventure;
            internal readonly FightManager Fight;
            internal readonly ScopeRef? Battle;
            internal readonly string? Receiver,Level;
            internal readonly ExpeditionEncounter? Expedition;
            internal BattlePolicy(NativeModes host,ModePlan plan,AdventureModeService.ModeLifetime origin,ScopeRef adventure,FightManager fight,ScopeRef? battle)
            {
                this.host=host;this.origin=origin;Plan=plan;Adventure=adventure;Fight=fight;Battle=battle;Level=fight.level;
                Expedition=host.CurrentExpeditionEncounter(fight);
                Receiver=host.World.HostAccess.HasLocalPlayer?host.World.HostAccess.LocalPlayer.Id:null;
            }
            internal bool IsCurrent(ScopeRef adventure)
            {
                var active=host.World.EncounterBattle;
                return ReferenceEquals(host,current)&&host.World.Owns(origin)&&Adventure.Equals(adventure)&&ReferenceEquals(Fight,FightManager.Instance)&&
                    !Fight.IsFake&&Fight.level==Level&&(!Battle.HasValue||!active.HasValue||Battle.Value.Equals(active.Value));
            }
        }
        internal static BattlePolicy? CurrentBattlePolicy()
        {
            var h=current;
            if(h?.installedPlan==null||h.installedPlan.BattleRules==null&&h.installedPlan.Expedition?.Combat==null||h.installed==null||!h.Owns(h.installed)||h.lifetime?.Adventure is not ScopeRef adventure||
                FightManager.Instance==null||FightManager.Instance.IsFake)return null;
            return new BattlePolicy(h,h.installedPlan,h.lifetime,adventure,FightManager.Instance,h.World.EncounterBattle);
        }
        private sealed class EnemyInit
        {
            internal readonly BattlePolicy Rule;internal readonly Enemy Actor;internal readonly DataConfig Source;
            internal readonly EnemyInit? Parent;internal StatusManager? Sampled;
            internal int OriginalMaximum,OriginalCurrent,Maximum,Current;
            internal EnemyInit(BattlePolicy rule,Enemy actor,DataConfig source,EnemyInit? parent)
            {Rule=rule;Actor=actor;Source=source;Parent=parent;}
        }
        [ThreadStatic] private static EnemyInit? initializingEnemy;
        private void AttachBattleRules()
        {
            var enemy=AccessTools.Method(typeof(Enemy),"Init",new[]{typeof(DataConfig),typeof(float),typeof(int),typeof(float)});
            var sample=AccessTools.Method(typeof(StatusManager),"Init",new[]{typeof(FightObject)});
            patches.Patch(enemy,prefix:new HarmonyMethod(typeof(NativeModes),nameof(BeginEnemyInit)),
                finalizer:new HarmonyMethod(typeof(NativeModes),nameof(EndEnemyInit)));
            patches.Patch(sample,prefix:new HarmonyMethod(typeof(NativeModes),nameof(ScaleEnemyAtSample)){priority=Priority.Last});
        }
        private static void BeginEnemyInit(Enemy __instance,DataConfig __0,out EnemyInit? __state)
        {
            __state=null;var rule=CurrentBattlePolicy();
            if(rule==null||rule.Expedition==null&&(rule.Plan.BattleRules?.EnemyInitialHealthPercent??100)==100||__instance==null||__0==null)return;
            __state=new EnemyInit(rule,__instance,__0,initializingEnemy);initializingEnemy=__state;
        }
        private static long Scaled(int initial,int percent)=>((long)initial*percent+50)/100;
        private static void ScaleEnemyAtSample(StatusManager __instance,FightObject __0)
        {
            var init=initializingEnemy;
            if(init==null||init.Sampled!=null||__instance==null||!ReferenceEquals(__0,init.Actor)||__instance.gameObject!=init.Actor.gameObject||
                !ReferenceEquals(init.Actor.dataConfig,init.Source)||!init.Rule.IsCurrent(init.Rule.Adventure))return;
            init.Sampled=__instance;
            int percent=init.Rule.Plan.BattleRules?.EnemyInitialHealthPercent??100;
            int max=init.Actor.MaxHp,present=init.Actor.CurHp;
            long scaledMax=Scaled(max,percent),scaledCurrent=Scaled(present,percent);
            var expedition=init.Rule.Plan.Expedition;
            if(expedition?.Combat is ExpeditionCombat policy&&init.Rule.Expedition is ExpeditionEncounter scene)
            {
                double hp=scene.HealthScale,attack=scene.AttackScale;
                scaledMax=(long)Math.Min(int.MaxValue,Math.Round(scaledMax*hp));scaledCurrent=(long)Math.Min(int.MaxValue,Math.Round(scaledCurrent*hp));
                init.Actor.Attack=(int)Math.Min(int.MaxValue,Math.Max(0,Math.Round(init.Actor.Attack*attack)));
            }
            if(max<=0||present<0||present>max||scaledMax>int.MaxValue||scaledCurrent>int.MaxValue)
            {Diag.For(current?.World.Log, "mode.enemy-health-unavailable")?.Write(
                ("mode", init.Rule.Plan.ModeId), ("unit", init.Actor.InstanceId), ("max", max),
                ("current", present));return;}
            init.OriginalMaximum=max;init.OriginalCurrent=present;
            init.Maximum=(int)Math.Max(1,scaledMax);init.Current=present==0?0:(int)Math.Max(1,Math.Min(scaledCurrent,init.Maximum));
            // Enemy.Init has already finished its native modifiers. StatusManager and the server's initial StatusDataTransfer sample these same two fields next.
            init.Actor.MaxHp=init.Maximum;init.Actor.CurHp=init.Current;
        }
        private static Exception? EndEnemyInit(EnemyInit? __state,Exception? __exception)
        {
            if(__state==null)return __exception;
            initializingEnemy=__state.Parent;
            if(__exception!=null||__state.Maximum==0||__state.Sampled==null||!ReferenceEquals(__state.Sampled,__state.Actor.Status))return __exception;
            var fight=__state.Rule.Fight;
            bool host=fight.netIdentity!=null&&fight.isServer;
            string projection="local";
            if(host)projection=fight.statusData.TryGetValue(__state.Actor.InstanceId,out var row)&&row.maxHp==__state.Maximum&&row.curHp==__state.Current?"matched":"unavailable";
            Diag.For(current?.World.Log, "mode.enemy-health")?.Write(
                ("mode", __state.Rule.Plan.ModeId), ("battle", __state.Rule.Battle?.InstanceId), ("unit", __state.Actor.InstanceId),
                ("maxBefore", __state.OriginalMaximum), ("hpBefore", __state.OriginalCurrent), ("max", __state.Maximum),
                ("hp", __state.Current), ("projection", projection));
            return __exception;
        }
    }
}
