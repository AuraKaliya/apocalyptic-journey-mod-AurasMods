using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Resources;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private sealed partial class Api : IWorkshopCraftApi
    {
        public Result<string> CraftCard(WorkDraft draft, string operationId) =>
            Run(true, () => owner.Craft(access, draft, operationId));

        public Result<string> CraftEditor(WorkEditSession state, string operationId, string effects, string description) => Run(true, () =>
        {
            var opened = AcquireEditor(state);
            if (!opened.IsSuccess) return Result<string>.Failure(opened.Error);
            using var file = opened.Value;
            var ledger = new WorkEditorLedger(state.Draft.Kind, file.Data);
            ledger.Check(state.Draft);
            // Compare the accepted editor snapshot, not an editable object supplied by the caller.
            if (state.Draft.Kind != WorkKind.Card ||
                AtomicFileStore.Digest(WorkFormat.Encode(WorkFormat.WriteContent(state.Draft.Content))) != ledger.Current)
                return Result<string>.Failure(CoreErrorCode.StaleRevision, "作品已修改，请重新确认。");
            var accepted = ledger.State(state.Draft, file.Revision).Draft;
            var text = ReadText(accepted);
            var face = accepted.Content.UseCustomDescription ? accepted.Content.Description : text.Automatic;
            if (text.Issues.Count != 0 || text.Effects.Length == 0 || text.Effects != effects ||
                face != description || text.NeedsReview(accepted.Content))
                return Result<string>.Failure(CoreErrorCode.StaleRevision, "卡牌效果已变化，请重新确认。");
            return owner.ConfirmCraft(access, accepted, operationId);
        });
    }

    private const string CraftPrefix = "AuraCore.Workshop.Crafted.";
    private IWorkshopWarehouse? warehouse;
    private bool crafting;
    private readonly Dictionary<string, PublishedResourceRef> crafted = new(StringComparer.Ordinal);
    private static readonly Version CraftFormat = new(1, 0, 0);
    private readonly Dictionary<string, WorkPublication> sharedCraftSources = new(StringComparer.Ordinal);

    private static string CraftInput(WorkDraft draft)=>AtomicFileStore.Key(draft.Resource + "/" +
        WorkFormat.WriteContent(draft.Content,true,true).ToString(Formatting.None));

    // The game can persist the inventory and its receipt before it reports an error.
    // Keep the operation independent of view changes and the editor's undo history.
    private Result<string> ConfirmCraft(SessionAccess author,WorkDraft draft,string operation)
    {
        if(string.IsNullOrWhiteSpace(operation)||operation.Length>128||operation.Any(char.IsControl))
            return Result<string>.Failure(CoreErrorCode.InvalidInput,"请重新确认制作。");
        var player=author.LocalPlayer;
        var generation=exchangeGeneration;
        bool Current()=>author.HasLocalPlayer&&player.Equals(author.LocalPlayer)&&generation==exchangeGeneration;
        string input=CraftInput(draft);
        var pending=files.Open(WorkshopFiles.PendingCrafts,draft.Resource.LocalId,true,new JObject());
        if(!pending.IsSuccess)return Result<string>.Failure(pending.Error);
        using(var note=pending.Value)
        {
            if(note.Data[input]!=null)operation=WorkFormat.RequiredText(note.Data,input);
            else
            {
                note.Data[input]=operation;
                var registered=files.Commit("BeginCraft",note);
                if(!registered.IsSuccess)return Result<string>.Failure(registered.Error);
            }
        }
        if(!Current())return Result<string>.Failure(CoreErrorCode.StaleRevision,"请在原账号中确认制作。");
        var result=Craft(author,draft,operation);
        if(!result.IsSuccess&&result.Error.Code==CoreErrorCode.NeedsReconciliation)return result;
        Result<string> Retry()=>Result<string>.Failure(CoreErrorCode.NeedsReconciliation,
            "制作结果尚待核对。请用原账号重新确认同一作品。");
        if(!Current())return Retry();
        var opened=files.Open(WorkshopFiles.PendingCrafts,draft.Resource.LocalId,true);
        if(!opened.IsSuccess)return Retry();
        using var resolved=opened.Value;
        if((string?)resolved.Data[input]!=operation)return Retry();
        resolved.Data.Remove(input);
        return files.Commit("ResolveCraft",resolved).IsSuccess?result:Retry();
    }

    internal void AttachWarehouse(IWorkshopWarehouse stock)
    {
        warehouse = stock;
        // Prepare may have observed this profile before the runtime registered its packages.
        // Repeat the author lookup now that all providers are known, including local dependencies.
        if (storage.HasLocalPlayer && currentAuthor == storage.LocalPlayer.Id) RecoverProfile();
    }

    // A completed edition is a private snapshot. Use a distinct resource namespace, not the
    // author's public release slot. Equal designs share their program but never their inventory item.
    private static ResourceId CraftedId(ResourceId source) =>
        new(source.Provider, "work." + AtomicFileStore.Key("inventory/" + source));

    // A remote beneficiary may evaluate an inventory copy only from an explicitly shared,
    // verified edition. Normalize only the identity and version. The original author, graph,
    // status implementation stamps, art and all dependencies must match the private snapshot.
    private void IndexSharedCraft(WorkPublication shared)
    {
        var id = CraftedId(shared.Item.Identity.Id);
        var envelope = WorkFormat.Decode(shared.Bytes);
        // Publication choices don't change the playable card or its frozen dependencies.
        envelope.Remove("policy");envelope.Remove("title");
        envelope["id"] = id.LocalId;
        envelope["version"] = CraftFormat.ToString();
        string digest = AtomicFileStore.Digest(WorkFormat.Encode(envelope));
        var equivalent = new PublishedResourceRef(id, CraftFormat, digest);
        sharedCraftSources[WorkFormat.NativeCardId(equivalent)] = shared;
    }

    internal WorkPublication? DeliverySource(string card)
    {
        if (publishedBlueprints.TryGetValue(card, out var local)) return local;
        // The mapping only finds a content-equivalent candidate. Recheck the current room's
        // chosen edition and complete dependency closure at each cross-player admission.
        return sharedCraftSources.TryGetValue(card, out var shared) &&
            catalog.ResourceStore.IsVerifiedRoomRoot(shared.Item.Identity) ? shared : null;
    }

    private Result<string> Craft(SessionAccess author, WorkDraft draft, string operation)
    {
        var allowed = CheckDraft(author, draft);
        if (!allowed.IsSuccess) return Result<string>.Failure(allowed.Error);
        if (draft.Kind != WorkKind.Card || string.IsNullOrWhiteSpace(operation) || operation.Length > 128 ||
            operation.Any(char.IsControl))
            return Result<string>.Failure(CoreErrorCode.InvalidInput, "请选择卡牌并重新发起制作。");
        var provider = catalog.ProductVersion(author.Provider.Value);
        if (warehouse == null || provider == null)
            return Result<string>.Failure(CoreErrorCode.SourceUnavailable, "账号仓库或卡牌工坊尚未就绪。");
        if (crafting) return Result<string>.Failure(CoreErrorCode.Conflict, "正在制作卡牌。");
        crafting = true;
        string player = author.LocalPlayer.Id;
        string receipt = CraftPrefix + AtomicFileStore.Key(new JArray(player, author.Provider.Value, operation).ToString(Formatting.None));
        try
        {
            var variables = warehouse.Variables(player);
            string input = CraftInput(draft);
            if (variables.TryGetValue(receipt, out var prior))
            {
                if (!TryReceipt(prior, out string previous, out string digest))
                    return Result<string>.Failure(CoreErrorCode.NeedsReconciliation, "原制作记录损坏，请先核对仓库。");
                if (previous != input) return Result<string>.Failure(CoreErrorCode.Conflict, "本次制作对应的卡牌已经改变。");
                var restored = RestoreCraft(digest);
                // Receipt proves the inventory write even when its definition is temporarily absent.
                if(!restored.IsSuccess||!restored.Value.Id.Equals(CraftedId(draft.Resource)))
                    return Result<string>.Failure(CoreErrorCode.NeedsReconciliation,
                        "仓库已有本次制作记录，暂时无法恢复原件。请检查来源后再核对。");
                return Result<string>.Success(WorkFormat.NativeCardId(restored.Value));
            }

            // Freeze using the same compiler, status-source checks and art validation as publishing.
            // No release index, admission change, upload or implicit draft save is involved.
            var privateDraft = new WorkDraft(WorkKind.Card, draft.LocalId, CraftedId(draft.Resource), draft.Revision, draft.Content);
            var prepared = WorkPublication.Prepare(privateDraft, CraftFormat, provider,
                Lookup, catalog.ResourceStore.Dependency, StatusSource, StatusName);
            if (!prepared.IsSuccess) return Result<string>.Failure(prepared.Error);
            var work = prepared.Value;
            var reference = work.Item.Identity;
            var icon = ValidateGameIcon(work);
            if (!icon.IsSuccess) return Result<string>.Failure(CoreErrorCode.SourceUnavailable, "找不到所选卡面，请重新选择。");
            var frozen = SaveCraftOriginal(work);
            if (!frozen.IsSuccess) return Result<string>.Failure(frozen.Error);
            using var batch = catalog.BatchNotifications();
            bool installed = crafted.ContainsKey(reference.Sha256);
            var ready = InstallCraft(work);
            if (!ready.IsSuccess) return Result<string>.Failure(ready.Error);
            try
            {
                // File commits and projection may notify observers. Verify the writer again at the actual effect.
                if (!author.CheckControl().IsSuccess || !author.HasLocalPlayer || player != author.LocalPlayer.Id ||
                    !ReferenceEquals(variables, warehouse.Variables(player)))
                    throw new InvalidOperationException("制作者已退出当前账号。");
                warehouse.Deposit(player, work.Release.NativeCardId!, receipt, input + "/" + reference.Sha256);
            }
            catch
            {
                if (!installed) WithdrawCraft(reference);
                throw;
            }
            Diag.For(log, "work.crafted")?.Write(("provider", author.Provider), ("operation", receipt), ("card", work.Release.NativeCardId));
            return Result<string>.Success(work.Release.NativeCardId!);
        }
        catch (Exception ex)
        {
            Diag.For(log, "work.craft-failed")?.Write(("operation", receipt), ("reason", ex.GetBaseException()));
            return Result<string>.Failure(CoreErrorCode.NeedsReconciliation, "未能确认制作结果，请先核对账号仓库。");
        }
        finally { crafting = false; }
    }

    private static bool TryReceipt(string? value, out string input, out string digest)
    {
        input = digest = "";
        if (value == null || value.Length != 129 || value[64] != '/') return false;
        input = value.Substring(0, 64);
        digest = value.Substring(65);
        return input.All(Uri.IsHexDigit) && digest.All(Uri.IsHexDigit);
    }

    // Store immutable bytes before touching the account. An interrupted preparation without
    // a matching account receipt remains inert and can be reused safely on retry.
    private Result<Unit> SaveCraftOriginal(WorkPublication work)
    {
        var opened = files.Open(WorkshopFiles.Crafted, work.Item.Identity.Sha256, true, new JObject());
        if (!opened.IsSuccess) return Result<Unit>.Failure(opened.Error);
        using var file = opened.Value;
        string payload = Convert.ToBase64String(work.Bytes);
        if (file.Revision.Value != 0)
            return IndexedRelease(file.Data).Identity.Equals(work.Item.Identity) && (string?)file.Data["payload"] == payload
                ? Result<Unit>.Success(Unit.Value)
                : Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation, "已有成品原件不完整，暂时无法制作。");
        file.Data["release"] = ResourceCatalog.Encode(work.Item);
        file.Data["payload"] = payload;
        return files.Commit("FreezeCard", file);
    }

    private Result<PublishedResourceRef> InstallCraft(WorkPublication work)
    {
        var reference = work.Item.Identity;
        if (crafted.TryGetValue(reference.Sha256, out var record)) return Result<PublishedResourceRef>.Success(record);
        var result = Project(work, false);
        if (!result.IsSuccess) return Result<PublishedResourceRef>.Failure(result.Error);
        crafted.Add(reference.Sha256, reference);
        return Result<PublishedResourceRef>.Success(reference);
    }

    private Result<PublishedResourceRef> RestoreCraft(string digest)
    {
        if (crafted.TryGetValue(digest, out var record)) return Result<PublishedResourceRef>.Success(record);
        var opened = files.Open(WorkshopFiles.Crafted, digest);
        if (!opened.IsSuccess)
            return Result<PublishedResourceRef>.Failure(CoreErrorCode.SourceUnavailable, "找不到已制作的卡牌原件。");
        using var file = opened.Value;
        var item = IndexedRelease(file.Data);
        if (item.Identity.Sha256 != digest || item.Descriptor.Kind != ResourceKind.AuthoredCard ||
            catalog.ProductVersion(item.Identity.Id.Provider.Value) == null)
            return Result<PublishedResourceRef>.Failure(CoreErrorCode.SourceUnavailable, "卡牌制作来源已变化。");
        var payload = Convert.FromBase64String(WorkFormat.RequiredText(file.Data, "payload"));
        var restored = WorkPublication.Read(item, payload, catalog.ResourceStore.Dependency, StatusSource);
        return restored.IsSuccess ? InstallCraft(restored.Value) : Result<PublishedResourceRef>.Failure(restored.Error);
    }

    private void RestoreCrafts()
    {
        if (warehouse == null || !storage.HasLocalPlayer) return;
        try
        {
            using var batch = catalog.BatchNotifications();
            var originals = new HashSet<string>(StringComparer.Ordinal);
            foreach (var receipt in warehouse.Variables(storage.LocalPlayer.Id).Where(p => p.Key.StartsWith(CraftPrefix, StringComparison.Ordinal)))
            {
                if (TryReceipt(receipt.Value, out _, out var digest)) originals.Add(digest);
                else Diag.For(log, "work.invalid-craft-receipt")?.Write(("operation", receipt.Key));
            }
            foreach (string digest in originals)
            {
                try
                {
                    var restored = RestoreCraft(digest);
                    if (!restored.IsSuccess) Diag.For(log, "work.craft-unavailable")?.Write(("source", digest), ("reason", restored.Error.Message));
                }
                catch (Exception ex) when (Recoverable(ex))
                { Diag.For(log, "work.craft-damaged")?.Write(("source", digest), ("reason", ex.GetBaseException())); }
            }
        }
        catch (Exception ex)
        { Diag.For(log, "work.warehouse-unavailable")?.Write(("reason", ex.GetBaseException())); }
    }

    private void WithdrawCraft(PublishedResourceRef reference)
    {
        string id = WorkFormat.NativeCardId(reference);
        crafted.Remove(reference.Sha256);
        publishedBlueprints.Remove(id);
        projected.Remove(reference);
        if (imageRedirects.Remove(reference, out var redirect)) redirect.Dispose();
        var removed = catalog.WithdrawPrivateCard(reference);
        if (!removed.IsSuccess) Diag.For(log, "work.withdraw-craft-failed")?.Write(("card", id), ("reason", removed.Error.Message));
    }
}
