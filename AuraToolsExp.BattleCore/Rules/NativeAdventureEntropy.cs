using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public static class NativeAdventureEntropy
{
    public const string Definition="aura:adventure-entropy/v1";
    public static long Request(SnapshotBuilder state,string purpose,int count)
    {
        if(count<0||count>65536)throw new ArgumentOutOfRangeException(nameof(count));var role=state.Entities.Values.Single(e=>e.Kind==EntityKind.Adventure);
        if(role.Fields.TryGetValue("adventure/entropyRequest",out var old)&&old.AsReference()!=0)throw new InvalidOperationException("An entropy request is already pending.");
        var id=CilHeap.Next(state);state.Entities[id]=new StateEntity(id,EntityKind.PendingEffect,Definition,role.Id,StateLifetime.Continuation,new Dictionary<string,StateValue>{["purpose"]=StateValue.Text(purpose),["count"]=StateValue.Int32(count),["provided"]=StateValue.Boolean(false),["consumed"]=StateValue.Int32(0)});state.Entities[role.Id]=role.WithField("adventure/entropyRequest",StateValue.Reference(id));return id;
    }
    public static BattleSnapshot Provide(BattleSnapshot snapshot,long request,ExecutionStamp stamp,IEnumerable<Guid> samples,string provenance)
    {
        if(!snapshot.Execution.Matches(stamp)||snapshot.Boundary!=DecisionBoundary.ExternalRandom)throw new InvalidOperationException("Entropy input belongs to a different boundary.");
        if(provenance!="observed-native-guid"&&provenance!="offline-independent-guid")throw new ArgumentException("Entropy needs an explicit sampling source.");
        var state=snapshot.Fork();var role=state.Entities.Values.Single(e=>e.Kind==EntityKind.Adventure);if(role.Fields["adventure/entropyRequest"].AsReference()!=request)throw new InvalidOperationException("Entropy request changed.");var row=state.Entities[request];var values=samples.ToArray();if(row.Definition!=Definition||row.Fields["purpose"].AsText()=="FightUI.SystemRandomSeed"||row.Fields["provided"].AsBoolean()||values.Length!=row.Fields["count"].AsInt32())throw new ArgumentException("Entropy shape or ownership differs.");
        for(var i=0;i<values.Length;i++)row=row.WithField("guid/"+i,StateValue.Text(values[i].ToString("N")));state.Entities[request]=row.WithField("provided",StateValue.Boolean(true)).WithField("provenance",StateValue.Symbol(provenance));state.Entities[role.Id]=role.WithField("adventure/entropyReady",StateValue.Reference(request)).WithField("adventure/entropyRequest",StateValue.Reference(0));state.Execution=new ExecutionStamp(stamp.RunId,stamp.BattleId,stamp.ControlSessionId,checked(stamp.Revision+1));state.Boundary=DecisionBoundary.AdventureTransition;return state.Build();
    }
    internal static Guid Next(SnapshotBuilder state,long request)
    {var row=state.Entities[request];if(!row.Fields["provided"].AsBoolean())throw new InvalidOperationException("Native GUID entropy is unavailable.");var index=row.Fields["consumed"].AsInt32();var value=Guid.ParseExact(row.Fields["guid/"+index].AsText(),"N");state.Entities[request]=row.WithField("consumed",StateValue.Int32(checked(index+1)));return value;}
    public static BattleSnapshot ProvideSeed(BattleSnapshot snapshot,long request,ExecutionStamp stamp,int seed,string provenance)
    {
        if(provenance!="observed-native-random-seed"&&provenance!="offline-independent-random-seed")throw new ArgumentException("Seed provenance is required.");
        return ProvideSystemInitialization(snapshot, request, stamp, "seed", StateValue.Int32(seed), provenance);
    }
    public static BattleSnapshot ProvideInitialSystemRandom(BattleSnapshot snapshot, long request, ExecutionStamp stamp, IReadOnlyList<int> values)
    {
        NativeCapturedRandom.ValidateInitialSystem(values);
        var encoded = string.Join(",", values.Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return ProvideSystemInitialization(snapshot, request, stamp, "constructorState", StateValue.Text(encoded), "observed-native-random-constructor");
    }
    private static BattleSnapshot ProvideSystemInitialization(BattleSnapshot snapshot, long request, ExecutionStamp stamp, string field, StateValue value, string provenance)
    {
        if(!snapshot.Execution.Matches(stamp)||snapshot.Boundary!=DecisionBoundary.ExternalRandom)throw new InvalidOperationException("System.Random initialization belongs to a different boundary.");
        var state=snapshot.Fork();var role=state.Entities.Values.Single(e=>e.Kind==EntityKind.Adventure);var row=state.Entities[request];
        if(role.Fields["adventure/entropyRequest"].AsReference()!=request||row.Definition!=Definition||row.Fields["purpose"].AsText()!="FightUI.SystemRandomSeed"||row.Fields["provided"].AsBoolean())throw new InvalidOperationException("The seed request changed.");
        state.Entities[request]=row.WithField("provided",StateValue.Boolean(true)).WithField(field,value).WithField("provenance",StateValue.Symbol(provenance));
        state.Entities[role.Id]=role.WithField("adventure/entropyReady",StateValue.Reference(request)).WithField("adventure/entropyRequest",StateValue.Reference(0));
        state.Execution=new ExecutionStamp(stamp.RunId,stamp.BattleId,stamp.ControlSessionId,checked(stamp.Revision+1));state.Boundary=DecisionBoundary.AdventureTransition;return state.Build();
    }
}
