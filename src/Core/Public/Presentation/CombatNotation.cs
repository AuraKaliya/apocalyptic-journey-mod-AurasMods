using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using System.Runtime.Serialization;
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

public sealed class NotationSlot
{
    public float Top {get;} public float Height {get;} public float X {get;} public float Y {get;} public float Size {get;}
    public NotationSlot(float top,float height,float x,float y,float size)
    {Top=top;Height=height;X=x;Y=y;Size=size;}
}
public sealed class NotationLayout
{
    public float Width {get;} public float Height {get;} public float Scale {get;}
    public float OffsetX {get;} public float OffsetY {get;} public float HoldSeconds {get;}
    public float PulseSeconds {get;} public float FlightSeconds {get;} public float ArrivalSeconds {get;}
    public IReadOnlyList<NotationSlot> Slots {get;}
    public IReadOnlyDictionary<string,HoverTable> Hints {get;}
    public string Skill {get;} public string DetailField {get;} public string DetailLabel {get;}
    public NotationLayout(float width,float height,float scale,float x,float y,float holdSeconds,IEnumerable<NotationSlot> slots,
        IReadOnlyDictionary<string,HoverTable>? hints=null,string skill="",string detailField="",string detailLabel="",
        float pulseSeconds=.2f,float flightSeconds=.52f,float arrivalSeconds=.18f)
    {
        Width=width;Height=height;Scale=scale;OffsetX=x;OffsetY=y;HoldSeconds=holdSeconds;
        PulseSeconds=pulseSeconds;FlightSeconds=flightSeconds;ArrivalSeconds=arrivalSeconds;
        Slots=Array.AsReadOnly(slots.ToArray());
        var sorted=new SortedDictionary<string,HoverTable>(StringComparer.Ordinal);
        if(hints!=null)foreach(var pair in hints)sorted.Add(pair.Key,pair.Value);
        Hints=new ReadOnlyDictionary<string,HoverTable>(sorted);
        Skill=skill;DetailField=detailField;DetailLabel=detailLabel;
        if(!(width>0&&width<=4096&&height>0&&height<=4096&&scale>0&&scale<=10&&Math.Abs(x)<=8192&&Math.Abs(y)<=8192&&
            holdSeconds>=0&&holdSeconds<=30&&pulseSeconds>0&&pulseSeconds<=30&&flightSeconds>0&&flightSeconds<=30&&arrivalSeconds>0&&arrivalSeconds<=30)
            ||Slots.Count is <1 or >16||Slots.Any(s=>s==null||!(s.Top>=0&&s.Height>0&&s.Top+s.Height<=height&&s.X>=0&&s.Y>=0&&s.Size>0&&s.X+s.Size<=width&&s.Y+s.Size<=height)))
            throw new ArgumentException("Invalid notation layout.");
    }
    // Exact geometry for pre-layout providers and archived recordings.
    internal static readonly NotationLayout Legacy=new(148,326,.61f,6,42,.58f,new[]{
        new NotationSlot(0,146,48,92,46),new NotationSlot(146,80,48,173,45),new NotationSlot(226,100,47,253,45)});
}

/// <summary>A private board backed by a career field and committed card effects.</summary>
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
    [IgnoreDataMember] public NotationLayout Layout {get;private set;}=NotationLayout.Legacy;
    public CombatNotationDefinition WithLayout(NotationLayout layout)
    {
        var copy=(CombatNotationDefinition)MemberwiseClone();
        copy.Layout=layout??throw new ArgumentNullException(nameof(layout));return copy;
    }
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
