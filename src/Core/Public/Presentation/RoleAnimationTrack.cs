using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;

namespace Aura.Core.Api.Presentation;

/// <summary>One ordered animation of the selected skin. Each frame must be a published dependency of the portrait.</summary>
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
