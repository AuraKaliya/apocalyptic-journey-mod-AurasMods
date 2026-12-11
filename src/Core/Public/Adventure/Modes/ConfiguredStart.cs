using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;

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
