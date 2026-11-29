using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public enum ExternalChoiceAuthority { ObservedPlayer, OfflinePolicy }

/// <summary>An offered player choice, not permission for the battle controller to operate native UI.</summary>
public sealed class NativeAdventureChoice
{
    internal NativeAdventureChoice(BattleSnapshot snapshot,StateEntity option)
    { Id=option.Id;Operation=option.Fields["operation"].AsText();Subject=option.Fields["subject"].AsReference();Target=option.Fields["target"].AsReference();Stamp=snapshot.Execution;Fingerprint=SnapshotCodec.SemanticFingerprint(snapshot); }
    public long Id{get;}
    public string Operation{get;}
    public long Subject{get;}
    public long Target{get;}
    public ExecutionStamp Stamp{get;}
    public string Fingerprint{get;}
}

public static class NativeAdventureContract
{
    public const string Option="aura:adventure-option/v1",Receipt="aura:external-choice-receipt/v1";
    public const string Stage="adventure/stage",Options="adventure/options",Admitted="adventure/admitted";
    public static IReadOnlyList<string> Operations{get;}=Array.AsReadOnly(new[]{"map-place","map-remove","map-next","map-load","map-exit","reward-money","reward-card","reward-bless","reward-close","reward-take-card","reward-skip-card","reward-take-relic","reward-take-bless","shop-buy","shop-refresh","sell-card","close-panel","destiny-buy","enchant-apply","equip-card","unequip-card","equip-relic","unequip-relic","event-choose","event-exit","eat-food","bank-deposit-money","bank-withdraw-money","bank-deposit-card","bank-withdraw-card","bank-deposit-relic","bank-withdraw-relic"});
    public static IReadOnlyList<NativeAdventureChoice> Choices(BattleSnapshot snapshot)
    {
        if(snapshot.Boundary!=DecisionBoundary.AdventureChoice)return Array.Empty<NativeAdventureChoice>();
        var role=snapshot.Entities.Single(e=>e.Kind==EntityKind.Adventure);var rows=snapshot.Entities.ToDictionary(e=>e.Id);
        return role.Fields[Options].AsReferences().Where(id=>!rows[id].Fields["consumed"].AsBoolean()).Select(id=>new NativeAdventureChoice(snapshot,rows[id])).ToArray();
    }
    internal static long Accept(SnapshotBuilder state,NativeAdventureChoice choice,ExternalChoiceAuthority authority)
    {
        if(!Enum.IsDefined(typeof(ExternalChoiceAuthority),authority))throw new ArgumentOutOfRangeException(nameof(authority));
        var snapshot=state.Build();if(snapshot.Boundary!=DecisionBoundary.AdventureChoice||!choice.Stamp.Matches(snapshot.Execution)||choice.Fingerprint!=SnapshotCodec.SemanticFingerprint(snapshot))throw new InvalidOperationException("The external choice belongs to an older world.");
        var role=state.Entities.Values.Single(e=>e.Kind==EntityKind.Adventure);if(!role.Fields[Options].AsReferences().Contains(choice.Id))throw new InvalidOperationException("The option was not offered by this world.");
        var option=state.Entities[choice.Id];if(option.Definition!=Option||option.Fields["consumed"].AsBoolean()||option.Fields["operation"].AsText()!=choice.Operation||option.Fields["subject"].AsReference()!=choice.Subject||option.Fields["target"].AsReference()!=choice.Target)throw new InvalidOperationException("The external choice changed.");
        var id=CilHeap.Next(state);state.Entities[id]=new StateEntity(id,EntityKind.PendingEffect,Receipt,role.Id,StateLifetime.Adventure,new Dictionary<string,StateValue>{["option"]=StateValue.Reference(choice.Id),["authority"]=StateValue.Symbol(authority.ToString()),["revision"]=StateValue.Int64(snapshot.Execution.Revision),["before"]=StateValue.Text(choice.Fingerprint),["applied"]=StateValue.Boolean(false)});
        var receipts=role.Fields.TryGetValue("adventure/receipts",out var list)?list.AsReferences():Array.Empty<long>();state.Entities[role.Id]=role.WithField("adventure/receipts",StateValue.References(receipts.Concat(new[]{id})));return id;
    }
    internal static DecisionBoundary Boundary(SnapshotBuilder state)
    {
        var role=state.Entities.Values.Single(e=>e.Kind==EntityKind.Adventure);
        if(NativeCoroutineState.Choices(state).Count!=0)return DecisionBoundary.Selection;
        if(state.Frames.Count!=0||NativeCoroutineState.HasBlockingWork(state))return DecisionBoundary.PostAction;
        if(role.Fields.ContainsKey("adventure/terminal"))return DecisionBoundary.AdventureTerminal;
        if(role.Fields.TryGetValue("adventure/entropyRequest",out var request)&&request.AsReference()!=0)return DecisionBoundary.ExternalRandom;
        if(role.Fields[Stage].AsText()=="battle")return NativeBattleBoundary.Read(state);
        return role.Fields[Options].AsReferences().Count>0?DecisionBoundary.AdventureChoice:DecisionBoundary.AdventureTransition;
    }
}
