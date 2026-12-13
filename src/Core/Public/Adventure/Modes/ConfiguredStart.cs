using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Api.Adventure.Modes;

/// <summary>Personal configuration is read when this player readies a new ordinary role. The resolver receives the effective career, including a stable random reveal.</summary>
public sealed class ConfiguredOpening
{
    public long Revision {get;}
    public string? Career {get;}
    public Func<string,OrdinaryStartChoice> ForCareer {get;}
    public ConfiguredOpening(long revision,string? career,Func<string,OrdinaryStartChoice> forCareer)
    {Revision=revision;Career=career;ForCareer=forCareer??throw new ArgumentNullException(nameof(forCareer));}
}
public interface IConfiguredStartApi
{
    Result<IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>>> ReadCatalog();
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
