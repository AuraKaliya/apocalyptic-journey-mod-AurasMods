using System;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

/// <summary>Atomic initial grant to the local profile. The provider owns the switch and birth rules.</summary>
public sealed class CompanionRosterBootstrap
{
    public string Collection { get; }
    public string Deployment { get; }
    public int Version { get; }
    public int ProfileCount { get; }
    /// <summary>Local identifier of the provider’s registered personal Boolean setting.</summary>
    public string ConfigurationKey { get; }
    public Func<string,string,Result<CompanionBirthProfile>> CheckProfile { get; }

    public CompanionRosterBootstrap(string collection,string deployment,int version,int profileCount,string configurationKey,
        Func<string,string,Result<CompanionBirthProfile>> checkProfile)
    {
        Collection=collection;Deployment=deployment;Version=version;ProfileCount=profileCount;
        ConfigurationKey=configurationKey;CheckProfile=checkProfile;
    }
}

public interface ICompanionRosterBootstrapApi
{
    Result<Unit> Register(CompanionRosterBootstrap declaration);
    /// <summary>The owner can read why the personal grant is waiting while ordinary collection access remains available.</summary>
    Result<Unit> GetStatus(string collection);
}
