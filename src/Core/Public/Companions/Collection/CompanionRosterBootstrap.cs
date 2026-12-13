using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

/// <summary>Atomic initial grant to the local profile. The provider owns the switch and birth rules.</summary>
public sealed class CompanionRosterBootstrap
{
    public string Collection { get; }
    public string Deployment { get; }
    public int Version { get; }
    public int ProfileCount { get; }
    public string ConfigurationKey { get; }
    public Func<string,string,Result<CompanionBirthProfile>> CheckProfile { get; }

    public CompanionRosterBootstrap(string collection,string deployment,int version,int profileCount,string configurationKey,
        Func<string,string,Result<CompanionBirthProfile>> checkProfile)
    {
        Collection=collection;Deployment=deployment;Version=version;ProfileCount=profileCount;
        ConfigurationKey=configurationKey;CheckProfile=checkProfile;
    }

    // Older modules can bind this signature when a newer Core is selected.
    // The current grant service never invokes a decoder or opens these paths.
    public string AdapterId { get; }="";
    public string LegacyDirectory { get; }="";
    public string? LegacyDebitField { get; }
    public string? EquipmentCatalog { get; }
    public Func<string,Func<string,bool>,Result<RosterTransfer>> DecodeLegacy { get; }=
        (_,__)=>Result<RosterTransfer>.Failure(CoreErrorCode.SourceUnavailable,"未启用旧格式导入。");

    public CompanionRosterBootstrap(string collection,string deployment,int version,int profileCount,string configurationKey,
        string adapterId,string legacyDirectory,string? equipmentCatalog,string? legacyDebitField,Func<string,string,Result<CompanionBirthProfile>> checkProfile,Func<string,Func<string,bool>,Result<RosterTransfer>> decodeLegacy)
        :this(collection,deployment,version,profileCount,configurationKey,checkProfile)
    {
        AdapterId=adapterId;LegacyDirectory=legacyDirectory;EquipmentCatalog=equipmentCatalog;LegacyDebitField=legacyDebitField;DecodeLegacy=decodeLegacy;
    }
}

public sealed class RosterTransfer
{
    public int GrantVersion { get; set; }
    public DeferredRosterDraw? PreparedDraw {get;set;}
    public List<RosterMember> Members { get; }=new();
    public List<string?> DefaultSlots { get; }=new();
    public string? Active { get; set; }
    public List<RosterEquipment> Equipment { get; }=new();
    public Dictionary<string,string[]> Presets { get; }=new(StringComparer.Ordinal);
    public int MaterialBalance { get; set; }
    public string? Pool { get; set; }
    public string? TargetSet { get; set; }
    public int Pity { get; set; }
    public bool Guarantee { get; set; }
}

/// <summary>The original proposal remains independent from the player's proven inventory until its own payment is evidenced.</summary>
public sealed class DeferredRosterDraw
{
    public string Token {get;set;}="";
    public string[] PreparationPath {get;set;}=Array.Empty<string>();
    /// <summary>Optional root integer advanced once by the original cancellation transaction.</summary>
    public string? RevisionField {get;set;}
    public string? Pool {get;set;}
    public string? TargetSet {get;set;}
    public int Pity {get;set;}
    public bool Guarantee {get;set;}
    public List<RosterEquipment> Equipment {get;}=new();
}

public sealed class RosterMember
{
    public string Uid { get; set; }="";
    public CapturedForm Form { get; set; }=null!;
    public int Level { get; set; }=1;
    public int Experience { get; set; }
    public int Aptitude { get; set; }=60;
    public string ComponentJson { get; set; }="{}";
    public Dictionary<string,string> Equipped { get; }=new(StringComparer.Ordinal);
}

public sealed class RosterEquipment
{
    public string Uid { get; set; }="";
    public string Definition { get; set; }="";
    public string Slot { get; set; }="";
    public int Grade { get; set; }
    public int Level { get; set; }=1;
    public int Invested { get; set; }
    public bool Locked { get; set; }
    public List<EquipmentStatRoll> Rolls { get; }=new();
}

public interface ICompanionRosterBootstrapApi
{
    Result<Unit> Register(CompanionRosterBootstrap declaration);
    /// <summary>The owner can read why the personal grant is waiting while ordinary collection access remains available.</summary>
    Result<Unit> GetStatus(string collection);
}
