#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;
using Aura.Core.Hosting.Modules;
using Aura.Core.Workshop;

namespace Aura.Core.Content.Catalog
{
    internal sealed partial class ContentCatalog
    {
        private readonly Dictionary<string, CatalogDeclarations<ContentDefinition>.Entry> workCards =
            new Dictionary<string, CatalogDeclarations<ContentDefinition>.Entry>(StringComparer.Ordinal);
        // The projection owns a verified, single-frame card drawing. The public API returns a separate
        // decoded release. Keep the original pixels pinned for exact historical IDs, never a Raw: path.
        private readonly Dictionary<string, (PublishedResourceRef Reference, PixelArt Pixels)> workImages = new(StringComparer.Ordinal);
        internal bool HasWorkshopImage(string address) => !closed && !string.IsNullOrEmpty(address) && workImages.ContainsKey(address);
        internal UnityEngine.Texture2D? CreateWorkshopImage(string address) =>
            !closed && !string.IsNullOrEmpty(address) && workImages.TryGetValue(address, out var art)
                ? WorkPixels.Texture(art.Pixels, 0) : null;
        internal PublishedSprite? RecordWorkImage(string address,string card)
        {
            if(closed||!workImages.TryGetValue(address,out var art)||WorkFormat.NativeCardId(art.Reference)!=card)return null;
            var source=art.Reference;
            return new PublishedSprite{Provider=source.Id.Provider.Value,Version=source.Version.ToString(),
                File=source.Id.LocalId,Digest=source.Sha256};
        }
        internal bool MatchesWorkImage(string address,PublishedSprite recorded)=>!closed&&workImages.TryGetValue(address,out var art)&&
            recorded.Provider==art.Reference.Id.Provider.Value&&recorded.File==art.Reference.Id.LocalId&&
            recorded.Version==art.Reference.Version.ToString()&&recorded.Digest==art.Reference.Sha256;

        internal bool NativeGame => native is IGameContentBoundary;
        internal Version? ProductVersion(string provider) => packages.TryGetValue(provider, out var package) ? package.Version : null;

        internal Result<Unit> ProjectCard(WorkPublication publication, bool admitted)
        {
            var release = publication.Release;
            var program = publication.Program;
            string icon = WorkFormat.CardIcon(release);
            string id = release.NativeCardId!;
            var body = release.Content;
            bool selected = program.TargetFor(WorkTrigger.Use) == SimulationTarget.Selected;
            var fields = WorkshopCardFace.Fields(body, selected, id, icon);
            fields.Remove("Id"); // The catalog, not a contributed field, owns the definition's identity.
            fields["PackBelong"] = admitted ? "cardpack_1" : WorkFormat.HistoryPack;
            fields["InitScript"] = selected ? "self.Vars:set_Item(\"BaseScript\", \"AttackCardItem\");" : "self.Vars:set_Item(\"BaseScript\", \"CommonCardItem\");";
            fields["UseScript"] = program.Script(WorkTrigger.Use);
            if (program.Has(WorkTrigger.Draw)) fields["DrawScript"] = program.Script(WorkTrigger.Draw);
            if (program.Has(WorkTrigger.Discard)) fields["DropScript"] = program.Script(WorkTrigger.Discard);
            var definition = new ContentDefinition(id, ContentKind.Card, fields);
            var key = (ContentKind.Card, id);
            if (workCards.TryGetValue(id, out var current) && CatalogRules.Equal(current.Value, definition))
                return Result<Unit>.Success(Unit.Value);
            if (current == null && rows.ContainsKey(key))
                return Result<Unit>.Failure(CoreErrorCode.Conflict, "Native card ID already belongs to another definition: " + id);
            var handle = new CatalogHandle(current?.Handle.Lease ?? Guid.NewGuid(), release.Reference.Id.Provider, CatalogDeclarationKind.Definition, id, Next());
            var declaration = new CatalogDeclarations<ContentDefinition>.Entry(id, definition, handle, new HashSet<SessionAccess>());
            return ApplyWorkDeclaration(id, declaration, admitted, body.Art,release.Reference);
        }

        internal Result<Unit> WithdrawPrivateCard(PublishedResourceRef reference)
        {
            string id = WorkFormat.NativeCardId(reference);
            if (!workCards.TryGetValue(id, out var current)) return Result<Unit>.Success(Unit.Value);
            if (current.Value.Fields["PackBelong"] != WorkFormat.HistoryPack)
                return Result<Unit>.Failure(CoreErrorCode.Conflict, "当前卡牌不是私有成品。");
            var removed = Apply((ContentKind.Card, id), null, null, Array.Empty<CatalogDeclarations<CardTableOverride>.Entry>());
            if (!removed.IsSuccess) return removed;
            (native as IGameContentBoundary)?.SetHistorical(id, false);
            workCards.Remove(id);
            string icon = current.Value.Fields["Icon"];
            if (workImages.TryGetValue(icon, out var artwork) && artwork.Reference.Equals(reference)) workImages.Remove(icon);
            Changed();
            return Result<Unit>.Success(Unit.Value);
        }

        internal void ClearWorkCards()
        {
            workImages.Clear();
            foreach (var id in workCards.Keys.ToArray())
            {
                (native as IGameContentBoundary)?.SetHistorical(id, false);
                var removed = Apply((ContentKind.Card, id), null, null, Array.Empty<CatalogDeclarations<CardTableOverride>.Entry>());
                if (!removed.IsSuccess) Diag.For(log, "work.card-withdraw-failed")?.Write(("id", id), ("reason", removed.Error.Message));
            }
            workCards.Clear();
        }

        internal Result<Unit> SetWorkAdmission(PublishedResourceRef reference, bool admitted)
        {
            string id = WorkFormat.NativeCardId(reference);
            string pack = admitted ? "cardpack_1" : WorkFormat.HistoryPack;
            if (!workCards.TryGetValue(id, out var existing) || existing.Value.Fields["PackBelong"] == pack)
                return Result<Unit>.Success(Unit.Value);
            var fields = existing.Value.Fields.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            fields["PackBelong"] = pack;
            var definition = new ContentDefinition(id, ContentKind.Card, fields);
            var next = new CatalogDeclarations<ContentDefinition>.Entry(id, definition, existing.Handle, existing.Holders);
            return ApplyWorkDeclaration(id, next, admitted);
        }

        private Result<Unit> ApplyWorkDeclaration(string id, CatalogDeclarations<ContentDefinition>.Entry next, bool admitted,
            PixelArt? illustration = null,PublishedResourceRef reference=default)
        {
            bool existed = workCards.TryGetValue(id, out var prior);
            bool wasHistorical = existed && prior!.Value.Fields["PackBelong"] == WorkFormat.HistoryPack;
            var game = native as IGameContentBoundary;
            game?.SetHistorical(id, !admitted);
            var result = Apply((ContentKind.Card, id), null, next, overrides.Entries.Where(e => e.Value.NativeId == id),workshop:true);
            if (!result.IsSuccess) { game?.SetHistorical(id, wasHistorical); return result; }
            workCards[id] = next;
            if (illustration != null) workImages[next.Value.Fields["Icon"]] = (reference,illustration);
            if (existed && wasHistorical == admitted) game?.RefreshWorkListing(id, admitted);
            Changed();
            return result;
        }
    }
}
