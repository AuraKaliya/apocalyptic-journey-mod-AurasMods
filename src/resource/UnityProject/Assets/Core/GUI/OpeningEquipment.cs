using System;
using System.Collections.Generic;

namespace Aura.Core.Api.Adventure.Modes
{

/// <summary>One explicit list in a configured opening. A missing list inherits; an empty list clears.</summary>
public sealed class OpeningEquipment
{
    public const int EquippedSlots=6;
    public IReadOnlyList<string> Items {get;}
    public int EquippedCount {get;}
    /// <summary>Zero-based positions in the original list, including missing references and duplicate relics.</summary>
    public IReadOnlyList<int> OmittedIndices {get;}
    /// <summary>Keep the native equipment for this list if none of its requested entries survived.</summary>
    public bool Fallback=>Items.Count==0&&OmittedIndices.Count!=0;

    private OpeningEquipment(List<string> items,List<int> omitted,bool relics)
    {
        Items=items.AsReadOnly();
        OmittedIndices=omitted.AsReadOnly();
        EquippedCount=relics?Math.Min(EquippedSlots,items.Count):0;
    }

    public static OpeningEquipment Resolve(IReadOnlyList<string> requested,bool relics,Func<string,bool> available)
    {
        if(requested==null)throw new ArgumentNullException(nameof(requested));
        if(available==null)throw new ArgumentNullException(nameof(available));
        var items=new List<string>(requested.Count);
        var omitted=new List<int>();
        var seen=relics?new HashSet<string>(StringComparer.Ordinal):null;
        for(int i=0;i<requested.Count;i++)
        {
            string id=requested[i];
            if(string.IsNullOrWhiteSpace(id)||!available(id)||seen?.Add(id)==false)omitted.Add(i);
            else items.Add(id);
        }
        return new OpeningEquipment(items,omitted,relics);
    }
}
}
