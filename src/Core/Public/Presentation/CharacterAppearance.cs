using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Presentation;

/// <summary>The surface's maximum capability. Career detail is the only Live2D surface.</summary>
public enum AppearanceMotion { Still, Frames, Live2D }

/// <summary>Corrections relative to an aspect-fitted image. Offsets are fractions of the slot, positive right/up.</summary>
public sealed class AppearanceFraming
{
    public float Scale { get; }
    public float X { get; }
    public float Y { get; }
    public AppearanceFraming(float scale=1, float x=0, float y=0)
    {
        if (!(scale>0 && scale<=4)) throw new ArgumentOutOfRangeException(nameof(scale));
        if (!(x>=-1 && x<=1)) throw new ArgumentOutOfRangeException(nameof(x));
        if (!(y>=-1 && y<=1)) throw new ArgumentOutOfRangeException(nameof(y));
        Scale=scale; X=x; Y=y;
    }
}

/// <summary>One subject and one use. Form and Animation identify a captured pose.
/// Published pins explicit artwork to an immutable release. Outfits follow the current local player.</summary>
public sealed class CharacterAppearance
{
    public string Subject { get; }
    public ResourceUse Use { get; }
    public AppearanceMotion Motion { get; }
    public string? Form { get; }
    public string? Animation { get; }
    public PublishedResourceRef? Published { get; }
    public bool Original {get;}
    public AppearanceFraming? Framing { get; }

    public CharacterAppearance(string subject, ResourceUse use, AppearanceMotion motion=AppearanceMotion.Still,
        string? form=null, string? animation=null, PublishedResourceRef? published=null, AppearanceFraming? framing=null,bool original=false)
    {
        Original=original;Subject=subject; Use=use; Motion=motion; Form=form; Animation=animation; Published=published; Framing=framing;
    }
}

/// <summary>A snapshot of eligible sources. Native frame folders are ordered by preference.
/// Only the Core host borrows sprites, decodes files and manages live model lifetimes.</summary>
public sealed class ResolvedAppearance
{
    public CharacterAppearance Request { get; }
    public string? Skin { get; }
    public string? Image { get; }
    public IReadOnlyList<string> FrameFolders { get; }
    public PublishedResourceRef? Model { get; }
    internal ResolvedAppearance(CharacterAppearance request,string? image=null,string[]? folders=null,
        string? skin=null,PublishedResourceRef? model=null)
    {
        Request=request; Image=image; Skin=skin; Model=model;
        FrameFolders=Array.AsReadOnly(folders??Array.Empty<string>());
    }
}

/// <summary>Available on IPresentationApi. Resolves the active local scope without starting playback.</summary>
public interface ICharacterAppearanceApi
{
    Result<ResolvedAppearance> ResolveAppearance(ScopeRef scope,CharacterAppearance request);
}
