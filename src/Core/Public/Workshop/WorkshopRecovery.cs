#nullable enable
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Workshop;

public sealed class CardDamage
{
    internal readonly string Resource, Stamp;
    public bool ResourceChanged(CardDamage? earlier)=>earlier==null||earlier.Resource!=Resource||earlier.Stamp!=Stamp||earlier.EditorOnly!=EditorOnly;
    public string LocalId {get;}
    public bool EditorOnly {get;}
    public bool Missing {get;}
    internal CardDamage(string id,string resource,string stamp,bool editor,bool missing)
    {LocalId=id;Resource=resource;Stamp=stamp;EditorOnly=editor;Missing=missing;}
}

public interface IWorkshopRecoveryApi
{
    Result<CardDamage?> InspectDamage(string localId);
    Result<string> BackupDamage(CardDamage damage);
    Result<Unit> RemoveDamage(CardDamage damage);
    Result<WorkEditSession> CopySaved(CardDamage damage);
}
