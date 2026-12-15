using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Workshop;

/// <summary>Personal library mutations bound to a live editor revision. Existing crafts and releases stay frozen.</summary>
public interface IWorkLibrary
{
    Result<WorkEditSession> DuplicateEditor(WorkEditSession current);
    Result<Unit> DeleteSavedWork(WorkEditSession current);
}
