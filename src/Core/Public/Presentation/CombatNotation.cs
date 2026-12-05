using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Presentation;

public sealed class CombatNotationGlyph
{
    public string Token {get;}
    public string Card {get;}
    public PublishedResourceRef Icon {get;}
    public PublishedResourceRef FlyingIcon {get;}
    public float FlightSize {get;}
    public string OuterTint {get;}
    public string CoreTint {get;}
    public string LineTint {get;}
    public string CentreTint {get;}
    public CombatNotationGlyph(string token,string card,PublishedResourceRef icon,PublishedResourceRef flyingIcon,float flightSize=48,
        string outerTint="#4859853D",string coreTint="#F3FBFF2E",string lineTint="#C7BDEFBD",string centreTint="#F5E5B1EB")
    {
        Token=token;Card=card;Icon=icon;FlyingIcon=flyingIcon;FlightSize=flightSize;
        OuterTint=outerTint;CoreTint=coreTint;LineTint=lineTint;CentreTint=centreTint;
    }
}

/// <summary>A private three-position board backed by an existing career board and original committed card effects.</summary>
public sealed class CombatNotationDefinition
{
    public string LocalId {get;}
    public string Career {get;}
    public string Field {get;}
    public PublishedResourceRef Background {get;}
    public PublishedResourceRef Frame {get;}
    public PublishedResourceRef Bundle {get;}
    public PublishedResourceRef Noise {get;}
    public string HudShader {get;}
    public string FlightShader {get;}
    public CharacterOrbitLayer HudMaterial {get;}
    public CharacterOrbitLayer FlightMaterial {get;}
    public IReadOnlyList<string> AnimatedProperties {get;}
    public IReadOnlyList<CombatNotationGlyph> Glyphs {get;}
    public CombatNotationDefinition(string localId,string career,string field,PublishedResourceRef background,PublishedResourceRef frame,
        PublishedResourceRef bundle,PublishedResourceRef noise,string hudShader,string flightShader,CharacterOrbitLayer hud,CharacterOrbitLayer flight,
        IEnumerable<string> animatedProperties,IEnumerable<CombatNotationGlyph> glyphs)
    {
        LocalId=localId;Career=career;Field=field;Background=background;Frame=frame;Bundle=bundle;Noise=noise;HudShader=hudShader;FlightShader=flightShader;
        HudMaterial=hud;FlightMaterial=flight;AnimatedProperties=Array.AsReadOnly(animatedProperties.ToArray());Glyphs=Array.AsReadOnly(glyphs.ToArray());
    }
}

public interface ICombatNotationApi
{
    Result<Revision> RegisterNotation(CombatNotationDefinition definition,Revision? expected=null);
    Result<Unit> WithdrawNotation(string localId,Revision expected);
    /// <summary>Submit a cue from the original local card effect. A three-symbol completed phrase remains visible briefly.</summary>
    Result<Unit> ReportNotation(ScopeRef battle,string localId,string play,string token,int position,string completedPhrase);
}
