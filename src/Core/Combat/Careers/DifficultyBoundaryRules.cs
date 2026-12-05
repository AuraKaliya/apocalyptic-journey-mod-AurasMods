using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Combat.Difficulties;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using HarmonyLib;
using Newtonsoft.Json;
using Aura.Foundation.Storage;
using Data.Save;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class BoundarySource
    {
        internal BoundaryDifficulty Spec=null!;
        internal string Provider="",Digest="";
        internal long Revision;
        internal readonly HashSet<SessionAccess> Owners=new();
    }
    private readonly Dictionary<(string Provider,string Name),BoundarySource> boundaries=new();
    private readonly HashSet<string> pendingBoundaryEnds=new(StringComparer.Ordinal);
    private sealed partial class Difficulties
    {
        public Result<Revision> RegisterBoundary(BoundaryDifficulty declaration)=>service.SetBoundary(owner,declaration,null);
        public Result<Revision> UpdateBoundary(BoundaryDifficulty declaration,Revision expected)=>service.SetBoundary(owner,declaration,expected);
        public Result<Unit> WithdrawBoundary(string localId,Revision expected)
        {
            var check=owner.CheckControl();if(!check.IsSuccess)return check;
            var key=(owner.Provider.Value,localId);
            if(!service.boundaries.TryGetValue(key,out var active)||!active.Owners.Contains(owner))return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"此模块未持有该关口声明。");
            if(active.Revision!=expected.Value)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"原声明已换版。");
            service.DropBoundary(key,owner);return Result<Unit>.Success(Unit.Value);
        }
    }
    private Result<Revision> SetBoundary(SessionAccess owner,BoundaryDifficulty d,Revision? expected)
    {
        var check=owner.CheckControl();if(!check.IsSuccess)return Result<Revision>.Failure(check.Error);
        bool Legacy(string? s)=>s==null||ValidId(s)&&s.StartsWith(owner.Provider.Value,StringComparison.Ordinal);
        if(d==null||!ValidId(d.LocalId)||!ValidId(d.Version)||!ValidId(d.NativeDifficulty)||!ValidId(d.CardTag)||
            d.EveryLevels<1||d.EveryLevels>10000||d.Cards<1||d.Cards>32||d.EnemyHealthPercent<1||d.EnemyHealthPercent>1000||
            !Legacy(d.LegacyCompleted)||!Legacy(d.LegacyCombatStacks))return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"无效的关口、卡牌标签或生命比例。");
        var key=(owner.Provider.Value,d.LocalId);boundaries.TryGetValue(key,out var old);string digest=RankHash(key.Item1,JsonConvert.SerializeObject(d));
        if(expected.HasValue&&(old==null||!old.Owners.Contains(owner)||old.Revision!=expected.Value.Value))return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"原声明已变更。");
        if(old!=null&&old.Digest!=digest&&!expected.HasValue)return Result<Revision>.Failure(CoreErrorCode.Conflict,"存在不同的关口声明。");
        if(old==null||old.Digest!=digest)
        {
            var current=new BoundarySource{Spec=d,Provider=key.Item1,Digest=digest,Revision=++hardVersion};
            if(old!=null)current.Owners.UnionWith(old.Owners);boundaries[key]=old=current;
        }
        if(old.Owners.Add(owner))owner.OnClose(()=>DropBoundary(key,owner));
        return Result<Revision>.Success(new Revision(old.Revision));
    }
    private void DropBoundary((string Provider,string Name) key,SessionAccess owner)
    {if(boundaries.TryGetValue(key,out var rule)&&rule.Owners.Remove(owner)&&rule.Owners.Count==0)boundaries.Remove(key);}

    private void AttachBoundaryDifficulties(Harmony hooks)
    {
        hooks.Patch(AccessTools.Method(typeof(EnemyManager),nameof(EnemyManager.AddEnemy)),postfix:new HarmonyMethod(typeof(CareerRuleService),nameof(BoundaryEnemyArrived)));
        network.Ticked+=TickBoundary;
        scopes.Changed+=AttachBoundaryBattle;
        scopes.NativeBattleEnded+=BoundaryEnded;
    }
    private void CloseBoundaryDifficulties(){network.Ticked-=TickBoundary;scopes.Changed-=AttachBoundaryBattle;scopes.NativeBattleEnded-=BoundaryEnded;boundaries.Clear();boundaryEncounters.Clear();unsignedBoundaryResults.Clear();}
    private void AttachBoundaryBattle(ScopeChange change)
    {
        if(change.Kind==ScopeChangeKind.Opened&&change.Scope.Kind==ScopeKind.Battle&&FightManager.Instance is FightManager fight&&
            boundaryEncounters.TryGetValue(fight,out var s)&&ReferenceEquals(s.Epoch,fight.TempVarsMap))s.Scope=change.Scope;
    }
    private void BoundaryEnded(ScopeRef scope)
    {
        var save=Data.Save.GameSaveManager.GetNowSave();if(save==null||!IsFieldAuthority)return;
        foreach(var s in boundaryEncounters.Values.Where(s=>s.Scope.Equals(scope)))
            foreach(var o in s.Orders.Values.Where(o=>o.Choice==1&&!o.Ended&&o.Stage=="Complete"))
            {
                try
                {
                    pendingBoundaryEnds.Add(o.Key);
                    string path=BoundaryEndPath(o);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    AtomicFileStore.Write(path,AtomicFileStore.Utf8(BoundaryEndStamp(o)));RestoreBoundaryEnd(save,o);
                }
                catch(Exception error){BoundaryIssue(o.Key,error);}
            }
    }
    private string BoundaryEndPath(BoundaryOrder o)=>AtomicFileStore.Resolve(cards.RecordDataRoot,"hard/be/"+RankHash(o.Save,o.Host).Substring(0,14)+"/"+o.Key.Substring(0,27)+".end");
    private static string BoundaryEndStamp(BoundaryOrder o)=>RankHash(o.Save,o.Host,o.Key,o.Encounter,o.Signature);
    private void RestoreBoundaryEnd(SaveInfo save,BoundaryOrder o)
    {
        if(o.Choice!=1||o.Ended)return;
        if(!pendingBoundaryEnds.Contains(o.Key))
        {
            byte[] bytes;try{bytes=File.ReadAllBytes(BoundaryEndPath(o));}catch(FileNotFoundException){return;}catch(DirectoryNotFoundException){return;}
            if(AtomicFileStore.ReadUtf8(bytes)!=BoundaryEndStamp(o))throw new IOException("原关口的物理终态对应到另一作业。");
        }
        o.Ended=true;
        try{WriteBoundary(save,o);pendingBoundaryEnds.Remove(o.Key);}
        catch{o.Ended=false;throw;}
    }
    private static void BoundaryEnemyArrived(EnemyManager __instance,string __result)
    {
        var service=CareerScriptBridge.Current;var fight=FightManager.Instance;
        if(service==null||fight==null||fight.IsFake||!fight.isServer||!service.IsFieldAuthority||!ReferenceEquals(fight.enemyManager,__instance)||
            string.IsNullOrEmpty(__result)||!fight.statuses.TryGetValue(__result,out var status)||status.fatherObject is not Enemy enemy||
            !ReferenceEquals(enemy.Status,status)||!__instance.enemyList.Contains(enemy)||!service.IsLocalBuffOwner(status)||!Living(fight,status))return;
        service.ObserveBoundaryEnemy(fight,enemy,status);
    }
}
