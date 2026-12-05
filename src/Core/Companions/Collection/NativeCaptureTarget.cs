using System;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Operations;
using Mirror;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Companions.Collection
{
    internal sealed class NativeCaptureRemoval
    {
        internal readonly bool NextWave,VictoryRequested;
        internal readonly string Target,Definition;
        internal NativeCaptureRemoval(string target,string definition,bool wave,bool victory){Target=target;Definition=definition;NextWave=wave;VictoryRequested=victory;}
    }
    /// <summary>The ordinary enemy capture path. An explicit special-phase policy must resolve successors separately.</summary>
    internal sealed class NativeCaptureTarget
    {
        private readonly ICombatEffectsApi effects;
        private readonly CombatUnitRef original;
        private readonly StatusManager status;
        private readonly Enemy enemy;
        private readonly string definition;
        private readonly string variant;
        private bool started;private string? removingCapture;private NativeCaptureRemoval? removal;
        internal string Definition=>definition;
        internal string Instance=>original.InstanceId;
        internal bool SameForm=>enemy!=null&&enemy.dataConfig?.data!=null&&enemy.dataConfig.data.TryGetValue("Id",out var id)&&id==definition&&ReadVariant(enemy,definition)==variant;
        internal bool Partial=>started&&removal==null;
        internal bool OrdinaryWindow=>status!=null&&SameForm&&!status.isResurrecting&&status.CurHp>0&&
            (!status.dynamicVariables.TryGetValue("liveCount",out float lives)||lives<=0)&&
            (status.GetBuff("buff_rebirth")?.buffConfig?.Level??0)<30;
        internal bool Matches(CombatUnitRef unit)=>original.Battle.Equals(unit.Battle)&&original.InstanceId==unit.InstanceId&&original.Generation==unit.Generation;
        internal string Variant=>variant;
        internal bool CompletedFor(string capture)=>removal!=null&&removingCapture==capture;
        internal CombatUnitRef Unit=>original;
        private static string ReadVariant(Enemy enemy,string definition)=>enemy.dataConfig.data.TryGetValue("VariantId",out var value)&&!string.IsNullOrWhiteSpace(value)?value:definition;
        private NativeCaptureTarget(ICombatEffectsApi effects,CombatUnitRef reference,StatusManager status,Enemy enemy,string definition)
        {this.effects=effects;original=reference;this.status=status;this.enemy=enemy;this.definition=definition;variant=ReadVariant(enemy,definition);}
        internal static Result<NativeCaptureTarget> Bind(ICombatEffectsApi effects,CombatUnitRef original)
        {
            var snapshot=effects.GetCombatSnapshot(original.Battle);
            if(!snapshot.IsSuccess)return Result<NativeCaptureTarget>.Failure(snapshot.Error);
            var actual=snapshot.Value.Units.SingleOrDefault(u=>u.InstanceId==original.InstanceId&&u.Unit.Generation==original.Generation);
            var fight=FightManager.Instance;var manager=EnemyManager.Instance;
            if(actual==null||actual.Team!=CombatTeam.Enemies||actual.Dead||actual.CurHp<=0||fight==null||manager==null||
                !fight.statuses.TryGetValue(original.InstanceId,out var target)||target==null||target.fatherObject is not Enemy enemy||!manager.enemyList.Contains(enemy)||
                enemy.dataConfig?.data==null||!enemy.dataConfig.data.TryGetValue("Id",out var id)||string.IsNullOrWhiteSpace(id))
                return Result<NativeCaptureTarget>.Failure(CoreErrorCode.SourceUnavailable,"The original active enemy generation is unavailable.");
            return Result<NativeCaptureTarget>.Success(new NativeCaptureTarget(effects,original,target,enemy,id));
        }
        internal Result<NativeCaptureRemoval> RemoveAfterConfirmation(bool authoritative)=>RemoveForCapture(authoritative,"native-baseline/"+original.InstanceId);
        internal Result<NativeCaptureRemoval> RemoveForCapture(bool authoritative,string capture)
        {
            if(string.IsNullOrEmpty(capture)||removingCapture!=null&&removingCapture!=capture)return Result<NativeCaptureRemoval>.Failure(CoreErrorCode.Conflict,"Another capture owns the retirement of this target generation.");
            if(removal!=null)return Result<NativeCaptureRemoval>.Success(removal);
            if(started)return Result<NativeCaptureRemoval>.Failure(CoreErrorCode.NeedsReconciliation,"A partial native capture removal requires observation.");
            if(NetworkServer.active!=authoritative)return Result<NativeCaptureRemoval>.Failure(CoreErrorCode.NotAuthorized,"The captured enemy's authority or replica role has changed.");
            if(authoritative&&!OrdinaryWindow)return Result<NativeCaptureRemoval>.Failure(CoreErrorCode.Conflict,"The original enemy is outside its ordinary capture window.");
            var valid=Bind(effects,original);if(!valid.IsSuccess)return Result<NativeCaptureRemoval>.Failure(valid.Error);
            var fight=FightManager.Instance;var manager=EnemyManager.Instance;var view=UIManager.Instance.GetUI<FightUI>("FightUI");
            if(!ReferenceEquals(valid.Value.status,status)||!ReferenceEquals(valid.Value.enemy,enemy)||valid.Value.definition!=definition||valid.Value.variant!=variant||view==null||
                manager.enemyList.Count!=EnemyManager.enemyCount)return Result<NativeCaptureRemoval>.Failure(CoreErrorCode.Conflict,"The original battle or enemy accounting changed.");
            removingCapture=capture;started=true;
            try
            {
                string id=original.InstanceId;
                if(!manager.enemyList.Remove(enemy))throw new InvalidOperationException("The reserved enemy already left the encounter.");
                EnemyManager.enemyCount--;
                fight.statuses.Remove(id);fight.statusData.Remove(id);fight.ActionQueue.RemoveAll(item=>item!=null&&item.InstanceId==id);
                view.StatusList.RemoveAll(entry=>ReferenceEquals(entry,status));
                var map=TempDataManager.Instance?.RoleStatusMap;if(map!=null)foreach(var units in map.Values)units?.RemoveAll(item=>item==id);
                EventCenter.Instance.Clear(status);enemy.enabled=false;enemy.gameObject.SetActive(false);UnityEngine.Object.Destroy(enemy.gameObject);
                bool wave=false,win=false;
                if(authoritative&&EnemyManager.enemyCount==0){wave=manager.TrySpawnNextWheelEnemy();if(!wave){view.CanWin();win=true;}}
                removal=new NativeCaptureRemoval(id,definition,wave,win);return Result<NativeCaptureRemoval>.Success(removal);
            }
            catch(Exception ex){return Result<NativeCaptureRemoval>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
        }
    }
}
