#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Aura.Core.Simulation;
using Aura.Core.State.Files;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop
{
    internal sealed partial class WorkshopService
    {
        private readonly SessionAccess storage;
        private readonly WorkshopFiles files;
        private readonly ContentCatalog catalog;
        private readonly IResourceApi resources;
        private readonly IContentApi content;
        private readonly SimulationService simulation;
        private readonly string imageRoot, storageRoot;
        private readonly string exportRoot;
        private readonly string importRoot;
        private long exchangeGeneration;
        private readonly Action<string> log;
        private readonly Dictionary<(string, string), Scheme> schemes = new Dictionary<(string, string), Scheme>();
        private event Action? availabilityChanged;

        internal WorkshopService(string dataRoot, ScopeCatalog scopes, ContentCatalog catalog, SystemFileStore store,
            OperationCoordinator operations, SimulationService simulation, Action<string> log)
        {
            storageRoot = dataRoot;
            catalog.Pictures=new PersonalPictureStore(AtomicFileStore.Resolve(dataRoot,"PersonalPictures"),log);
            this.catalog = catalog; this.simulation = simulation; this.log = log;
            exportRoot = AtomicFileStore.Resolve(dataRoot, "Exports/Workshop");
            importRoot = AtomicFileStore.Resolve(dataRoot, "Imports/Workshop");
            imageRoot = AtomicFileStore.Resolve(dataRoot, "Cache/WorkshopImages");
            storage = new SessionAccess(scopes, "Core.Workshop", "Storage", log);
            files = new WorkshopFiles(storage, store, operations);
            resources = catalog.BindResources(storage);
            content = catalog.Bind(storage);
            catalog.ResourcesChanged += ProjectEffective;
        }

        internal IWorkshopApi Bind(SessionAccess access) => new Api(this, access);
        internal void Close()
        {
            authorChanged?.Invoke(); authorChanged = null;
            detachEmoji?.Invoke(); detachEmoji = null;
            runningBlueprints?.Dispose(); runningBlueprints = null; openingBuffVersion = null;
            sharedCraftSources.Clear();
            publishedBlueprints.Clear();
            crafted.Clear();
            warehouse = null;
            catalog.ResourcesChanged -= ProjectEffective;
            foreach (var redirect in imageRedirects.Values) redirect.Dispose();
            imageRedirects.Clear();
            catalog.ClearWorkCards();
            schemes.Clear();
            availabilityChanged = null;
            storage.Close();
        }

        private sealed class Scheme
        {
            internal readonly string Signature;
            internal readonly WorkNode[] Effects;
            internal readonly Dictionary<SessionAccess, IDisposable> Holders = new Dictionary<SessionAccess, IDisposable>();
            internal Scheme(string signature, WorkNode[] effects) { Signature = signature; Effects = effects; }
        }
        private IReadOnlyList<WorkNode>? Lookup(string id, string version) => id != null && version != null &&
            schemes.TryGetValue((id, version), out var scheme) ? scheme.Effects : null;

        private Result<IDisposable> Register(SessionAccess access, WorkScheme spec)
        {
            if (access.IsTool()) return Result<IDisposable>.Failure(CoreErrorCode.NotAuthorized,"制作工具不能登记提供者方案。");
            if (spec == null || !CatalogRules.Identifier(spec.LocalId) || spec.Version == null || spec.Version.Build < 0 ||
                spec.Effects.Count == 0 || spec.Effects.Count > WorkCompiler.EffectBudget || spec.Effects.Any(n => n == null || !WorkCompiler.BuiltIn(n)))
                return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput, "具名方案需要稳定的 ID、版本和 1–64 个内置效果。");
            var key = (access.Provider + "/" + spec.LocalId, spec.Version.ToString());
            var definitions = spec.Effects.Select((n, i) => new WorkNode { Id = "e" + i,
                Kind = n.Kind, Amount = n.Amount, Target = n.Target }).ToArray();
            string signature = new JArray(definitions.Select(WorkFormat.Node)).ToString(Formatting.None);
            if (!schemes.TryGetValue(key, out var entry)) schemes[key] = entry = new Scheme(signature, definitions);
            if (entry.Signature != signature) return Result<IDisposable>.Failure(CoreErrorCode.Conflict, "同一方案版本已有不同定义。");
            if (!entry.Holders.TryGetValue(access, out var token))
            {
                var lease = new ReleaseAction(() =>
                {
                    entry.Holders.Remove(access);
                    if (entry.Holders.Count == 0) schemes.Remove(key);
                });
                entry.Holders.Add(access, lease); access.OnClose(lease.Dispose); token = lease;
            }
            return Result<IDisposable>.Success(token);
        }

        private sealed partial class Api : IWorkshopApi, IWorkshopTriggerPreview, IWorkshopDescriptionApi
        {
            private readonly WorkshopService owner;
            private readonly SessionAccess access;
            internal Api(WorkshopService owner, SessionAccess access) { this.owner = owner; this.access = access; }
            private Result<T> Run<T>(bool write, Func<Result<T>> action)
            {
                var ready = write ? access.CheckControl() : access.CheckRead(access.Runtime);
                if (!ready.IsSuccess) return Result<T>.Failure(ready.Error);
                try { return action(); }
                catch (Exception ex) when (Recoverable(ex)) { return Result<T>.Failure(CoreErrorCode.InvalidInput, ex.GetBaseException().Message); }
            }
            public Result<IDisposable> RegisterScheme(WorkScheme scheme) => Run(true, () => owner.Register(access, scheme));
            public Result<IReadOnlyList<DraftSummary>> ListDrafts(WorkKind kind) => Run(false, () => owner.ListDrafts(access, kind));
            public Result<WorkDraft> OpenDraft(WorkKind kind, string localId, bool create = false) => Run(false, () => owner.OpenDraft(access, kind, localId, create));
            public Result<WorkDraft> SaveDraft(WorkDraft draft) => Run(true, () => owner.SaveDraft(access, draft));
            public Result<string> DescribeCard(WorkDraft draft) => Run(false, () =>
            {
                var guard = owner.CheckDraft(access, draft,true);
                if (!guard.IsSuccess) return Result<string>.Failure(guard.Error);
                if (draft.Kind != WorkKind.Card) return Result<string>.Failure(CoreErrorCode.InvalidInput, "请选择卡牌作品。");
                var text = draft.Content.UseCustomDescription ? draft.Content.Description : ReadText(draft).Automatic;
                return !string.IsNullOrWhiteSpace(text) && text.Length <= 2048
                    ? Result<string>.Success(text)
                    : Result<string>.Failure(CoreErrorCode.InvalidInput, text.Length > 2048 ? "生成的说明过长，请改用自定义说明。" : "效果尚未完成。");
            });
            public Result<IReadOnlyList<WorkDiagnostic>> ValidateDraft(WorkDraft draft) => Run(false, () =>
            {
                var guard = owner.CheckDraft(access, draft,true);
                return guard.IsSuccess ? Result<IReadOnlyList<WorkDiagnostic>>.Success(owner.Compile(draft).Diagnostics.AsReadOnly()) :
                    Result<IReadOnlyList<WorkDiagnostic>>.Failure(guard.Error);
            });
            public Result<WorkRelease> PublishDraft(WorkDraft draft, Version version) => Run(true, () => owner.Publish(access, draft, version));
            public Result<PublishedResourceRef> PublishDraft(IStagingContext write, WorkDraft draft, Version version) =>
                Run(false, () => owner.StagePublish(access, access, write, draft, version));
            public Result<WorkRelease> ReadRelease(PublishedResourceRef reference) => Run(false, () =>
            {
                var original = owner.Read(reference);
                return original.IsSuccess ? Result<WorkRelease>.Success(original.Value.Release) : Result<WorkRelease>.Failure(original.Error);
            });
            public Result<IReadOnlyList<PublishedResourceRef>> ListAvailable(WorkKind kind) => Run(false, () =>
                Result<IReadOnlyList<PublishedResourceRef>>.Success(owner.available.Where(p => p.Value == kind && (kind!=WorkKind.PixelEmoji || owner.CurrentEmoji(p.Key))).Select(p => p.Key)
                    .OrderBy(p => p.ToString(), StringComparer.Ordinal).ToArray()));
            public Result<IDisposable> ObserveAvailable(Action changed) => Run(false, () =>
            {
                if (changed == null) return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput, "需要作品变化监听器。");
                void Notify()
                {
                    if (!access.IsActive) return;
                    try { using (ExecutionGuard.Restrict(access)) changed(); }
                    catch (Exception ex) { Diag.For(owner.log, "work.observer-failed")?.Write(("provider", access.Provider), ("reason", ex.GetBaseException())); }
                }
                owner.availabilityChanged += Notify;
                var release = new ReleaseAction(() => owner.availabilityChanged -= Notify);
                access.OnClose(release.Dispose);
                return Result<IDisposable>.Success(release);
            });
            public Result<IReadOnlyList<PublishedResourceRef>> ListFavoriteEmojis() => Run(false, () => owner.Favorites(access));
            public Result<Unit> SetFavoriteEmoji(PublishedResourceRef reference, bool favorite) =>
                Run(true, () => owner.SetFavorite(access, reference, favorite));
            public Result<EmojiDelivery> SendEmoji(PublishedResourceRef reference) => Run(true, () => owner.SendEmoji(access, reference));
            public Result<SimulationStep> PreviewCard(WorkDraft draft, BattleSnapshot? snapshot, string? target, IReadOnlyList<string> knownRandomTargets) =>
                PreviewTrigger(draft, WorkTrigger.Use, snapshot, target, knownRandomTargets);
            public Result<SimulationStep> PreviewTrigger(WorkDraft draft, WorkTrigger trigger, BattleSnapshot? snapshot, string? target, IReadOnlyList<string> knownRandomTargets) =>
                Run(false, () =>
                {
                    var guard = owner.CheckDraft(access, draft);
                    if (!guard.IsSuccess) return Result<SimulationStep>.Failure(guard.Error);
                    if (draft.Kind != WorkKind.Card) return Result<SimulationStep>.Failure(CoreErrorCode.InvalidInput, "请选择卡牌草稿。");
                    var program = owner.Compile(draft);
                    if (program.Diagnostics.Count > 0) return Result<SimulationStep>.Failure(CoreErrorCode.InvalidInput, program.Diagnostics[0].Message);
                    return owner.simulation.PreviewWork(access, snapshot, draft, program, trigger, target, knownRandomTargets);
                });
        }

        // Keep native table types out of the preview path, even when Mono resolves method bodies eagerly.
        internal void AttachStatusSource(Func<string,string?> resolve)=>openingBuffVersion=resolve;
        private string? StatusSource(string id) => catalog.NativeGame ? NativeStatusSource(id) : openingBuffVersion?.Invoke(id);
        private string? NativeStatusSource(string id)
        {
            try { return openingBuffVersion?.Invoke(id) ?? catalog.OpeningSource(DataType.Buff, id); }
            catch (InvalidOperationException) { return null; }
        }
        private string? StatusName(string id)
        {
            var entry = content.ResolveNative(ContentKind.Buff, id, storage.Runtime);
            return entry.IsSuccess ? entry.Value.Name : null;
        }
        private WorkCompilation Compile(WorkDraft draft) => WorkCompiler.Compile(draft.Kind, draft.Content, Lookup,
            catalog.ResourceStore.Dependency, StatusSource, StatusName);

        private Result<Unit> CheckDraft(SessionAccess access, WorkDraft draft,bool allowPreview=false)
        {
            if(!allowPreview&&draft?.PreviewOnly==true)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"导入预览仅供查看，请先创建个人副本。");
            if (!access.HasLocalPlayer || draft == null || !CatalogRules.Identifier(draft.LocalId) || !Enum.IsDefined(typeof(WorkKind), draft.Kind) ||
                !WorkFormat.Id(access.Provider, access.LocalPlayer, draft.Kind, draft.LocalId).Equals(draft.Resource))
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "草稿属于另一位作者、提供者或作品。");
            return Result<Unit>.Success(Unit.Value);
        }

        private static bool Recoverable(Exception ex) => ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
            ex is JsonException || ex is InvalidCastException || ex is ArgumentException || ex is InvalidOperationException || ex is FormatException || ex is OverflowException;
    }
}
