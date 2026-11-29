using System.Collections.Generic;

namespace Terrias.Dll.Contracts;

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
    public List<MasqueradeBuff> Buffs { get; set; } = new();
}
