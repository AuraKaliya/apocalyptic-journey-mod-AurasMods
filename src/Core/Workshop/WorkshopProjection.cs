#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Resources;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using UnityEngine;

namespace Aura.Core.Workshop
{
    internal sealed partial class WorkshopService
    {
        private readonly Dictionary<PublishedResourceRef, WorkKind> available = new Dictionary<PublishedResourceRef, WorkKind>();
        private readonly Dictionary<PublishedResourceRef, CoreError> localFailures = new Dictionary<PublishedResourceRef, CoreError>();
        private readonly HashSet<PublishedResourceRef> projected = new HashSet<PublishedResourceRef>();
        private readonly Dictionary<PublishedResourceRef, WorkshopImageRedirect> imageRedirects = new();
        private bool loadedArchive, projecting, projectAgain;
        private readonly HashSet<PublishedResourceRef> installedExamples=new();
        private long observedWorkRoom;
        private string? currentAuthor;

        private Result<WorkPublication> Read(PublishedResourceRef reference)
        {
            var found = resources.ResolveResource(reference, storage.Runtime);
            if (!found.IsSuccess) return Result<WorkPublication>.Failure(found.Error);
            if (WorkFormat.Example(found.Value))
            {
                var current = catalog.ResourceStore.Active(reference.Id);
                if (!current.IsSuccess || !current.Value.Identity.Equals(reference) || !WorkFormat.Example(current.Value))
                    return Result<WorkPublication>.Failure(CoreErrorCode.SourceUnavailable, "提供者案例已撤回或切换版本。");
            }
            if (found.Value.ByteLength > WorkFormat.MaxBytes) return Result<WorkPublication>.Failure(CoreErrorCode.InvalidInput, "作品原件过大 " + reference);
            var bytes = resources.ReadPublished(reference, storage.Runtime);
            if (!bytes.IsSuccess) return Result<WorkPublication>.Failure(bytes.Error);
            try
            {
                var read=WorkPublication.Read(found.Value,bytes.Value,d=>resources.ResolveResource(d,storage.Runtime),StatusSource);
                if (read.IsSuccess && read.Value.Release.CanCopy)
                    read.Value.Release.CanCopy=catalog.ResourceStore.OwnExample(reference);
                return read;
            }
            catch (Exception ex) when (Recoverable(ex))
            { return Result<WorkPublication>.Failure(new CoreError(CoreErrorCode.InvalidInput, ex.GetBaseException().Message, "work", null, new[] { reference.ToString() })); }
        }

        private void RestoreAuthorIndex(ICollection<PublishedResource> owned)
        {
            var opened = files.Open(WorkshopFiles.Index, "library");
            if (opened.IsSuccess)
            {
                using var index = opened.Value;
                foreach (var row in Entries(index, "releases").Properties())
                {
                    try
                    {
                        var item = IndexedRelease(row.Value);
                        if (row.Name != item.Identity.Id + "@" + item.Identity.Version || !WorkFormat.IsWork(item))
                            throw new InvalidDataException("作者索引与作品身份不符。");
                        if (catalog.ProductVersion(item.Identity.Id.Provider.Value) == null) continue;
                        var restored = RestoreOriginal(item, WorkFormat.RequiredText(row.Value, "document"));
                        if (restored.IsSuccess)
                        {
                            if((bool?)row.Value["stopped"]!=true)owned.Add(item);
                        }
                        else
                        {
                            localFailures[item.Identity] = restored.Error;
                            Diag.For(log, "work.original-unavailable")?.Write(("release", item.Identity), ("reason", restored.Error.Message));
                        }
                    }
                    catch (Exception ex) when (Recoverable(ex))
                    { Diag.For(log, "work.index-entry-unavailable")?.Write(("entry", row.Name), ("reason", ex.GetBaseException())); }
                }
            }
            else if (!WorkshopFiles.Missing(opened.Error))
            { Diag.For(log, "work.index-unavailable")?.Write(("reason", opened.Error.Message)); }
        }

