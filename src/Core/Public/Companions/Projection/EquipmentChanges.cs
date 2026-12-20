using System;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

/// <summary>Both views follow the same deployment rules. The source is absent for an unworn item.</summary>
public sealed class EquipmentChange
{
    public string Collection {get;}
    public string Item {get;}
    public string Slot {get;}
    public bool Swap {get;}
    public bool Removal {get;}
    public Revision Revision {get;}
    public CompanionLoadout Before {get;}
    public CompanionLoadout After {get;}
    public CompanionLoadout? SourceBefore {get;}
    public CompanionLoadout? SourceAfter {get;}
    internal string Signature {get;}
    internal EquipmentChange(string collection,string item,string slot,bool swap,long revision,CompanionLoadout before,
        CompanionLoadout after,CompanionLoadout? source,CompanionLoadout? remaining,string signature,bool removal=false)
    {Collection=collection;Item=item;Slot=slot;Swap=swap;Revision=new Revision(revision);Before=before;After=after;
        SourceBefore=source;SourceAfter=remaining;Signature=signature;Removal=removal;}
}

/// <summary>Preview the same preset replacement as ApplyPreset, including unequipping omitted slots.</summary>
public interface IEquipmentPresetPreviewApi
{
    Result<CompanionLoadout> PreviewPreset(string collection,string deployment,string individual,string name,Revision expected);
}

/// <summary>Optional on ICompanionDevelopmentApi. Preview never writes. Accept checks the same owner, collection,
/// item, occupants and rule fingerprints in one receipt-backed change. A stale quote requires another preview.</summary>
public interface IEquipmentChangeApi
{
    Result<CompanionLoadout> PreviewUnequipped(string collection,string deployment,string individual);
    /// <summary>Preview removing one worn instance, keeping all other slots and recalculating sets.</summary>
    Result<EquipmentChange> PreviewRemoval(string collection,string deployment,string individual,string item);
    Result<EquipmentChange> PreviewEquipment(string collection,string deployment,string individual,string item,bool swap=false);
    Result<CompanionDevelopmentReceipt> AcceptEquipment(EquipmentChange quote,string intent);
}
