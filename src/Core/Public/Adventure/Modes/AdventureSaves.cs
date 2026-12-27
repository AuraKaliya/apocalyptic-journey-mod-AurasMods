using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Adventure.Modes;

public enum AdventureSaveKind { Adventure, World }
public enum AdventureSaveStatus { Empty, Ready, Backup, Incomplete, Unreadable, Incompatible, Conflict }

/// <summary>A view of one local host's current slot. Pass this exact observation back to request an action.</summary>
public sealed class AdventureSaveSummary
{
    public string LocalId {get;}
    public AdventureSaveKind Kind {get;}
    public AdventureSaveStatus Status {get;}
    public string SaveId {get;}
    public long Revision {get;}
    public long SavedUtcTicks {get;}
    public string Progress {get;}
    public int Schema {get;}
    public bool CanContinue=>Status is AdventureSaveStatus.Ready or AdventureSaveStatus.Backup;
    internal string Stamp {get;}
    internal AdventureSaveSummary(string localId,AdventureSaveKind kind,AdventureSaveStatus status,string id,long revision,
        long ticks,string progress,int schema,string stamp)
    {
        LocalId=localId;Kind=kind;Status=status;SaveId=id;Revision=revision;
        SavedUtcTicks=ticks;Progress=progress;Schema=schema;Stamp=stamp;
    }
}

/// <summary>Core supplies the native adventure and world codecs. Opening requests use the current
/// player-facing entry, including its confirmations. Acceptance is not proof of a durable first save.</summary>
public interface IAdventureSaveApi
{
    Result<Unit> RegisterSaveType(string localId,AdventureSaveKind kind,int schema);
    Result<AdventureSaveStatus> GetSaveStatus(string localId);
    Result<AdventureSaveSummary> GetSaveSummary(string localId);
    Result<Unit> CreateSave(AdventureSaveSummary expected);
    Result<Unit> LoadSave(AdventureSaveSummary expected);
    Result<Unit> SaveProgress(AdventureSaveSummary expected);
    Result<AdventureSaveSummary> RebuildIndex(string localId);
}