        internal void RecoverProfile()
        {
            var owned = new List<PublishedResource>();
            localFailures.Clear();
            string? author = storage.HasLocalPlayer ? storage.LocalPlayer.Id : null;
            if (currentAuthor != author)
            {
                foreach (var reference in crafted.Values.ToArray()) WithdrawCraft(reference);
                exchangeGeneration++;
                authorChanged?.Invoke();
                currentAuthor = author;
                catalog.ResourceStore.SetLocalWorks(Array.Empty<PublishedResource>());
                resetEmojiRoom?.Invoke();
            }
            if (storage.HasLocalPlayer)
            {
                files.Recover();
                try { RestoreAuthorIndex(owned); }
                catch (Exception ex) when (Recoverable(ex))
                { Diag.For(log, "work.index-unavailable")?.Write(("reason", ex.GetBaseException())); }
            }
            if (!loadedArchive)
            {
                // Saves keep a versioned native ID. Rehydrate past editions for exact lookups on restart;
                // their private pack excludes them from the host's current reward and shop candidates.
                foreach (var item in catalog.ResourceStore.ArchivedWorks().Where(r => r.Descriptor.Kind == ResourceKind.AuthoredCard))
                {
                    if (projected.Contains(item.Identity)) continue;
                    var old = Read(item.Identity);
                    if (old.IsSuccess)
                    {
                        var restored = Project(old.Value, false);
                        if (!restored.IsSuccess) Diag.For(log, "work.history-unavailable")?.Write(("release", item.Identity), ("reason", restored.Error.Message));
                    }
                    else Diag.For(log, "work.history-unavailable")?.Write(("release", item.Identity), ("reason", old.Error.Message));
                }
                loadedArchive = true;
            }
            catalog.ResourceStore.SetLocalWorks(owned);
            // A receipt may depend on another work published by this author. Resolve it only
            // after that index is active. An unreadable library still permits independent cards.
            RestoreCrafts();
            ProjectEffective();
        }

        private Result<Unit> RestoreOriginal(PublishedResource item, string document)
        {
            if (document != AtomicFileStore.Key(item.Identity.Id + "@" + item.Identity.Version))
                return Result<Unit>.Failure(CoreErrorCode.Conflict, "原件与作品版本不一致。");
            if (!resources.ResolveResource(item.Identity, storage.Runtime).IsSuccess)
            {
                var opened = files.Open(WorkshopFiles.Original, document);
                if (!opened.IsSuccess) return Result<Unit>.Failure(opened.Error);
                using var original = opened.Value;
                var bytes = Convert.FromBase64String(WorkFormat.RequiredText(original.Data, "payload"));
                var rebuilt = catalog.ResourceStore.StoreRelease(item, bytes);
                if (!rebuilt.IsSuccess) return Result<Unit>.Failure(rebuilt.Error);
            }
            var parsed = Read(item.Identity);
            if (!parsed.IsSuccess) return Result<Unit>.Failure(parsed.Error);
            var slot = catalog.ResourceStore.CheckSlot(item);
            if (!slot.IsSuccess) return slot;
            return item.Descriptor.Kind == ResourceKind.AuthoredCard && !projected.Contains(item.Identity) ?
                Project(parsed.Value, false) : Result<Unit>.Success(Unit.Value);
        }

