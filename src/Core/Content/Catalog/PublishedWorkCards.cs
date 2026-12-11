#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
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
        internal bool NativeGame => native is GameContentBoundary;
        internal Version? ProductVersion(string provider) => packages.TryGetValue(provider, out var package) ? package.Version : null;

        internal Result<Unit> ProjectCard(WorkRelease release, WorkCompilation program, string icon, bool admitted)
        {
            string id = release.NativeCardId!;
            var body = release.Content;
            bool selected = program.TargetFor(WorkTrigger.Use) == SimulationTarget.Selected;
            var fields = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Name"] = body.Name, ["Description"] = body.Description,
                ["Expend"] = body.Cost.ToString(CultureInfo.InvariantCulture), ["Rarity"] = body.Rarity.ToString(CultureInfo.InvariantCulture),
                ["Type"] = selected ? "攻击牌" : "技能牌", ["Icon"] = icon,
                ["PackBelong"] = admitted ? "cardpack_1" : WorkFormat.HistoryPack,
                ["InitScript"] = selected ? "self.Vars:set_Item(\"BaseScript\", \"AttackCardItem\");" : "self.Vars:set_Item(\"BaseScript\", \"CommonCardItem\");",
                ["UseScript"] = program.Script(WorkTrigger.Use)
            };
            if (program.Has(WorkTrigger.Draw)) fields["DrawScript"] = program.Script(WorkTrigger.Draw);
            if (program.Has(WorkTrigger.Discard)) fields["DropScript"] = program.Script(WorkTrigger.Discard);
            if (body.Burnout || body.Retain) fields["Tag"]=(body.Burnout?"Burnout,":"")+(body.Retain?"Retain,":"");
            if(body.Note.Length>0)fields["Note"]=body.Note;
            var definition = new ContentDefinition(id, ContentKind.Card, fields);
            var key = (ContentKind.Card, id);
            if (workCards.TryGetValue(id, out var current) && CatalogRules.Equal(current.Value, definition))
                return Result<Unit>.Success(Unit.Value);
            if (current == null && rows.ContainsKey(key))
                return Result<Unit>.Failure(CoreErrorCode.Conflict, "Native card ID already belongs to another definition: " + id);
            var handle = new CatalogHandle(current?.Handle.Lease ?? Guid.NewGuid(), release.Reference.Id.Provider, CatalogDeclarationKind.Definition, id, Next());
            var declaration = new CatalogDeclarations<ContentDefinition>.Entry(id, definition, handle, new HashSet<SessionAccess>());
            return ApplyWorkDeclaration(id, declaration, admitted);
        }

        internal void ClearWorkCards()
        {
            foreach (var id in workCards.Keys.ToArray())
            {
                (native as GameContentBoundary)?.SetHistorical(id, false);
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

        private Result<Unit> ApplyWorkDeclaration(string id, CatalogDeclarations<ContentDefinition>.Entry next, bool admitted)
        {
            bool existed = workCards.TryGetValue(id, out var prior);
            bool wasHistorical = existed && prior!.Value.Fields["PackBelong"] == WorkFormat.HistoryPack;
            var game = native as GameContentBoundary;
            game?.SetHistorical(id, !admitted);
            var result = Apply((ContentKind.Card, id), null, next, overrides.Entries.Where(e => e.Value.NativeId == id));
            if (!result.IsSuccess) { game?.SetHistorical(id, wasHistorical); return result; }
            workCards[id] = next;
            if (existed && wasHistorical == admitted) game?.RefreshWorkListing(id, admitted);
            Changed();
            return result;
        }
    }
}
