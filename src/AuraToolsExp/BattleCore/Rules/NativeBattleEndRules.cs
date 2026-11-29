using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Mandatory dependencies. Creation, cancellation, transport and destruction cannot silently acknowledge work.</summary>
public interface INativeBattleEndEffects
{
    void Emit(string name);
    void ClearStatusListeners(long owner);
    void ClearExecutor(long executor);
    void RemovePartner(long owner);
    void BeginOtherDeathEffect(long owner);
    void AddEnemy(string definitionId);
    void EndCardSelection();
    void CloseDeck();
    void RequestWin();
    void ResetPlayerTurnDone();
    void ScheduleWinContinuation(long work);
    void DestroyRemainingEnemy(long owner);
    void NativeWarning(string code);
    int SettlementScoreBonus();
    void ClearFightEvents();
    void ShowChest();
    void CloseFightUi();
}

/// <summary>Native enemy finalization and battle-win sequence. Battle victory never assigns an adventure-clear label.</summary>
public sealed class NativeBattleEndRules
{
    private readonly SnapshotBuilder state;
    private readonly NativeVitalRules vital;
    private readonly INativeBattleEndEffects effects;
    private readonly long battle, adventure, interaction;
    private int remaining, depth;
    public const string WinWork = "native:WinAfterAnimation";
    public NativeBattleEndRules(SnapshotBuilder state, NativeVitalRules vital, INativeBattleEndEffects effects, int budget = 8192)
    {
        this.state = state ?? throw new ArgumentNullException(nameof(state)); this.vital = vital ?? throw new ArgumentNullException(nameof(vital));
        this.effects = effects ?? throw new ArgumentNullException(nameof(effects)); if (budget <= 0) throw new ArgumentOutOfRangeException(nameof(budget)); remaining = budget;
        battle = state.Entities.Values.Single(x => x.Kind == EntityKind.Battle).Id; adventure = state.Entities.Values.Single(x => x.Kind == EntityKind.Adventure).Id;
        interaction = state.Entities.Values.Single(x => x.Kind == EntityKind.Interaction).Id;
    }
    private Scope Enter() { if (--remaining < 0 || depth >= 128) throw new RuleBudgetExceededException(); depth++; return new Scope(this); }
    private readonly struct Scope : IDisposable
    { private readonly NativeBattleEndRules owner; internal Scope(NativeBattleEndRules owner) { this.owner=owner; } public void Dispose() { owner.depth--; } }
    private StateValue Read(long id, string key) => state.Entities[id].Fields[key];
    private bool Bool(long id, string key) => Read(id,key).AsBoolean();
    private int Int(long id, string key) => Read(id,key).AsInt32();
    private void Write(long id,string key,StateValue value) => state.Entities[id]=state.Entities[id].WithField(key,value);
    private string Id(long owner) => Read(owner,"unit/InstanceId").AsText();
    private bool Authority => Bool(battle,"network/serverActive") || !Bool(battle,"network/clientActive");
    private bool Ui => Bool(battle,"ui/present");
    private bool Fight => Bool(battle,"fight/present");
    private long Local => Read(battle,"localPlayer").AsReference();
    private bool LocalAlive => Local != 0 && !Bool(Local,"unit/destroyed") && !Bool(Local,"status/destroyed");

