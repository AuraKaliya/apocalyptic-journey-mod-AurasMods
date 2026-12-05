using Aura.Core.Api.Combat.Careers;
using System.Collections.Generic;

namespace Terrias.Masquerade;

/// <summary>Stored in the owning native RoleTable, not in a combat object registry.</summary>
public sealed class MasqueradeArchive
{
    public int Schema { get; set; } = 2;
    public string AdventureId { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public int Level { get; set; }
    public MasqueradeSavedSnapshot Record { get; set; } = new();
    public MasqueradeSavedSnapshot Minimum { get; set; } = new();
    public MasqueradeSavedSnapshot Maximum { get; set; } = new();
}

public sealed class MasqueradeSavedSnapshot
{
    public int? Health { get; set; }
    public int? Power { get; set; }
    public int? Shield { get; set; }
    public bool BuffsRecorded { get; set; }
    public List<MasqueradeSavedBuff> Buffs { get; set; } = new();
}

public sealed class MasqueradeSavedBuff
{
    public string Id {get;set;}="";
    public string Name {get;set;}="";
    public bool Positive {get;set;}
    public int Level {get;set;}
    public int UpperBound {get;set;}
    public int ReducePerTurn {get;set;}
    public int ReducePerUse {get;set;}
    public int ReducePerAttacked {get;set;}
    public Dictionary<string,string> Variables {get;set;}=new();
}
