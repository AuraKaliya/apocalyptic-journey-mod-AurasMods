using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;

namespace Aura.Core.Api.Presentation;

/// <summary>Independent, version-pinned local images. The named career poster remains the outfit cover.</summary>
public sealed class RoleSkinArtwork
{
    public PublishedResourceRef Status {get;}
    public PublishedResourceRef Avatar {get;}
    public PublishedResourceRef ChoiceIcon {get;}
    public RoleBuffAppearance? BuffAppearance {get;}
    public RoleSkinArtwork(PublishedResourceRef status,PublishedResourceRef avatar,PublishedResourceRef choiceIcon)
        :this(status,avatar,choiceIcon,null){}
    public RoleSkinArtwork(PublishedResourceRef status,PublishedResourceRef avatar,PublishedResourceRef choiceIcon,RoleBuffAppearance? buffAppearance)
    { Status=status;Avatar=avatar;ChoiceIcon=choiceIcon;BuffAppearance=buffAppearance; }
}

/// <summary>Optional stack playback. Each level has ordered samples, followed by a
/// one-shot sequence for a zero and refill and an optional battle opening. Sources follow the
/// declared track and frame order, including all non-idle poses.</summary>
public sealed class RoleBuffLevels
{
    public int Count {get;}
    public int SamplesPerLevel {get;}
    public int RefillSamples {get;}
    public double RefillSeconds {get;}
    public int OpeningSamples {get;}
    public double OpeningSeconds {get;}

    public RoleBuffLevels(int count,int samplesPerLevel,int refillSamples,double refillSeconds)
        :this(count,samplesPerLevel,refillSamples,refillSeconds,0,0){}
    public RoleBuffLevels(int count,int samplesPerLevel,int refillSamples,double refillSeconds,int openingSamples,double openingSeconds)
    {
        Count=count;SamplesPerLevel=samplesPerLevel;RefillSamples=refillSamples;RefillSeconds=refillSeconds;
        OpeningSamples=openingSamples;OpeningSeconds=openingSeconds;
    }
}

/// <summary>Local battle appearance. A binary effect supplies independent poses.
/// A level effect uses the transition file for every track and times a single level change.</summary>
public sealed class RoleBuffAppearance
{
    public string Buff {get;}
    public double EnterSeconds {get;}
    public double ExitSeconds {get;}
    public PublishedResourceRef IdleTransition {get;}
    public RoleBuffLevels? Levels {get;}
    public IReadOnlyDictionary<string,PublishedResourceRef> Poses {get;}
    public RoleBuffAppearance(string buff,PublishedResourceRef transition,RoleBuffLevels levels,double secondsPerLevel)
        :this(buff,secondsPerLevel,secondsPerLevel,transition,new Dictionary<string,PublishedResourceRef>())
    {Levels=levels??throw new ArgumentNullException(nameof(levels));}
    public RoleBuffAppearance(string buff,double enterSeconds,double exitSeconds,PublishedResourceRef idleTransition,
        IReadOnlyDictionary<string,PublishedResourceRef> poses)
    {
        Buff=buff;EnterSeconds=enterSeconds;ExitSeconds=exitSeconds;IdleTransition=idleTransition;
        Poses=new System.Collections.ObjectModel.ReadOnlyDictionary<string,PublishedResourceRef>(
            new Dictionary<string,PublishedResourceRef>(poses,StringComparer.Ordinal));
    }
}

/// <summary>One ordered animation of the selected skin. Each frame is a published portrait dependency or an explicitly scoped local animation frame.</summary>
public sealed class RoleAnimationTrack
{
    public string State {get;}
    public double FrameSeconds {get;}
    public bool Loop {get;}
    public bool FacesRight {get;}
    public IReadOnlyList<PublishedResourceRef> Frames {get;}
    public RoleAnimationTrack(string state,double frameSeconds,bool loop,bool facesRight,IEnumerable<PublishedResourceRef> frames)
    {State=state;FrameSeconds=frameSeconds;Loop=loop;FacesRight=facesRight;Frames=Array.AsReadOnly(frames?.ToArray()??Array.Empty<PublishedResourceRef>());}
}
