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
    public RoleSkinArtwork(PublishedResourceRef status,PublishedResourceRef avatar,PublishedResourceRef choiceIcon)
    { Status=status;Avatar=avatar;ChoiceIcon=choiceIcon; }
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
