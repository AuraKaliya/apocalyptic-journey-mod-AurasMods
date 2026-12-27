using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Aura.Core.Api.Presentation;

/// <summary>Scopes used by personal card overrides. Pack and role keys use table identities, never display text.</summary>
public interface IVisualPreferences
{
    /// <summary>Effective outfit if only the subject's personal override is removed. Does not mutate the profile.</summary>
    Aura.Core.Api.Operations.Result<string> InheritedOutfit(Aura.Core.Api.Hosting.ScopeRef scope,string subject);
    Aura.Core.Api.Operations.Result<IDisposable> RegisterDressingRoom(Func<bool> enabled,Action<string> manage);
    Aura.Core.Api.Operations.Result<IReadOnlyDictionary<string,string>> ReadOverrides(Aura.Core.Api.Hosting.ScopeRef scope,PresentationSlot slot);
}
public static class VisualScope
{
    public const string Original="native:card", Recommended="native:recommended";
    public static string BackArt(string subject)=>"@back/"+subject;
    public static bool IsBackArt(string subject)=>subject.StartsWith("@back/",StringComparison.Ordinal);
    public static string Pack(string id)=>"@pack/"+id;
    public static string Rarity(string rank)=>"@rarity/"+rank;
    public static string Role(string form)=>"@role/"+form;
    public static string Paper(string subject)=>subject=="*"?"@paper/all":"@paper/"+subject;
    public static bool IsRule(string id)=>id.StartsWith("@pack/",StringComparison.Ordinal)||id.StartsWith("@rarity/",StringComparison.Ordinal)||id.StartsWith("@role/",StringComparison.Ordinal);
    public static bool IsPaper(string id)=>id.StartsWith("@paper/",StringComparison.Ordinal);
}

/// <summary>Local preview only. Null in a supplied layer means remove its override. Missing layers are unchanged.</summary>
public sealed class CardTryOn
{
    public string Card {get;}
    public string Target {get;}
    public string Face {get;}
    public IReadOnlyDictionary<PresentationSlot,string?> Layers {get;}
    public string? TunedEffect {get;}
    public bool ChangeBack {get;}
    public string? BackArt {get;}
    public bool ChangePaper {get;}
    public string? Paper {get;}
    public IReadOnlyDictionary<string,float> Values {get;}
    public string? CurrentFrame {get;}
    public string? CurrentEffect {get;}
    public bool ResetParameters {get;}
    public bool Paused {get;}
    public CardTryOn(string card,string target,string face="Front",IDictionary<PresentationSlot,string?>? layers=null,
        bool changePaper=false,string? paper=null,IDictionary<string,float>? values=null,bool paused=false,bool resetParameters=false,string? currentFrame=null,string? currentEffect=null,bool changeBack=false,string? backArt=null,string? tunedEffect=null)
    {
        Card=card;Target=target;Face=face;ChangeBack=changeBack;BackArt=backArt;TunedEffect=tunedEffect;CurrentFrame=currentFrame;CurrentEffect=currentEffect;
        Layers=new ReadOnlyDictionary<PresentationSlot,string?>(new Dictionary<PresentationSlot,string?>(layers??new Dictionary<PresentationSlot,string?>()));
        ChangePaper=changePaper;Paper=paper;Paused=paused;ResetParameters=resetParameters;
        Values=new ReadOnlyDictionary<string,float>(new Dictionary<string,float>(values??new Dictionary<string,float>()));
    }
}

public sealed class PoseCursor
{
    public int Frame {get;internal set;}
    public PoseCursor(int start=0)=>Frame=Math.Max(0,start);
}

public sealed class VisualPose
{
    internal Aura.Core.Api.Hosting.ScopeRef? FieldScope {get;private set;}
    /// <summary>Preview a pinned field option in the same scope that supplied the choice.</summary>
    public static VisualPose Battlefield(Aura.Core.Api.Hosting.ScopeRef scope,string subject,PresentationOption source)=>
        new VisualPose(PresentationSlot.BattlefieldBackdrop,subject,source,playing:true){FieldScope=scope};
    internal PresentationOption Source {get;}
    public PresentationSlot Slot {get;}
    public string Subject {get;}
    public string Option {get;}
    public string? Version {get;}
    public string? Digest {get;}
    public string State {get;}
    public bool Playing {get;}
    public bool Loop {get;}
    public float Scale {get;}
    public int Start {get;}
    public PoseCursor? Cursor {get;}
    public VisualPose(PresentationSlot slot,string subject,PresentationOption source,string state="",bool playing=false,bool loop=false,float scale=1,int start=0,PoseCursor? cursor=null)
    {
        Slot=slot;Subject=subject;Source=source;Option=source.Id;Version=source.Version;Digest=source.Sha256;
        State=state;Playing=playing;Loop=loop;Scale=Math.Clamp(scale,.5f,2);Cursor=cursor;Start=cursor?.Frame??Math.Max(0,start);
    }
}