        private void ProjectEffective()
        {
            if (projecting) { projectAgain = true; return; }
            projecting = true;
            try
            {
                do
                {
                    projectAgain = false;
                    using var batch = catalog.BatchNotifications();
                    var desired = catalog.ResourceStore.EffectiveWorks().ToDictionary(r => r.Identity.Id);
                    var previous = available.Keys.ToDictionary(r => r.Id);
                    foreach (var id in previous.Keys.Union(desired.Keys))
                    {
                        bool had = previous.TryGetValue(id, out var prior);
                        if (!desired.TryGetValue(id, out var item))
                        {
                            var retired = catalog.SetWorkAdmission(prior, false);
                            if (retired.IsSuccess) available.Remove(prior);
                            else Diag.For(log, "work.withdraw-pending")?.Write(("release", prior), ("reason", retired.Error.Message));
                            continue;
                        }
                        var reference = item.Identity;
                        var current = catalog.ResourceStore.Active(id);
                        if (!current.IsSuccess)
                        {
                            if (had && (!catalog.ResourceStore.Dependency(prior).IsSuccess||catalog.ResourceStore.HasWorkRoom&&!catalog.ResourceStore.IsVerifiedRoomRoot(prior)) && catalog.SetWorkAdmission(prior, false).IsSuccess)
                                available.Remove(prior);
                            localFailures[reference] = current.Error;
                            continue;
                        }
                        if (had && prior.Equals(reference)) { localFailures.Remove(reference); continue; }
                        var parsed = Read(reference);
                        var ready = parsed.IsSuccess ? Project(parsed.Value, false) : Result<Unit>.Failure(parsed.Error);
                        if (ready.IsSuccess && had) ready = catalog.SetWorkAdmission(prior, false);
                        if (ready.IsSuccess) ready = catalog.SetWorkAdmission(reference, parsed.Value.Release.Policy.InPool);
                        if (!ready.IsSuccess)
                        {
                            if (had)
                            {
                                var previousVersion=Read(prior);
                                bool eligible=previousVersion.IsSuccess&&(!catalog.ResourceStore.HasWorkRoom||catalog.ResourceStore.IsVerifiedRoomRoot(prior));
                                var restored = catalog.SetWorkAdmission(prior, eligible&&previousVersion.Value.Release.Policy.InPool);
                                if(restored.IsSuccess&&!eligible)available.Remove(prior);
                                if (!restored.IsSuccess) Diag.For(log, "work.admission-unresolved")?.Write(("release", prior), ("reason", restored.Error.Message));
                            }
                            localFailures[reference] = ready.Error;
                            Diag.For(log, "work.projection-rejected")?.Write(("release", reference), ("reason", ready.Error.Message));
                            continue;
                        }
                        if (had) available.Remove(prior);
                        available[reference] = parsed.Value.Release.Kind;
                        if (parsed.Value.Program.Blueprint != null) IndexSharedCraft(parsed.Value);
                        localFailures.Remove(reference);
                    }
                    var templates = catalog.ResourceStore.Templates().Select(r=>r.Identity).ToArray();
                    bool templatesChanged = !templateRefs.SequenceEqual(templates);
                    templateRefs = templates;
                    var local=desired.Values.Where(r=>WorkFormat.Example(r)&&catalog.ResourceStore.OwnExample(r.Identity))
                        .Select(r=>r.Identity).ToArray();
                    bool grantsChanged=!installedExamples.SetEquals(local);
                    if(grantsChanged){installedExamples.Clear();installedExamples.UnionWith(local);}
                    if (grantsChanged||templatesChanged||observedWorkRoom!=catalog.ResourceStore.RoomEpoch||previous.Count != available.Count || previous.Values.Any(r => !available.ContainsKey(r)))
                    {
                        observedWorkRoom=catalog.ResourceStore.RoomEpoch;
                        foreach (var pair in sharedCraftSources.ToArray())
                            if (!available.ContainsKey(pair.Value.Item.Identity)) sharedCraftSources.Remove(pair.Key);
                        invalidateEmojiTiles?.Invoke();
                        availabilityChanged?.Invoke();
                    }
                } while (projectAgain);
            }
            finally { projecting = false; }
        }

        private Result<Unit> ValidateGameIcon(WorkPublication publication)
        {
            var value = publication.Release;
            if (catalog.NativeGame && value.Kind == WorkKind.Card && value.Content.Art == null)
            {
                if(!catalog.AllowsProofImage(value.Content.GameIcon))
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"找不到可用的卡面，请重新选择。");
                return ReadGameIcon(value.Content.GameIcon, _ => Unit.Value);
            }
            return Result<Unit>.Success(Unit.Value);
        }

        private Result<Unit> Project(WorkPublication publication, bool current)
        {
            if (publication.Release.Kind != WorkKind.Card) return Result<Unit>.Success(Unit.Value);
            var valid = ValidateGameIcon(publication);
            if (!valid.IsSuccess) return valid;
            WorkshopImageRedirect? pending = null;
            if (publication.Release.Content.Art is PixelArt art)
            {
                if (catalog.NativeGame)
                {
                    try
                    {
                        string image = AtomicFileStore.Resolve(imageRoot, publication.Item.Identity.Sha256 + ".png");
                        if (!projected.Contains(publication.Item.Identity) || !File.Exists(image))
                        {
                            var texture = WorkPixels.Texture(art, 0);
                            try { AtomicFileStore.Write(image, texture.EncodeToPNG()); }
                            finally { UnityEngine.Object.Destroy(texture); }
                        }
                        if (!imageRedirects.TryGetValue(publication.Item.Identity, out var held) || !held.Current)
                            pending = new WorkshopImageRedirect(WorkFormat.CardIcon(publication.Release), image);
                    }
                    catch (Exception ex) when (Recoverable(ex))
                    { return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "卡图无法载入 " + ex.GetBaseException().Message); }
                }
            }
            try
            {
                var ready = catalog.ProjectCard(publication, current);
                if (!ready.IsSuccess) return ready;
                projected.Add(publication.Item.Identity);
                if (publication.Program.Blueprint != null)
                    publishedBlueprints[publication.Release.NativeCardId!] = publication;
                if (pending != null)
                {
                    imageRedirects[publication.Item.Identity] = pending;
                    pending = null;
                }
                return ready;
            }
            finally { pending?.Dispose(); }
        }
    }

    internal static class WorkPixels
    {
        internal static Texture2D Texture(PixelArt art, int index)
            => Presentation.PixelTexture.Create(art.Width, art.Height, art.Frames[index].Rgba);
    }
}
