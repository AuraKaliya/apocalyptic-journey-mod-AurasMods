using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;

namespace Aura.Core.Api.Presentation;

/// <summary>A producer's suggested assignment. Players can independently choose the style for any other card.</summary>
public sealed class CardVisualMapping
{
    public string ContentOwner { get; }
    public IReadOnlyList<string> Packs { get; }
    public IReadOnlyList<string> Cards { get; }
    public CardVisualMapping(string contentOwner,IEnumerable<string>? packs=null,IEnumerable<string>? cards=null)
    {
        ContentOwner=contentOwner;
        Packs=Array.AsReadOnly((packs??Array.Empty<string>()).Distinct(StringComparer.Ordinal).OrderBy(k=>k,StringComparer.Ordinal).ToArray());
        Cards=Array.AsReadOnly((cards??Array.Empty<string>()).Distinct(StringComparer.Ordinal).OrderBy(k=>k,StringComparer.Ordinal).ToArray());
    }
}

/// <summary>The main image replaces the native frame. A pinned optional dependency replaces the backing underneath the icon.</summary>
public sealed class CardFrameTheme
{
    public PublishedResourceRef? Background { get; }
    public CardVisualMapping? Suggested { get; }
    public CardFrameTheme(PublishedResourceRef? background=null,CardVisualMapping? suggested=null)
    {Background=background;Suggested=suggested;}
}
