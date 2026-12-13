using System;
using System.Linq;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Mirror;
using Newtonsoft.Json.Linq;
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
        private readonly FightManager originalFight;
        private readonly string definition;
        private readonly string variant;
        private bool started;private string? removingCapture;private NativeCaptureRemoval? removal;
        private string? artPath;private bool artReady;private long retryArt;
        private bool retiredForm;
        internal string Definition=>definition;
        internal string Instance=>original.InstanceId;
        internal bool SameForm
        {
            get
            {
                if(!retiredForm&&(enemy==null||enemy.dataConfig?.data==null||!enemy.dataConfig.data.TryGetValue("Id",out var id)||id!=definition||ReadVariant(enemy,definition)!=variant))retiredForm=true;
                return !retiredForm;
            }
        }
        internal void Supersede()=>retiredForm=true;
        internal bool Partial=>started&&removal==null;
        internal bool SameBody=>ReferenceEquals(originalFight,FightManager.Instance)&&RealBattle&&status!=null&&enemy!=null&&
            originalFight.statuses.TryGetValue(original.InstanceId,out var current)&&ReferenceEquals(current,status)&&
            ReferenceEquals(status.fatherObject,enemy)&&EnemyManager.Instance?.enemyList.Contains(enemy)==true;
        internal bool Live=>SameBody&&SameForm&&!status.isResurrecting&&status.CurHp>0&&status.state!=IStatusManager.State.Dead;
        internal bool CanRetire(CaptureRetirementMode mode)=>mode==CaptureRetirementMode.Captured?
            SameBody&&!status.isResurrecting&&status.CurHp>0&&status.state!=IStatusManager.State.Dead:Supports(mode);
        internal static bool RealBattle=>FightManager.Instance is FightManager fight&&!fight.IsFake&&fight.fightType!=FightType.None&&
            fight.fightType!=FightType.Win&&fight.fightType!=FightType.Loss&&fight.fightType!=FightType.Escape;
        internal bool Supports(CaptureRetirementMode mode)=>mode==CaptureRetirementMode.RemoveOriginal?Live&&OrdinaryWindow:Live;
        internal bool OwnerHasUnlocked(string dictionaryEntry)
        {
            try{var profile=Singleton<GameRuntimeData>.Instance;return profile!=null&&!profile.IsLocked(dictionaryEntry.Replace("*","").Trim());}
            catch(Exception){return false;}
        }
        internal JObject ReadOriginalForm()=>ReadForm(enemy.dataConfig.data,definition,variant,original.InstanceId);
        internal static JObject ReadForm(IDictionary<string,string> row,string definition,string variant,string unit)
        {
            string Field(string key)=>row.TryGetValue(key,out var value)?value??"":"";
            int Number(string key)=>int.TryParse(Field(key),System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out var value)?value:0;
            int split=definition.IndexOf('_');
            var source=definition.StartsWith("enemy_",StringComparison.Ordinal)||split<=0?"BaseGame":definition.Substring(0,split);
            var cards=Field("CardList").Split(new[]{','},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).Where(x=>x.Length!=0).Distinct(StringComparer.Ordinal);
            return new JObject{["source"]=source,["definition"]=definition,["variant"]=variant,["unit"]=unit,["name"]=Field("Name"),
                ["description"]=string.Join("\n",new[]{Field("Description1"),Field("Description2")}.Where(s=>s.Length!=0)),["animation"]=Field("Animation").TrimEnd('/'),
                ["hp"]=Number("Hp"),["attack"]=Number("Attack"),["defense"]=Number("Defend"),["rarity"]=Number("Rarity"),["cards"]=new JArray(cards)};
        }
        internal static bool ArtworkReady(string dictionary,string form,Func<string,bool> hasSprites)=>
            !string.IsNullOrWhiteSpace(dictionary)&&!string.IsNullOrWhiteSpace(form)&&
            hasSprites(dictionary.TrimEnd('/')+"/Dict")&&hasSprites(form.TrimEnd('/')+"/Idle");
        internal bool HasOriginalArtwork(string? dictionaryEntry)
        {
            if(enemy==null||enemy.dataConfig?.data==null||!enemy.dataConfig.data.TryGetValue("Animation",out var path)||string.IsNullOrWhiteSpace(path))return false;
            path=path.TrimEnd('/');
            string dictionary=path;
            if(!string.IsNullOrEmpty(dictionaryEntry)&&dictionaryEntry!=definition)
            {
                var primary=GameConfigManager.Instance?.GetOne(DataType.Enemy,dictionaryEntry);
                if(primary==null||!primary.TryGetValue("Animation",out dictionary)||string.IsNullOrWhiteSpace(dictionary))return false;
            }
            string key=dictionary+"|"+path;
            if(artPath==key&&(artReady||DateTime.UtcNow.Ticks<retryArt))return artReady;
            artPath=key;artReady=false;retryArt=DateTime.UtcNow.AddSeconds(2).Ticks;
            try{artReady=ArtworkReady(dictionary,path,folder=>ResourceLoader.LoadAll<UnityEngine.Sprite>(folder)?.Length>0);}
            catch(Exception){artReady=false;}
            return artReady;
        }
        internal bool OrdinaryWindow=>status!=null&&SameForm&&!status.isResurrecting&&status.CurHp>0&&
            (!status.dynamicVariables.TryGetValue("liveCount",out float lives)||lives<=0)&&
            (status.GetBuff("buff_rebirth")?.buffConfig?.Level??0)<30;
        internal bool Matches(CombatUnitRef unit)=>original.Battle.Equals(unit.Battle)&&original.InstanceId==unit.InstanceId&&original.Generation==unit.Generation;
        internal string Variant=>variant;
        internal bool CompletedFor(string capture)=>removal!=null&&removingCapture==capture;
        internal CombatUnitRef Unit=>original;
        private static string ReadVariant(Enemy enemy,string definition)=>enemy.dataConfig.data.TryGetValue("VariantId",out var value)&&!string.IsNullOrWhiteSpace(value)?value:definition;
        private NativeCaptureTarget(ICombatEffectsApi effects,CombatUnitRef reference,StatusManager status,Enemy enemy,string definition)
        {this.effects=effects;original=reference;this.status=status;this.enemy=enemy;originalFight=FightManager.Instance;this.definition=definition;variant=ReadVariant(enemy,definition);}
        internal static Result<NativeCaptureTarget> Bind(ICombatEffectsApi effects,CombatUnitRef original)
        {
            var snapshot=effects.GetCombatSnapshot(original.Battle);
            if(!snapshot.IsSuccess)return Result<NativeCaptureTarget>.Failure(snapshot.Error);
            var actual=snapshot.Value.Units.SingleOrDefault(u=>u.InstanceId==original.InstanceId&&u.Unit.Generation==original.Generation);
            var fight=FightManager.Instance;var manager=EnemyManager.Instance;
            if(actual==null||actual.Team!=CombatTeam.Enemies||actual.Dead||actual.CurHp<=0||fight==null||fight.IsFake||manager==null||
                !fight.statuses.TryGetValue(original.InstanceId,out var target)||target==null||target.fatherObject is not Enemy enemy||!manager.enemyList.Contains(enemy)||
                enemy.dataConfig?.data==null||!enemy.dataConfig.data.TryGetValue("Id",out var id)||string.IsNullOrWhiteSpace(id))
                return Result<NativeCaptureTarget>.Failure(CoreErrorCode.SourceUnavailable,"The original active enemy generation is unavailable.");
            return Result<NativeCaptureTarget>.Success(new NativeCaptureTarget(effects,original,target,enemy,id));
        }
        internal Result<NativeCaptureRemoval> RemoveAfterConfirmation(bool authoritative)=>RemoveForCapture(authoritative,"native-baseline/"+original.InstanceId);
        internal Result<NativeCaptureRemoval> RemoveForCapture(bool authoritative,string capture)
            =>RemoveForCapture(authoritative,capture,CaptureRetirementMode.RemoveOriginal,Array.Empty<string>());
        internal Result<NativeCaptureRemoval> RemoveForCapture(bool authoritative,string capture,CaptureRetirementMode mode,string[] successors)
        {
            if(string.IsNullOrEmpty(capture)||removingCapture!=null&&removingCapture!=capture)return Result<NativeCaptureRemoval>.Failure(CoreErrorCode.Conflict,"Another capture owns the retirement of this target generation.");
            if(removal!=null)return Result<NativeCaptureRemoval>.Success(removal);
            if(started)return Result<NativeCaptureRemoval>.Failure(CoreErrorCode.NeedsReconciliation,"A partial native capture removal requires observation.");
            if(NetworkServer.active!=authoritative)return Result<NativeCaptureRemoval>.Failure(CoreErrorCode.NotAuthorized,"The captured enemy's authority or replica role has changed.");
            if(authoritative&&!CanRetire(mode))return Result<NativeCaptureRemoval>.Failure(CoreErrorCode.Conflict,"The original enemy is outside its capture window.");
            var valid=Bind(effects,original);if(!valid.IsSuccess)return Result<NativeCaptureRemoval>.Failure(valid.Error);
            var fight=FightManager.Instance;var manager=EnemyManager.Instance;var view=UIManager.Instance.GetUI<FightUI>("FightUI");
            if(!ReferenceEquals(valid.Value.status,status)||!ReferenceEquals(valid.Value.enemy,enemy)||!SameBody||
                mode!=CaptureRetirementMode.Captured&&(valid.Value.definition!=definition||valid.Value.variant!=variant)||view==null||
                manager.enemyList.Count!=EnemyManager.enemyCount)return Result<NativeCaptureRemoval>.Failure(CoreErrorCode.Conflict,"The original battle or enemy accounting changed.");
            removingCapture=capture;started=true;
            try
            {
                string id=original.InstanceId;
                if(authoritative&&mode is CaptureRetirementMode.AdaptedNativeDeath or CaptureRetirementMode.GuardedNativeDeath)
                {
                    using var death=NativeCaptureTerminal.Open(fight,manager,view,status,mode,successors,capture);
                    status.CurHp=0;
                    if(manager.enemyList.Contains(enemy))status.CheckDead(true);
                    if(manager.enemyList.Contains(enemy)){status.state=IStatusManager.State.Dead;if(manager.enemyList.Contains(enemy))status.EnemyDead(0);}
                    if(!manager.enemyList.Contains(enemy))
                    {
                        if(manager.enemyList.Count!=EnemyManager.enemyCount)throw new InvalidOperationException("原敌死亡后单位账目尚未一致。");
                        removal=new NativeCaptureRemoval(id,definition,death.Wave,death.Victory);
                        return Result<NativeCaptureRemoval>.Success(removal);
                    }
                    // An active body that remained in the authoritative roster needs a separate reconciliation.
                    throw new InvalidOperationException("原生死亡结算后原敌仍在队列，保留原单核对。");
                }
                // Capture has its own exit. Never lower HP or run Dead/EnemyDead, which can kill
                // other actors, advance the captured boss to its next form or award kill benefits.
                if(!manager.enemyList.Remove(enemy))throw new InvalidOperationException("The reserved enemy already left the encounter.");
                EnemyManager.enemyCount--;
                fight.statuses.Remove(id);fight.statusData.Remove(id);fight.ActionQueue.RemoveAll(item=>item!=null&&item.InstanceId==id);
                view.StatusList.RemoveAll(entry=>ReferenceEquals(entry,status));
                var map=TempDataManager.Instance?.RoleStatusMap;if(map!=null)foreach(var units in map.Values)units?.RemoveAll(item=>item==id);
                enemy.dataConfig?.scriptExecutor?.Clear();EventCenter.Instance.Clear(status);enemy.enabled=false;enemy.gameObject.SetActive(false);UnityEngine.Object.Destroy(enemy.gameObject);
                bool wave=false,win=false;
                if(authoritative&&EnemyManager.enemyCount==0){wave=manager.TrySpawnNextWheelEnemy();if(!wave){view.CanWin();win=true;}}
                removal=new NativeCaptureRemoval(id,definition,wave,win);return Result<NativeCaptureRemoval>.Success(removal);
            }
            catch(Exception ex){return Result<NativeCaptureRemoval>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
        }
    }
}
