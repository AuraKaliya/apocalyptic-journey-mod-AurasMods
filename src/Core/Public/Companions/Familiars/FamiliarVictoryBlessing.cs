using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

/// <summary>从本人实际获胜时的消耗标记与持有栏选取一件永久祝福。出发祝福、胜利和实物均须属于原玩家。</summary>
public sealed class FamiliarVictoryBlessingRule
{
    public string Plan { get; }
    public string EffectKind { get; }
    public string Version { get; }
    public string ConsumedField { get; }
    public string ConsumedValue { get; }
    public int Rarity { get; }
    public IReadOnlyList<string> Excluded { get; }

    public FamiliarVictoryBlessingRule(string plan,string effectKind,string version,string consumedField,string consumedValue,
        int rarity,IEnumerable<string> excluded)
    {
        Plan=plan;EffectKind=effectKind;Version=version;ConsumedField=consumedField;ConsumedValue=consumedValue;
        Rarity=rarity;Excluded=Array.AsReadOnly((excluded??Array.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray());
    }
}

public interface IFamiliarVictoryBlessingApi
{
    Result<Revision> RegisterVictoryBlessing(FamiliarVictoryBlessingRule rule,Revision? expected=null);
    Result<Unit> WithdrawVictoryBlessing(string plan,string effectKind,Revision expected);
}