    public void EnemyDead(long owner)
    {
        using var scope=Enter(); if(Bool(owner,"status/hasDead")) return;
        if(!Authority) { Write(owner,"status/hasDead",StateValue.Boolean(true)); OtherDeath(owner); return; }
        if(!Bool(owner,"status/colliderPresent"))throw new NativeRuleFaultException("Native death requires its status collider.");
        Write(owner,"status/colliderEnabled",StateValue.Boolean(false));
        Write(owner,"status/hasDead",StateValue.Boolean(true));
        if(Bool(owner,"unit/isEnemy"))
        {
            Write(battle,"enemy/count",StateValue.Int32(unchecked(Int(battle,"enemy/count")-1)));
            var roster=Read(battle,"roster/enemies").AsReferences().ToList();roster.Remove(owner);
            Write(battle,"roster/enemies",StateValue.References(roster));
        }
        else if(Bool(owner,"unit/isPartner")) effects.RemovePartner(owner);
        if(LocalAlive) effects.Emit("OnEnemyDead"+Id(Local));
        effects.ClearStatusListeners(owner);
        OtherDeath(owner);
        // Read the count after OnEnemyDead and executor cleanup; those callbacks can change it.
        if(Int(battle,"enemy/count")==0 && !TrySpawnNextWheelEnemy() && Ui) CanWin();
    }
    private void OtherDeath(long owner)
    {
        if(!Bool(owner,"unit/isOtherObj"))return;
        var config=Read(owner,"config").AsReference();
        effects.ClearExecutor(Read(config,"executor").AsReference());
        // The native fade owns a later OnDestroy, including buff contribution cleanup.
        effects.BeginOtherDeathEffect(owner);
    }
    public bool TrySpawnNextWheelEnemy()
    {
        using var scope=Enter();
        if(!Bool(battle,"enemy/wheelEnabled")||Int(battle,"enemy/pendingCount")==0||!Bool(battle,"network/playerIsServer"))return false;
        var count=Int(battle,"enemy/pendingCount");var next=Read(battle,"enemy/pending/0").AsText();
        var fields=state.Entities[battle].Fields.ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal);
        for(var i=1;i<count;i++)fields["enemy/pending/"+(i-1)]=fields["enemy/pending/"+i];
        fields.Remove("enemy/pending/"+(count-1));fields["enemy/pendingCount"]=StateValue.Int32(count-1);
        var entity=state.Entities[battle];state.Entities[battle]=new StateEntity(entity.Id,entity.Kind,entity.Definition,entity.OwnerId,entity.Lifetime,fields);
        effects.AddEnemy(next); // Must finish the real creation/init dependency before returning success.
        return true;
    }
    private void ResetSelection()
    {
        Write(interaction,"ui/SpecialCount",StateValue.Int32(0));Write(interaction,"ui/CanBeforeEnd",StateValue.Boolean(false));
        Write(interaction,"ui/selectConfirmed",StateValue.Boolean(false));
        var entity=state.Entities[interaction];var fields=entity.Fields.ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal);
        fields.Remove("ui/SelectType");fields["ui/SelectType/isNull"]=StateValue.Boolean(true);
        state.Entities[interaction]=new StateEntity(entity.Id,entity.Kind,entity.Definition,entity.OwnerId,entity.Lifetime,fields);
    }
    private void EndInstance()
    {
        if(Bool(interaction,"ui/InIEn"))
        { Write(interaction,"ui/InIEn",StateValue.Boolean(false));effects.EndCardSelection(); }
        ResetSelection();
    }
    public void CanWin()
    {
        using var scope=Enter();EndInstance();effects.CloseDeck();
        foreach(var owner in Read(battle,"roster/enemies").AsReferences().ToArray()) EnemyDead(owner);
        if(!Bool(battle,"ui/isWin"))
        {
            Write(battle,"ui/isWin",StateValue.Boolean(true));
            if(!Fight || Read(battle,"fight/fightType").AsInt64()==8 || Read(battle,"fight/fightType").AsInt64()==7)return;
            effects.RequestWin();effects.CloseDeck();
        }
        ResetSelection();
    }
    /// <summary>Called on actual delivery of the native Win command, not on send. Returns its resumable wait identity.</summary>
    public long ReceiveWin()
    {
        using var scope=Enter();if(!Fight)return 0;
        var previous=Read(battle,"fight/fightType").AsInt64();if(previous==0||previous==7)return 0;
        Write(battle,"fight/fightType",StateValue.Int64(7));
        if(Bool(adventure,"role/isDead")||Int(adventure,"role/san")<=0)
        { Write(adventure,"role/isDead",StateValue.Boolean(false));vital.SetRoleSan(5); }
        if(Bool(battle,"network/playerIsServer"))effects.ResetPlayerTurnDone();
        effects.Emit("PerWin");
        Write(battle,"fight/fightType",StateValue.Int64(0));
        var id=checked(state.Entities.Keys.Max()+1);
        state.Entities[id]=new StateEntity(id,EntityKind.PendingEffect,WinWork,battle,StateLifetime.Continuation,
            new Dictionary<string,StateValue>{{"phase",StateValue.Symbol("waiting")}});
        effects.ScheduleWinContinuation(id);return id;
    }
    /// <summary>Polling a wait is read-only. Accepted work is marked before callbacks so duplicate/reentrant delivery cannot repeat rewards.</summary>
    public bool TryCompleteWin(long work)
    {
        using var scope=Enter();var entry=state.Entities[work];
        if(entry.Definition!=WinWork||entry.OwnerId!=battle)throw new ArgumentException("Wrong win continuation.");
        if(entry.Fields["phase"].AsText()!="waiting")return false;
        if(Ui&&Bool(battle,"ui/NowAnimation"))return false;
        Write(work,"phase",StateValue.Symbol("running"));
        try
        {
            WinLogic();
            if(Fight&&Ui)ResetStates();
            Write(work,"phase",StateValue.Symbol("complete"));return true;
        }
        catch { Write(work,"phase",StateValue.Symbol("faulted"));throw; }
    }
    private void WinLogic()
    {
        foreach(var key in state.Entities[adventure].Fields.Keys.Where(x=>x.StartsWith("skillTime/",StringComparison.Ordinal)).ToArray())Write(adventure,key,StateValue.Int32(0));
        if(Fight)
        {
            try
            {
                foreach(var owner in Read(battle,"roster/enemies").AsReferences().ToArray())
                {
                    if(owner==0||Bool(owner,"unit/destroyed"))throw new NativeRuleFaultException("Invalid enemy during WinLogic destruction.");
                    effects.DestroyRemainingEnemy(owner);
                }
            }
            catch(NativeRuleFaultException) { effects.NativeWarning("win-enemy-destruction"); }
            // Unknown dependencies and budget exhaustion are not native faults and must escape.
        }
        if(Local!=0&&!Bool(Local,"unit/destroyed")&&Fight)
        {
            var level=Read(battle,"fight/level").AsText();effects.Emit("Win"+(level=="level_10046"||level=="level_10051"?"level_*0":level));
            if(!Bool(Local,"status/destroyed"))effects.Emit("Win"+Id(Local));
        }
    }
    private void ResetStates()
    {
        ResetRoleCards(false);
        Write(battle,"win/rewardMultiplier",Read(battle,"enemy/settlementMultiplier"));
        effects.Emit("Win");
        Write(adventure,"role/sumFeat",StateValue.Int32(unchecked(Int(adventure,"role/sumFeat")+150*Int(battle,"win/rewardMultiplier"))));
        var bonus=effects.SettlementScoreBonus();
        Write(adventure,"role/sumFeat",StateValue.Int32(unchecked(Int(adventure,"role/sumFeat")+bonus)));
        effects.ClearFightEvents();ResetRoleCards(true);
        if(!Fight)return;
        Write(battle,"actionOrder",StateValue.References(Array.Empty<long>()));
        var level=Read(battle,"fight/level").AsText();
        if(level!="level_*0"&&level!="level_10046"&&level!="level_10048"&&level!="level_10051") { EndInstance();effects.ShowChest(); }
        else { effects.CloseFightUi();Write(adventure,"role/InHighTide",StateValue.Boolean(true)); }
        foreach(var config in Read(battle,"blessingRuntimeConfigs").AsReferences())
        {
            var executor=Read(config,"executor").AsReference();if(executor!=0)effects.ClearExecutor(executor);
        }
    }
    public void ResetRoleCards(bool clearExecutors)
    {
        using var scope=Enter();
        foreach(var kind in new[]{CardZoneKind.PermanentDeck,CardZoneKind.Reserve})
            foreach(var card in state.Zones.Single(x=>x.Kind==kind).Cards)ResetCard(card,clearExecutors);
        foreach(var card in Read(adventure,"role/enchantmentOrder").AsReferences())if(card!=0)ResetCard(card,clearExecutors);
    }
    private void ResetCard(long card,bool clearExecutor)
    {
        using var scope=Enter();
        foreach(var key in new[]{"ThisCount","ExCost","OnceExCost"})Write(card,"vars/"+key,StateValue.Text("0"));
        Write(card,"vars/SpecialTag",StateValue.Text(""));
        for(var i=1;i<=4;i++)Write(card,"vars/DesVal"+i,StateValue.Text(""));
        if(!clearExecutor)return;
        var executor=Read(card,"executor").AsReference();if(executor==0)return;
        effects.ClearExecutor(executor);
        foreach(var key in new[]{"status","Self","Target"})Write(executor,key,StateValue.Reference(0));
        var list=NativeStatusLists.ObjectList(state,executor);if(list!=0)NativeStatusLists.Clear(state,list);
    }
}
