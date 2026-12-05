using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Combat.Cards;

/// <summary>Preserves native callers' edits to the set returned for this one physical battle card across reads.</summary>
internal sealed class PhysicalTagView
{
    private readonly HashSet<string> view=new(StringComparer.Ordinal),last=new(StringComparer.Ordinal),
        added=new(StringComparer.Ordinal),removed=new(StringComparer.Ordinal);
    internal HashSet<string> Merge(IEnumerable<string> native,IEnumerable<string> extra,IEnumerable<string> hidden)
    {
        foreach(var tag in view.Except(last)){removed.Remove(tag);added.Add(tag);}
        foreach(var tag in last.Except(view)){added.Remove(tag);removed.Add(tag);}
        view.Clear();view.UnionWith(native);view.UnionWith(added);view.ExceptWith(removed);
        view.ExceptWith(hidden);view.UnionWith(extra);last.Clear();last.UnionWith(view);return view;
    }
}
