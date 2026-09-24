using System.Collections.Generic;

namespace AuraSkin.Shared.Models;

/// <summary>A declared sharing relationship. Career ids remain gameplay identities.</summary>
public sealed class SkinCharacterGroup
{
    public string GroupId { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> CareerIds { get; set; } = new();
}
