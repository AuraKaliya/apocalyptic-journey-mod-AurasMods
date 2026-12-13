namespace Aura.Core.Api.Adventure.Modes;

/// <summary>Applies AcquiredTag to newly owned permanent cards outside the original starting deck. Every
/// committed play of one battle instance increments its own counter; at Threshold it displays TemporaryTag
/// in place of TrackedTag for this battle. The temporary tag does not edit permanent tag data.</summary>
public sealed class ExpeditionCardRules
{
    public string AcquiredTag {get;}
    public string TrackedTag {get;}
    public string TemporaryTag {get;}
    public int Threshold {get;}
    public ExpeditionCardRules(string acquiredTag,string trackedTag,string temporaryTag,int threshold)
    {AcquiredTag=acquiredTag;TrackedTag=trackedTag;TemporaryTag=temporaryTag;Threshold=threshold;}
}
