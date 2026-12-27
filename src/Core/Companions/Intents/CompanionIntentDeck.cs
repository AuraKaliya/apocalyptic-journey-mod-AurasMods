using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class IntentDeck
    {
        internal readonly Dictionary<string,IntentCard> ById=new(StringComparer.Ordinal);
        internal readonly Dictionary<ObjectCard,IntentCard> Physical=new();
        internal readonly Dictionary<string,int> Ready=new(StringComparer.Ordinal);
        internal readonly HashSet<string> Used=new(StringComparer.Ordinal);
        internal readonly HashSet<string> Claimed=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,bool> Executed=new(StringComparer.Ordinal);
        internal CompanionIntentProfile Profile=null!;
        internal string Unit="",Token="",Topology="",ConfirmedKey="",AwaitingKey="";
        internal ObjectAction Deck=null!;
        internal int Turn,Magic,Maximum,PreparedCharges,PreparedPercent,Threat,PreviewThreat,Decay=4;
        internal long CatalogVersion;
        internal PassiveRule? Passive;
        internal PassiveState School=new();
        internal List<DelayedIntentHealing> Later=new();
    }
    private sealed class IntentCard
    {
        internal DeclaredIntent Definition=null!;
        internal ObjectCard Physical=null!;
        internal string DonorSource="",AdapterSource="";
    }
    private sealed class DelayedIntentHealing
    {internal string Actor="",Target="",TargetStamp="",Source="";internal int Value,Step,TargetIndex;internal FrozenIntent Plan=null!;internal CompanionActionFact Fact=null!;}
    private readonly Dictionary<Partner,IntentDeck> plannerDecks=new();
    private readonly ConditionalWeakTable<DataConfig,IntentCard> plannerCards=new();
    private static readonly string[] IntentScripts={"InitScript","TargetScript","UseScript"};

    internal bool InstallIntentDeck(Partner unit,bool replacement=false)
    {
        if(Battle is not ScopeRef scope||unit==null||unit.FightAction==null||!actors.TryGetValue((scope,unit.InstanceId),out var actor)||
            !ReferenceEquals(actor.Model,unit)||!actor.Data.CapturedForm||actor.Data.Retired||actor.Data.Individual.Length==0)return false;
        if(plannerDecks.TryGetValue(unit,out var current)&&ReferenceEquals(current.Deck,unit.FightAction)&&!replacement&&
            (scopes.IsAuthority||actor.Data.IntentDeckSource.Length==0||current.Topology==actor.Data.IntentDeckSource))return true;
        var rules=DeploymentIntentProfile(actor);
        if(!rules.IsSuccess)return false;
        var profile=rules.Value;
        var deck=new IntentDeck{Unit=unit.InstanceId,Token=actor.Data.Token,Profile=profile,Deck=unit.FightAction,CatalogVersion=intentCatalogRevision,
            Maximum=Math.Max(0,actor.Data.IntentEnergy),Magic=actor.Data.IntentRemaining<0?Math.Max(0,actor.Data.IntentEnergy):
                Math.Min(Math.Max(0,actor.Data.IntentEnergy),actor.Data.IntentRemaining)};
        if(actor.Data.School is TrainingOffer study)
        {
            deck.Passive=current?.School.Term==PassiveTerm(study)?current.Passive:DeployedPassive(actor);
            if(deck.Passive==null){Diag.For(log, "companion.training-source-unavailable")?.Write(("original", actor.Data.Token), ("passive", study.Passive));return false;}
            deck.School.Term=PassiveTerm(study);
        }
        var choices=profile.PveAttack.Concat(profile.PveDefense).Concat(profile.FallbackAttack).Concat(profile.FallbackDefense)
            .Concat(actor.Data.TrainedActions).Concat(new[]{"system.wait"}).Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal);
        var roots=new List<string>{profile.Source.Sha256};
        foreach(var id in choices)
        {
            var definition=FindDeclaredAction(profile,id);if(definition==null||definition.Reserved)continue;
            try
            {
                var entry=MakeIntentCard(unit,definition);
                deck.ById.Add(id,entry);deck.Physical.Add(entry.Physical,entry);roots.Add(Hash(id,definition.Origin.Id,
                    definition.Origin.Definition.Source.Sha256,entry.DonorSource,entry.AdapterSource));
            }
            catch(Exception e){Diag.For(log, "companion.intent-source-unavailable")?.Write(("unit", unit.InstanceId), ("intent", id), ("reason", e.GetBaseException()));}
        }
        if(deck.ById.Count==0)Diag.For(log, "companion.intent-absent")?.Write(("unit", unit.InstanceId), ("profile", profile.Id));
        string topology=Hash(roots.ToArray());
        if(!scopes.IsAuthority&&actor.Data.IntentDeckSource.Length!=0&&actor.Data.IntentDeckSource!=topology)
        {Diag.For(log, "companion.intent-deck-unavailable")?.Write(("unit", unit.InstanceId), ("reason", "OriginalPublishedDeck"));return false;}
        deck.Topology=topology;
        if(scopes.IsAuthority){actor.Data.IntentDeckSource=topology;dirty=true;}
        // The full deck is installed only after every bound physical entry is ready.
        unit.FightAction=new ObjectAction(unit);deck.Deck=unit.FightAction;
        if(current!=null&&current.Token==deck.Token)
        {
            if(deck.School.Term==current.School.Term)deck.School=current.School.Copy();
            deck.Turn=current.Turn;deck.Magic=Math.Min(deck.Maximum,current.Magic);deck.Threat=current.Threat;
            deck.PreviewThreat=current.PreviewThreat;deck.Decay=current.Decay;deck.ConfirmedKey=current.ConfirmedKey;deck.AwaitingKey=current.AwaitingKey;
            deck.PreparedCharges=current.PreparedCharges;deck.PreparedPercent=current.PreparedPercent;deck.Later=current.Later;
            foreach(var row in current.Ready)deck.Ready[row.Key]=row.Value;
            foreach(var row in current.Executed)deck.Executed[row.Key]=row.Value;
        }
        plannerDecks[unit]=deck;
        foreach(var original in deck.ById.Values)
        {
            plannerCards.Add(original.Physical.dataConfig,original);
            deck.Deck.AddCard(original.Physical);
        }
        return true;
    }
    private string IntentCarryKey(Actor actor)=>actor.Model is Partner p&&plannerDecks.TryGetValue(p,out var deck)?deck.Topology:"";
    private IntentCarryState? CurrentIntentState(Actor actor)
    {
        if(actor.Model is not Partner p||!plannerDecks.TryGetValue(p,out var d))return null;
        if(!scopes.IsAuthority)
        {
            if(d.AwaitingKey.Length!=0)throw new InvalidOperationException("房主尚未确认最近一次原技能的实付及冷却。");
            if(actor.Data.IntentState!=null)return actor.Data.IntentState;
        }
        return new IntentCarryState{Catalog=d.Topology,ConfirmedKey=d.ConfirmedKey,Turn=d.Turn,Magic=d.Magic,Capacity=d.Maximum,Percent=d.PreparedPercent,Preview=d.PreviewThreat,Decay=d.Decay,
            Charges=d.PreparedCharges,Threat=d.Threat,School=d.School.Copy(),Cooldowns=new SortedDictionary<string,int>(d.Ready,StringComparer.Ordinal)};
    }
    private void RestoreIntentState(Actor actor,IntentCarryState? saved,int fallback)
    {
        if(actor.Model is not Partner p||!plannerDecks.TryGetValue(p,out var d))
        {if(saved!=null)throw new InvalidOperationException("精灵的原意图目录缺失。");actor.Data.IntentEnergy=fallback;return;}
        if(saved!=null&&(!saved.Valid()||saved.Catalog!=d.Topology||saved.Capacity!=d.Maximum||saved.Cooldowns.Keys.Any(k=>!d.ById.ContainsKey(k))))
            throw new InvalidOperationException("精灵的原意图表、容量或签发技能不同。");
        actor.Data.IntentRemaining=d.Magic=Math.Max(0,Math.Min(d.Maximum,saved?.Magic??fallback));
        if(saved==null)return;
        if(saved.School!=null&&saved.School.Term==d.School.Term)d.School=saved.School.Copy();
        else if(saved.School!=null&&saved.School.Term.Length>0)throw new InvalidOperationException("被动行动的原声明与换下凭据不同。");
        actor.Data.SetTurn=d.Turn=saved.Turn;d.Threat=saved.Threat;d.PreparedPercent=saved.Percent;d.PreparedCharges=saved.Charges;
        d.PreviewThreat=saved.Preview;d.Decay=saved.Decay;d.ConfirmedKey=saved.ConfirmedKey;
        if(d.AwaitingKey==saved.ConfirmedKey)d.AwaitingKey="";
        d.Ready.Clear();foreach(var v in saved.Cooldowns)d.Ready[v.Key]=v.Value;
        actor.Data.IntentState=saved;
        SetIntentCooldowns(d);
    }
    private static void SetIntentCooldowns(IntentDeck deck)
    {
        foreach(var v in deck.ById.Values)
        {
            deck.Ready.TryGetValue(v.Definition.Id,out int ready);
            v.Physical.nowCD=Math.Max(0,ready-deck.Turn-1);v.Physical.dataConfig.Vars["CurrentCooldown"]=Invariant(v.Physical.nowCD);
        }
    }
    private sealed class IntentCarryState
    {
        public string Catalog="",ConfirmedKey="";
        public int Turn,Magic,Capacity,Percent,Charges,Threat,Preview,Decay=4;
        public SortedDictionary<string,int> Cooldowns=new(StringComparer.Ordinal);
        public PassiveState? School;
        internal bool Valid()=>Digest(Catalog)&&(ConfirmedKey==""||Digest(ConfirmedKey))&&Turn>=0&&Magic>=0&&Magic<=Capacity&&Capacity>=0&&Percent>=0&&Percent<=75&&Charges>=0&&Threat>=0&&Preview>=0&&Preview<=40&&Decay>=1&&Decay<=30&&
            (School==null||School.Valid())&&Cooldowns!=null&&Cooldowns.Count<=256&&Cooldowns.All(e=>IntentName(e.Key)&&e.Value>=0);
    }
    private IntentCard MakeIntentCard(Partner unit,DeclaredIntent intent)
    {
        var game=GameConfigManager.Instance;
        string donor=CarrySource(DataType.EnemyCard,intent.Card),adapter=CarrySource(DataType.EnemyCard,intent.Adapter);
        var data=new DataConfig(intent.Card,DataType.EnemyCard);
        if(!game.DataConfigCache.TryGetValue(intent.Adapter,out var adapterData)||adapterData.isCompiling||data.isCompiling)
            throw new InvalidOperationException("原生意图脚本尚未就绪。");
        var original=adapterData.scriptExecutor.ScriptDict;
        foreach(var key in IntentScripts)
        {
            var method=key.Substring(0,key.Length-"Script".Length);
            if(!adapterData.data.TryGetValue(key,out string code)||
                code.Trim()!="CS.Aura.Core.Companions.CompanionIntentBridge."+method+"(self);"||
                !original.TryGetValue(key,out var action)||action==null)
                throw new InvalidOperationException("原生意图声明与适配脚本不一致 "+intent.Adapter+"/"+key);
            data.scriptExecutor.ScriptDict[key]=action;
        }
        var physical=new ObjectCard{status=(StatusManager)unit.Status};
        physical.Init(data);
        SetNativeIntentFields(physical,intent.Priority,intent.Cooldown);
        return new IntentCard{Definition=intent,Physical=physical,DonorSource=donor,AdapterSource=adapter};
    }
    // ObjectAction.AddCard builds the host queue immediately, before our first plan.
    internal static void SetNativeIntentFields(ObjectCard card,int priority,int cooldown)
    {
        var vars=card.dataConfig.Vars;
        vars["priority"]=Invariant(priority);
        vars["CD"]=Invariant(cooldown);
    }
    internal bool PlannerOwns(Partner unit,ObjectAction deck)=>plannerDecks.TryGetValue(unit,out var loaded)&&ReferenceEquals(loaded.Deck,deck)&&
        Battle is ScopeRef b&&actors.TryGetValue((b,unit.InstanceId),out var a)&&!a.Data.Retired&&a.Data.Token==loaded.Token&&ReferenceEquals(a.Model,unit)&&
        !Redirected(a.Data);
    internal bool AwaitDeclaredPlan(Partner unit,FightManager fight)
    {
        if(unit==null||unit.Status==null||unit.Status.state==IStatusManager.State.Dead||Witch.UI.Window.FightUI.IsReset||
            fight.IsFake||unit.ActionCards==null||unit.ActionCards.Count==0||ActorFor(unit) is not Actor actor||
            !plannerDecks.TryGetValue(unit,out var deck)||!unit.ActionCards.Any(deck.Physical.ContainsKey))return false;
        int batch=BatchOf(fight);return batch>0&&!actor.Data.PlannedIntents.Any(p=>p.Batch==batch&&p.Token==deck.Token&&p.Room==room&&p.Members==roomGeneration);
    }
    private void CloseIntentDecks(ScopeRef scope)
    {
        foreach(var key in intentWitnesses.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())intentWitnesses.Remove(key);
        foreach(var key in pendingIntentConfirmations.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())pendingIntentConfirmations.Remove(key);
        foreach(var key in intentOutcomes.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())intentOutcomes.Remove(key);
        intentReceipts.RemoveWhere(k=>k.Scope.Equals(scope));
        foreach(var key in plannerDecks.Keys.Where(p=>p==null||!actors.TryGetValue((scope,p.InstanceId),out var actor)||ReferenceEquals(actor.Model,p)).ToArray())
            plannerDecks.Remove(key);
    }
}
