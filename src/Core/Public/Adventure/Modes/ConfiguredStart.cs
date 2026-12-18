using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Api.Adventure.Modes;

/// <summary>Frozen equipment resolver. Core calls it with the real role after native opening grants.</summary>
public sealed class ConfiguredOpening
{
    public long Revision {get;}
    public Func<string,OrdinaryStartChoice> ForCareer {get;}
    public ConfiguredOpening(long revision,Func<string,OrdinaryStartChoice> forCareer)
    {Revision=revision;ForCareer=forCareer??throw new ArgumentNullException(nameof(forCareer));}
}
/// <summary>Optional extension to the game's career and partner selectors.</summary>
public interface IStartSelectionApi
{
    Result<IDisposable> RegisterRandomOption(Func<ScopeRef,bool> enabled);
}
public interface IConfiguredStartApi
{
    Result<IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>>> ReadCatalog(bool descriptions=true);
    /// <summary>Ordered fixed cards before attribute bonuses, independent of any running player's deck.</summary>
    Result<IReadOnlyList<string>> ReadBaseDeck();
    Result<IDisposable> RegisterProfile(string id,Func<Result<ConfiguredOpening?>> readOwnProfile);
}

/// <summary>Metadata for a saved reference. Only ReadCatalog grants eligibility.</summary>
public sealed class StartReference
{
    public string Name {get;}
    public string Provider {get;}
    public string Pack {get;}
    public string Reason {get;}
    internal StartReference(string name,string provider,string pack,string reason)
    {Name=name;Provider=provider;Pack=pack;Reason=reason;}
}

/// <summary>The callback and any one-time exception belong to one profile and one local lobby participant.</summary>
public sealed class StartInterruption
{
    public ScopeRef Lobby {get;}
    public string Reason {get;}
    public Func<Result<Unit>> UseNativeOnce {get;}
    internal StartInterruption(ScopeRef lobby,string reason,Func<Result<Unit>> native)
    {Lobby=lobby;Reason=reason;UseNativeOnce=native;}
}

public interface IConfiguredStartSupport
{
    Result<StartReference> Inspect(StartSlot slot,string id);
    /// <summary>Queue a readiness recheck for the local profile after an effective selection changes.</summary>
    Result<Unit> InvalidateProfile(string profile);
    /// <summary>Ready preparation may persist personal migrations. The following profile read is read-only.</summary>
    Result<IDisposable> RegisterPreparation(string profile,Func<Result<Unit>> prepare,Action<StartInterruption> notify);
}
