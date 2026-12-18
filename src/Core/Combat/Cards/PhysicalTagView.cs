using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Combat.Cards;

/// <summary>An award belongs to one physical card. Only the sources present at play acceptance are consumed.</summary>
internal sealed class PhysicalTagSources
{
    private readonly Dictionary<string,(HashSet<string> Tags,HashSet<string> Once)> sources=new(StringComparer.Ordinal);
    private readonly HashSet<string> original=new(StringComparer.Ordinal);
    private readonly PhysicalTagView view=new();

    internal bool Add(string fact,IEnumerable<string> tags,IEnumerable<string>? once=null)=>
        sources.TryAdd(fact,(new(tags,StringComparer.Ordinal),new(once??Array.Empty<string>(),StringComparer.Ordinal)));
    internal HashSet<string> Merge(HashSet<string> native)
    {
        original.Clear();original.UnionWith(native);
        return view.Merge(native,sources.Values.SelectMany(source=>source.Tags),Array.Empty<string>());
    }
    internal string[] SingleUse()
    {
        var permanent=sources.Values.SelectMany(s=>s.Tags.Except(s.Once)).Concat(original);
        return sources.Values.SelectMany(s=>s.Once.Intersect(s.Tags)).Except(permanent,StringComparer.Ordinal).ToArray();
    }
    internal Action? CaptureUse(IReadOnlyCollection<string> effective)
    {
        // Freeze sources and their visible subset before pre-use and delayed effects.
        var used=sources.Values.Where(s=>s.Once.Count!=0)
            .SelectMany(s=>s.Once.Where(tag=>s.Tags.Contains(tag)&&effective.Contains(tag)).Select(tag=>(s.Tags,tag))).ToArray();
        return used.Length==0?null:()=>{foreach(var entry in used)entry.Tags.Remove(entry.tag);};
    }
}

/// <summary>Preserves native callers' edits to the set returned for this one physical battle card across reads.</summary>
internal sealed class PhysicalTagView
{
    internal static string? UniqueReference<T>(Dictionary<string,T> known,T instance) where T:class
    {
        string? id=null;
        foreach(var pair in known)
        {
            if(!ReferenceEquals(pair.Value,instance))continue;
            if(id!=null)return null;
            id=pair.Key;
        }
        return id;
    }
    // Build 25641160 splits an empty Tag into a native set containing one empty string.
    internal static bool MatchesNative(HashSet<string> declared,HashSet<string> effective)=>
        effective.Count==declared.Count+(effective.Contains("")?1:0)&&declared.IsSubsetOf(effective);
    private readonly HashSet<string> view=new(StringComparer.Ordinal),last=new(StringComparer.Ordinal),
        added=new(StringComparer.Ordinal),removed=new(StringComparer.Ordinal);
    internal static Dictionary<string,string> ForDisplay(IDictionary<string,string> variables,IEnumerable<string> effective)
    {
        var copy=new Dictionary<string,string>(variables,StringComparer.Ordinal);
        copy.Remove("SpecialTag");
        copy["Tag"]=string.Join(",",effective.Where(t=>!string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.Ordinal));
        return copy;
    }

    internal HashSet<string> Merge(IEnumerable<string> native,IEnumerable<string> extra,IEnumerable<string> hidden)
    {
        foreach(var tag in view.Except(last)){removed.Remove(tag);added.Add(tag);}
        foreach(var tag in last.Except(view)){added.Remove(tag);removed.Add(tag);}
        view.Clear();view.UnionWith(native);view.UnionWith(added);view.ExceptWith(removed);
        view.ExceptWith(hidden);view.UnionWith(extra);last.Clear();last.UnionWith(view);return view;
    }
}
