using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Workshop;

/// <summary>Obtain by casting IWorkshopApi. Produces an account-owned physical card
/// from the current editor content without saving the draft or publishing it.</summary>
public interface IWorkshopCraftApi
{
    /// <summary>One operation per intentional copy. A replay of the same operation
    /// returns the original native card ID, even if that card has since left the warehouse.</summary>
    Result<string> CraftCard(WorkDraft draft, string operationId);
}
