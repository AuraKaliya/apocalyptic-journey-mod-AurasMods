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
    public ExpeditionLegacyTags? Legacy {get;}
    public ExpeditionCardRules(string acquiredTag,string trackedTag,string temporaryTag,int threshold,ExpeditionLegacyTags? legacy=null)
    {AcquiredTag=acquiredTag;TrackedTag=trackedTag;TemporaryTag=temporaryTag;Threshold=threshold;Legacy=legacy;}
}

/// <summary>Provider-owned keys from a preceding physical-card format. A different instance ID never
/// certifies a new copy of a starter or purified card.</summary>
public sealed class ExpeditionLegacyTags
{
    public string TrackedTag {get;}
    public string StarterInstance {get;}
    public string PurifiedInstance {get;}
    public string Markers {get;}
    public string StarterMarker {get;}
    public string TemporaryMarker {get;}
    public string Counter {get;}
    public string CleanupOption {get;}
    public ExpeditionLegacyTags(string trackedTag,string starterInstance,string purifiedInstance,string markers,string starterMarker,
        string temporaryMarker,string counter,string cleanupOption)
    {TrackedTag=trackedTag;StarterInstance=starterInstance;PurifiedInstance=purifiedInstance;Markers=markers;
        StarterMarker=starterMarker;TemporaryMarker=temporaryMarker;Counter=counter;CleanupOption=cleanupOption;}
}
