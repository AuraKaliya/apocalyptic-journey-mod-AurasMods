#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Content.Resources
{
    internal sealed class ResourceCatalog
    {
        private readonly IReadOnlyDictionary<string,ContentPackage> packages;
        private readonly string cache;
        private readonly Dictionary<string,PublishedFile> verifiedBlobs=new(StringComparer.Ordinal);
        private readonly Action<string> log;
        private readonly Action changed;
        private readonly CatalogDeclarations<ResourceDescriptor> declarations;
        private readonly Dictionary<ResourceId,PublishedResource> active = new Dictionary<ResourceId,PublishedResource>();
        private Dictionary<ResourceId, PublishedResource> authored = new Dictionary<ResourceId, PublishedResource>();
        private Dictionary<PublishedResourceRef,PublishedResource>? roomReleases;
        private Dictionary<ResourceId,PublishedResource>? roomCurrent;
        internal Revision Revision { get; private set; }
        internal bool HasWorkRoom => roomCurrent!=null;
        internal long RoomEpoch { get; private set; }

        internal ResourceCatalog(string dataRoot, IReadOnlyDictionary<string,ContentPackage> packages, Func<Revision> next, Action<string> log, Action changed)
        {
            cache = AtomicFileStore.Resolve(dataRoot, "Cache/Resources");
            this.packages = packages; this.log = log; this.changed=changed;
            declarations = new CatalogDeclarations<ResourceDescriptor>(CatalogDeclarationKind.Resource,
                (a,b)=>CatalogRules.Equal(a,b)&&SamePresentation(a,b), next, Publish, log, changed);
        }

        internal IResourceApi Bind(SessionAccess access) => new Session(this, access);
        private IEnumerable<PublishedResource> ActiveRoots()=>roomCurrent==null?active.Values.Concat(authored.Values.Where(r=>!active.ContainsKey(r.Identity.Id))):roomCurrent.Values;
        private long spriteRevision=-1;
        private readonly Dictionary<(ProviderId Owner,string Address),List<PublishedResource>> packageSprites=new();

        internal bool PackageFrames(ProviderId provider,string folder)=>
            packages.TryGetValue(provider.Value,out var package)&&package.HasFrameFolder(folder);

        // Resolve a native CSV field only against its own verified package. A room can withdraw an image or
        // change its role, but cannot redirect that package's field to a different file or publication.
        internal PublishedResource? PackageSprite(ProviderId provider,string address,ResourceUse use,string subject)
        {
            if(spriteRevision!=Revision.Value)
            {
                packageSprites.Clear();
                foreach(var item in active.Values)
                {
                    if(item.Descriptor.Kind is not (ResourceKind.Image or ResourceKind.Skin) ||
                        !packages.TryGetValue(item.Identity.Id.Provider.Value,out var package))continue;
                    var path=item.Descriptor.PackagePath;
                    int extension=path.LastIndexOf('.');
                    if(extension>path.LastIndexOf('/'))path=path.Substring(0,extension);
                    var key=(item.Identity.Id.Provider,"Mods/"+package.Folder+"/"+path);
                    if(!packageSprites.TryGetValue(key,out var entries))packageSprites[key]=entries=new();
                    entries.Add(item);
                }
                spriteRevision=Revision.Value;
            }
            if(!packageSprites.TryGetValue((provider,address),out var candidates))return null;
            PublishedResource? found=null;
            foreach(var entry in candidates)
            {
                if(!entry.Descriptor.HasUsage(use,subject))continue;
                var current=Active(entry.Identity.Id);
                if(!current.IsSuccess || !current.Value.Identity.Equals(entry.Identity) ||
                    current.Value.Descriptor.PackagePath!=entry.Descriptor.PackagePath ||
                    !current.Value.Descriptor.HasUsage(use,subject))continue;
                if(found!=null)return null;
                found=current.Value;
            }
            return found;
        }
        // Filter active roots before file checks. A dependency, stored hash or display name is not a candidate.
        internal IEnumerable<PublishedResource> Candidates(ResourceTarget target)=>
            ActiveRoots().Where(r=>r.Descriptor.Supports(target));
        // A remote manifest may withdraw an illustration, but cannot grant local creation
        // permission on behalf of the original provider or substitute a different release.
        internal PublishedResource? RecreationSource(PublishedResourceRef reference)
        {
            if(!active.TryGetValue(reference.Id,out var local)||!local.Identity.Equals(reference)||
                local.Descriptor.Kind!=ResourceKind.Image||
                !local.Descriptor.Usages.Any(u=>u.Use==ResourceUse.CardRecreation&&u.Visibility==ResourceVisibility.Creator))
                return null;
            var current=Active(reference.Id);
            if(!current.IsSuccess||!current.Value.Identity.Equals(reference)||
                current.Value.Descriptor.PackagePath!=local.Descriptor.PackagePath||
                !current.Value.Descriptor.Usages.SequenceEqual(local.Descriptor.Usages))return null;
            return local;
        }
        internal IEnumerable<PublishedResource> RecreationRoots()
        {
            foreach(var root in ActiveRoots())
                if(RecreationSource(root.Identity) is {} item)yield return item;
        }
        // Only explicit, selectable targets appear in the ordinary subject index. A wildcard is not a new subject.
        internal IEnumerable<(string Subject,PublishedResource Resource)> Subjects(ResourceUse use)
        {
            foreach(var item in ActiveRoots().OrderBy(r=>r.Identity.Id.ToString(),StringComparer.Ordinal))
            foreach(var usage in item.Descriptor.Usages)
                if(usage.Use==use&&usage.Visibility==ResourceVisibility.Player&&usage.Subject!="*")
                    yield return (usage.Subject,item);
        }
        private static bool SamePresentation(ResourceDescriptor a,ResourceDescriptor b)=>
            Equals(a.DisplayName,b.DisplayName)&&a.Usages.SequenceEqual(b.Usages);
        // Recording a match describes its effective catalogue, including exact dependency versions selected by the room.
        // The outbound consistency manifest below remains a list of this peer's own publications.
        internal PublishedResourceManifest EffectiveManifest()
        {
            var found=new Dictionary<PublishedResourceRef,PublishedResource>();
            var missing=new Dictionary<ResourceId,CoreError>();
            IEnumerable<ResourceId> roots=roomCurrent==null?active.Keys.Concat(authored.Keys).Distinct():roomCurrent.Keys;
            foreach(var id in roots)
            {
                var root=Active(id);
                if(root.IsSuccess)Visit(root.Value);
                else missing[id]=root.Error;
            }
            void Visit(PublishedResource item)
            {
                if(found.ContainsKey(item.Identity))return;
                found.Add(item.Identity,item);
                foreach(var key in item.Descriptor.Dependencies)
                {
                    var child=Dependency(key);
                    if(child.IsSuccess)Visit(child.Value);
                    else missing[key.Id]=child.Error;
                }
            }
            return new PublishedResourceManifest(Revision,found.Values.ToArray(),missing);
        }
        internal IEnumerable<PublishedResource> EffectiveWorks() => ActiveRoots()
            .Where(item => Workshop.WorkFormat.IsWork(item) ||
                item.Descriptor.Kind == ResourceKind.PixelEmoji && Workshop.WorkFormat.Example(item))
            .OrderBy(r => r.Identity.Id.ToString(), StringComparer.Ordinal);

        // A room can share a playable edition. Only a matching installed declaration grants copying.
        internal bool OwnExample(PublishedResourceRef reference) =>
            active.TryGetValue(reference.Id,out var local) && Workshop.WorkFormat.Example(local) &&
            local.Identity.Equals(reference) && Active(reference.Id) is {IsSuccess:true} current &&
            current.Value.Identity.Equals(reference) && CatalogRules.Equal(local.Descriptor,current.Value.Descriptor);
        internal IEnumerable<PublishedResource> Templates() => active.Values
            .Where(r => r.Descriptor.Kind == ResourceKind.CardTemplate && OwnExample(r.Identity))
            .OrderBy(r => r.Identity.Id.ToString(),StringComparer.Ordinal);

        internal IEnumerable<PublishedResource> ArchivedWorks()
        {
            string folder = AtomicFileStore.Resolve(cache, "Manifests");
            if (!Directory.Exists(folder)) yield break;
            foreach (string path in Directory.EnumerateFiles(folder, "*.json"))
            {
                PublishedResource item;
                try { item = Decode(File.ReadAllText(AtomicFileStore.Resolve(folder, Path.GetFileName(path)))); }
                catch (Exception ex) when (FileError(ex)) { Diag.For(log, "resource.manifest-unreadable")?.Write(("file", Path.GetFileName(path))); continue; }
                if (Workshop.WorkFormat.IsWork(item) && path.Equals(MetadataPath(item.Identity), StringComparison.OrdinalIgnoreCase))
                    yield return item;
            }
        }

        // Authorship is restored only from the current player's committed publication index. Received archives
        // stay addressable by exact reference without being advertised as another member's publications.
        internal void SetLocalWorks(IEnumerable<PublishedResource> releases)
        {
            var current = releases.GroupBy(r => r.Identity.Id).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.Identity.Version).First());
            if (current.Count == authored.Count && current.All(p => authored.TryGetValue(p.Key, out var old) && p.Value.Identity.Equals(old.Identity))) return;
            authored = current;
            Revision = new Revision(Revision.Value + 1);
            changed();
        }
        internal Result<PublishedResource> Active(ResourceId id)
        {
            if(roomCurrent==null)return Local(id);
            return roomCurrent.TryGetValue(id,out var item)?RoomRelease(item.Identity,new HashSet<PublishedResourceRef>()):
                Missing(id.ToString(),"No verified effective resource in this room.");
        }
        // Only an explicitly selected root may stand in for another player's private card.
        // Active alone falls back to local authorship when no room is bound.
        internal bool IsVerifiedRoomRoot(PublishedResourceRef reference) =>
            roomCurrent != null && roomCurrent.TryGetValue(reference.Id, out var root) && root.Identity.Equals(reference) &&
            RoomRelease(reference, new HashSet<PublishedResourceRef>()).IsSuccess;
        internal void SetRoomResources(IReadOnlyList<PublishedResource>? resources, IEnumerable<PublishedResourceRef>? roots = null)
        {
            if(resources==null && roomReleases==null)return;
            var next=resources?.GroupBy(r=>r.Identity).ToDictionary(g=>g.Key,g=>g.First());
            var activeRoots = next == null ? null : (roots == null ? next.Values.AsEnumerable() :
                roots.Where(next.ContainsKey).Select(r => next[r])).GroupBy(r => r.Identity.Id).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.Identity.Version).First());
            if(next!=null && roomReleases!=null && next.Count==roomReleases.Count && next.All(p=>roomReleases.TryGetValue(p.Key,out var prior)&&SamePresentation(prior.Descriptor,p.Value.Descriptor)) &&
                roomCurrent!=null && roomCurrent.Count==activeRoots!.Count && activeRoots.All(p=>roomCurrent.TryGetValue(p.Key,out var old) && old.Identity.Equals(p.Value.Identity)))return;
            if ((roomReleases == null) != (next == null)) RoomEpoch++;
            roomReleases=next;
            roomCurrent=activeRoots;
            Revision=new Revision(Revision.Value+1);changed();
        }
        private Result<PublishedResource> Local(ResourceId id)
        {
            if (!active.TryGetValue(id, out var item) && !authored.TryGetValue(id, out item)) return Missing(id.ToString(), "The source is not active.");
            return CheckSource(item, new HashSet<PublishedResourceRef>());
        }
        internal Result<PublishedResource> Dependency(PublishedResourceRef reference) => roomReleases==null?LiveVersion(reference,new HashSet<PublishedResourceRef>()):
            RoomRelease(reference,new HashSet<PublishedResourceRef>());
        private Result<PublishedResource> RoomRelease(PublishedResourceRef reference,HashSet<PublishedResourceRef> visited)
        {
            if(roomReleases==null || !roomReleases.TryGetValue(reference,out var release))return Missing(reference.ToString(),"Room dependency is unavailable.");
            if(!visited.Add(reference))return Missing(reference.ToString(),"Cyclic room dependency.");
            try
            {
                var found=Stored(reference);
                if(!found.IsSuccess)return found;
                foreach(var dep in release.Descriptor.Dependencies){var child=RoomRelease(dep,visited);if(!child.IsSuccess)return child;}
                return CurrentDeclaration(found.Value,release);
            }
            finally{visited.Remove(reference);}
        }

        private Result<PublishedResource> LiveVersion(PublishedResourceRef reference, HashSet<PublishedResourceRef> path)
        {
            if (!active.TryGetValue(reference.Id, out var item) && !authored.TryGetValue(reference.Id, out item)) return Missing(reference.ToString(), "Dependency source is not active.");
            if (item.Identity.Equals(reference)) return CheckSource(item,path);
            var archived = Stored(reference);
            if (!archived.IsSuccess) return archived;
            foreach (var dep in archived.Value.Descriptor.Dependencies)
            {
                if (!path.Add(reference)) return Missing(reference.ToString(), "Cyclic published dependency.");
                var linked = LiveVersion(dep,path);
                path.Remove(reference);
                if (!linked.IsSuccess) return linked;
            }
            return archived;
        }

        private Result<PublishedResource> CheckSource(PublishedResource item, HashSet<PublishedResourceRef> path)
        {
            if (!path.Add(item.Identity)) return Missing(item.Identity.ToString(), "Cyclic published dependency.");
            var diagnostics=Diag.Owner(log);
            long started=diagnostics?.MetricsEnabled==true?System.Diagnostics.Stopwatch.GetTimestamp():0;
            try
            {
                if (authored.TryGetValue(item.Identity.Id, out var local) && local.Identity.Equals(item.Identity))
                {
                    var retained = Stored(item.Identity);
                    if (!retained.IsSuccess) return retained;
                }
                else
                {
                    var pkg = packages[item.Identity.Id.Provider.Value];
                    var file=pkg.Files[item.Descriptor.PackagePath];
                    if(!StringComparer.OrdinalIgnoreCase.Equals(file.FullPath,AtomicFileStore.Resolve(pkg.Root,item.Descriptor.PackagePath)))
                        return Missing(item.Identity.ToString(),"Resource path changed.");
                    if(!file.VerifySource())started=0;
                    if(!BlobReady(item))return Missing(item.Identity.ToString(),"Registered bytes are missing or damaged.");
                }
                foreach (var dep in item.Descriptor.Dependencies)
                {
                    var result = LiveVersion(dep,path);
                    if (!result.IsSuccess) return result;
                }
                return Result<PublishedResource>.Success(item);
            }
            catch (Exception ex) when (FileError(ex)) { return Missing(item.Identity.ToString(), ex.Message); }
            finally
            {
                path.Remove(item.Identity);
                if(started!=0)diagnostics!.Measure("resource.verify",1,(System.Diagnostics.Stopwatch.GetTimestamp()-started)*1000d/System.Diagnostics.Stopwatch.Frequency);
            }
        }

        private Result<Unit> Publish(CatalogDeclarations<ResourceDescriptor>.Entry? old, CatalogDeclarations<ResourceDescriptor>.Entry? next)
        {
            var entry = next ?? old!;
            var id = new ResourceId(entry.Handle.Provider, entry.Handle.LocalId);
            if (next == null)
            {
                active.Remove(id); Changed(id,"removed");
                return Result<Unit>.Success(Unit.Value);
            }
            if (authored.ContainsKey(id)) return Result<Unit>.Failure(CoreErrorCode.Conflict, "An author's publication already owns " + id);
            var d = next.Value;
            if (d.PackagePath == Workshop.WorkFormat.Prefix + d.LocalId + ".json" && d.LocalId.StartsWith("work.", StringComparison.Ordinal))
                return Result<Unit>.Failure(CoreErrorCode.Conflict, "This identity belongs to the local work publisher.");
            if (d.Version == null || d.Version.Build < 0 || !ValidDigest(d.Sha256) || !Enum.IsDefined(typeof(ResourceKind), d.Kind) ||
                !Enum.IsDefined(typeof(ResourceSyncPolicy), d.Policy) || (d.Kind == ResourceKind.AuthoredCard && d.Policy != ResourceSyncPolicy.SyncFromAllMembers))
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Invalid release version, digest, kind or synchronization policy.");
            if (string.IsNullOrWhiteSpace(d.PackagePath) || d.PackagePath.Split('/').Any(part =>
                    (part.Equals("ModData", StringComparison.OrdinalIgnoreCase) || part.Equals("ModsData", StringComparison.OrdinalIgnoreCase)) || part.Equals("Drafts", StringComparison.OrdinalIgnoreCase)) ||
                !packages.TryGetValue(id.Provider.Value, out var pkg) || !pkg.Files.TryGetValue(d.PackagePath, out var file) || file.Role != "resource")
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "The verified release contains no resource at " + d.PackagePath);
            if (!string.Equals(file.Digest, d.Sha256, StringComparison.OrdinalIgnoreCase))
                return Result<Unit>.Failure(CoreErrorCode.Conflict, "Resource digest differs from its release file: " + d.PackagePath);
            var reference = new PublishedResourceRef(id,d.Version,d.Sha256);
            foreach (var dep in d.Dependencies)
            {
                if (!ValidReference(dep) || dep.Equals(reference))
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Invalid or cyclic dependency: " + dep);
                var linked = LiveVersion(dep,new HashSet<PublishedResourceRef>());
                if (!linked.IsSuccess) return Result<Unit>.Failure(linked.Error);
            }
            try
            {
                var item = new PublishedResource(reference,d,file.Size,pkg.Version);
                string source = AtomicFileStore.Resolve(pkg.Root,d.PackagePath);
                file.VerifySource();
                if (d.Kind == ResourceKind.CardTemplate || d.PackagePath.StartsWith("Resources/Workshop/",StringComparison.Ordinal))
                {
                    if (!Workshop.WorkFormat.Example(item) || item.ByteLength > Workshop.WorkFormat.MaxBytes)
                        return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"工坊案例的身份、类型、大小或同步策略无效。");
                    var bytes = file.ReadVerified();
                    if (d.Kind == ResourceKind.CardTemplate) Workshop.WorkshopService.ParseTemplate(item,bytes);
                    else
                    {
                        var parsed = Workshop.WorkPublication.Read(item,bytes,Dependency);
                        if (!parsed.IsSuccess) return Result<Unit>.Failure(parsed.Error);
                    }
                }
                // On a warm start the content-addressed release is already
                // present. Do not allocate a second copy of every texture,
                // music track and model on the game thread.
                var saved = BlobReady(item) ? RegisterMetadata(item) : StoreRelease(item, File.ReadAllBytes(source));
                if (!saved.IsSuccess) return Result<Unit>.Failure(saved.Error);
                active[id] = saved.Value; Changed(id,"published");
                return Result<Unit>.Success(Unit.Value);
            }
            catch (Exception ex) when (FileError(ex)) { return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, ex.Message); }
        }

        internal Result<PublishedResource> StoreRelease(PublishedResource item, byte[] bytes)
        {
            try
            {
                var reference = item.Identity;
                if (!ValidReference(reference) || bytes.LongLength != item.ByteLength || AtomicFileStore.Digest(bytes) != reference.Sha256)
                    return Result<PublishedResource>.Failure(CoreErrorCode.Conflict, "Release bytes changed: " + reference);
                string blob = BlobPath(item);
                if (!File.Exists(blob)) InstallOnce(blob, bytes,reference.Sha256);
                else if(!BlobReady(item))AtomicFileStore.Write(blob, bytes);
                if(!BlobReady(item))return Missing(reference.ToString(),"Failed to verify the stored release.");
                return RegisterMetadata(item);
            }
            catch (Exception ex) when (FileError(ex)) { return Missing(item.Identity.ToString(), ex.Message); }
        }

        private bool BlobReady(PublishedResource item)
        {
            string path=BlobPath(item);
            if(!File.Exists(path))return false;
            if(!verifiedBlobs.TryGetValue(path,out var proof))
                verifiedBlobs.Add(path,proof=new PublishedFile(path,"resource",item.ByteLength,item.Identity.Sha256));
            if(proof.Size!=item.ByteLength || proof.Digest!=item.Identity.Sha256)return false;
            try { proof.VerifySource();return true; }
            catch(InvalidDataException){verifiedBlobs.Remove(path);return false;}
        }

        private Result<PublishedResource> RegisterMetadata(PublishedResource item)
        {
            var reference=item.Identity;
            try
            {
                string metadata = MetadataPath(reference);
                if (InstallOnce(metadata, AtomicFileStore.Utf8(Encode(item).ToString(Formatting.None))))
                    return Result<PublishedResource>.Success(item);
                var existing = Decode(File.ReadAllText(metadata));
                if (!existing.Identity.Equals(reference) || existing.ByteLength != item.ByteLength ||
                    !CatalogRules.Equal(existing.Descriptor, item.Descriptor))
                    return Result<PublishedResource>.Failure(CoreErrorCode.Conflict, "Release identity/version already has another descriptor: " + reference.Id + "@" + reference.Version);
                return CurrentDeclaration(existing,item);
            }
            catch (Exception ex) when (FileError(ex)) { return Missing(item.Identity.ToString(), ex.Message); }
        }

        // Names and uses belong to the active declaration. Preserve the first publisher and exact stored bytes.
        private static Result<PublishedResource> CurrentDeclaration(PublishedResource stored,PublishedResource current)
        {
            if(SamePresentation(stored.Descriptor,current.Descriptor))return Result<PublishedResource>.Success(stored);
            return Result<PublishedResource>.Success(new PublishedResource(stored.Identity,current.Descriptor,stored.ByteLength,stored.ProviderVersion));
        }

        internal Result<Unit> CheckSlot(PublishedResource item)
        {
            if (active.ContainsKey(item.Identity.Id)) return Result<Unit>.Failure(CoreErrorCode.Conflict, "该资源身份已由包声明占用 " + item.Identity.Id);
            try
            {
                string metadata = MetadataPath(item.Identity);
                if (!File.Exists(metadata)) return Result<Unit>.Success(Unit.Value);
                var existing = Decode(File.ReadAllText(metadata));
                return existing.Identity.Equals(item.Identity) && existing.ByteLength == item.ByteLength && CatalogRules.Equal(existing.Descriptor, item.Descriptor)
                    ? Result<Unit>.Success(Unit.Value) : Result<Unit>.Failure(CoreErrorCode.Conflict, "相同身份和版本已有不同原件 " + existing.Identity);
            }
            catch (Exception ex) when (FileError(ex)) { return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation, ex.Message); }
        }

        private void Changed(ResourceId id, string state)
        { Revision = new Revision(Revision.Value + 1); Diag.For(log, "resource." + state)?.Write(("provider",id.Provider), ("id", id), ("revision", Revision)); }

        private Result<PublishedResource> Stored(PublishedResourceRef reference)
        {
            if (!ValidReference(reference)) return Result<PublishedResource>.Failure(CoreErrorCode.InvalidInput, "Invalid exact resource reference.");
            try
            {
                var item = Decode(File.ReadAllText(MetadataPath(reference)));
                if (!item.Identity.Equals(reference)) return Missing(reference.ToString(), "The requested release digest is absent.");
                if (!BlobReady(item))
                    return Missing(reference.ToString(), "Archived bytes are missing or damaged.");
                return Result<PublishedResource>.Success(item);
            }
            catch (Exception ex) when (FileError(ex)) { return Missing(reference.ToString(), ex.Message); }
        }

        private string MetadataPath(PublishedResourceRef r) => AtomicFileStore.Resolve(cache, "Manifests/" + AtomicFileStore.Key(r.Id + "@" + r.Version) + ".json");
        internal static bool InstallOnce(string target,byte[] bytes,string? knownDigest=null)
        {
            if (File.Exists(target)) return false;
            string directory=Path.GetDirectoryName(target)!;
            Directory.CreateDirectory(directory);
            string candidate=Path.Combine(directory,"."+Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                using (var output=new FileStream(candidate,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                { output.Write(bytes,0,bytes.Length); output.Flush(true); }
                if (AtomicFileStore.Fingerprint(candidate) != (knownDigest??AtomicFileStore.Digest(bytes)))
                    throw new IOException("Staged published bytes differed from their input.");
                try { File.Move(candidate,target); return true; }
                catch (IOException) when (File.Exists(target)) { return false; }
            }
            finally { if (File.Exists(candidate)) File.Delete(candidate); }
        }
        // A queued Unity load must keep the same bytes and file type even if the package updates before decoding completes.
        private string BlobPath(PublishedResource r) => AtomicFileStore.Resolve(cache,
            "Blobs/" + r.Identity.Sha256 + Path.GetExtension(r.Descriptor.PackagePath).ToLowerInvariant());

        // Native tables and private package dependencies have no public resource ID.
        // Their caller verifies purpose and package ownership before capturing this immutable input.
        // Never add them to ActiveRoots or advertise them to another room.
        internal byte[] ReadPackageOriginal(PublishedFile original)
        {
            if(!ValidDigest(original.Digest)||original.Role!="resource")
                throw new InvalidDataException("Invalid package resource proof.");
            var path=AtomicFileStore.Resolve(cache,"Blobs/"+original.Digest.ToLowerInvariant()+
                Path.GetExtension(original.FullPath).ToLowerInvariant());
            var saved=new PublishedFile(path,"resource",original.Size,original.Digest);
            original.VerifySource();
            try { if(File.Exists(path))return saved.ReadVerified(); }
            catch(InvalidDataException) { /* Repair only from this accepted package below. */ }
            var bytes=original.ReadVerified();
            if(!InstallOnce(path,bytes,original.Digest.ToLowerInvariant()))
            {
                try { return saved.ReadVerified(); }
                catch(InvalidDataException) { AtomicFileStore.Write(path,bytes); }
            }
            return saved.ReadVerified();
        }

        // Capture identities on the host thread. Large presentation files are read and verified off-thread
        // without accessing a mutable catalogue. The view checks the resource revision before applying them.
        internal (PublishedResource Item, Func<byte[]> Read) CapturePresentation(PublishedResourceRef id, bool dependency = false)
        {
            var checkedItem=dependency?Dependency(id):Active(id.Id);
            if(!checkedItem.IsSuccess||!checkedItem.Value.Identity.Equals(id))
                throw new InvalidDataException("Missing active presentation file: "+id);
            var item=checkedItem.Value;
            var file=new PublishedFile(BlobPath(item),"resource",item.ByteLength,id.Sha256);
            return (item,file.ReadVerified);
        }

        internal Result<string> PresentationFile(PublishedResource r)
        {
            try
            {
                string path=BlobPath(r);
                return BlobReady(r) ? Result<string>.Success(path) :
                    Result<string>.Failure(CoreErrorCode.SourceUnavailable,"Verified presentation bytes are missing: " + r.Identity);
            }
            catch (Exception ex) when (FileError(ex)) { return Result<string>.Failure(CoreErrorCode.SourceUnavailable,ex.Message); }
        }
        private static bool ValidDigest(string? value) => value != null && value.Length == 64 && value.All(Uri.IsHexDigit);
        private static bool ValidReference(PublishedResourceRef r) => CatalogRules.Identifier(r.Id.Provider.Value) &&
            CatalogRules.Identifier(r.Id.LocalId) && r.Version != null && r.Version.Build >= 0 && ValidDigest(r.Sha256);
        private static bool FileError(Exception ex) => ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
            ex is JsonException || ex is FormatException || ex is OverflowException || ex is InvalidOperationException || ex is KeyNotFoundException || ex is InvalidDataException;
        private static Result<PublishedResource> Missing(string id, string reason) =>
            Result<PublishedResource>.Failure(new CoreError(CoreErrorCode.SourceUnavailable, reason, "resource", null, new[] { id }));

        private static JObject ReferenceJson(PublishedResourceRef r) => new JObject { ["provider"]=r.Id.Provider.Value,
            ["id"]=r.Id.LocalId, ["version"]=r.Version.ToString(), ["sha256"]=r.Sha256 };
        private static string Text(JToken json,string field) =>
            json[field]?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string?)json[field]) ?
                (string)json[field]! : throw new InvalidDataException("Missing published metadata field: " + field);
        private static PublishedResourceRef ReferenceFrom(JToken json) => new PublishedResourceRef(
            new ResourceId(new ProviderId(Text(json,"provider")),Text(json,"id")),Version.Parse(Text(json,"version")),Text(json,"sha256"));
        internal static JObject Encode(PublishedResource r)
        {
            var json = ReferenceJson(r.Identity);
            json["schema"]=1; json["kind"]=r.Descriptor.Kind.ToString(); json["path"]=r.Descriptor.PackagePath;
            json["policy"]=r.Descriptor.Policy.ToString(); json["providerVersion"]=r.ProviderVersion.ToString();
            if(r.Descriptor.DisplayName is {} label)
                json["displayName"]=new JObject{["zh"]=label.Chinese,["zhHant"]=label.Traditional,["en"]=label.English,["ja"]=label.Japanese};
            if(r.Descriptor.Usages.Count!=0)
                json["uses"]=new JArray(r.Descriptor.Usages.Select(u=>new JObject
                    {["use"]=u.Use.ToString(),["subject"]=u.Subject,["visibility"]=u.Visibility.ToString()}));
            json["size"]=r.ByteLength; json["dependencies"]=new JArray(r.Descriptor.Dependencies.Select(ReferenceJson));
            return json;
        }
        internal static PublishedResource Decode(string jsonText)
        {
            var j = JObject.Parse(jsonText);
            if ((int?)j["schema"] != 1 || !(j["dependencies"] is JArray deps)) throw new InvalidDataException("Unsupported published resource metadata.");
            var r = ReferenceFrom(j);
            var d = new ResourceDescriptor(r.Id.LocalId,Enum.Parse<ResourceKind>(Text(j,"kind")),r.Version,Text(j,"path"),
                r.Sha256,Enum.Parse<ResourceSyncPolicy>(Text(j,"policy")),deps.Select(ReferenceFrom));
            if(j["displayName"] is {} name)
            {
                if(name is not JObject)throw new InvalidDataException("Invalid resource display name.");
                d=d.WithDisplayName(new GuiText(Text(name,"zh"),Text(name,"zhHant"),Text(name,"en"),Text(name,"ja")));
            }
            if(j["uses"] is {} uses)
            {
                if(uses is not JArray entries||entries.Count>ResourceDescriptor.MaximumUsages)
                    throw new InvalidDataException("Invalid resource uses.");
                foreach(var item in entries)
                {
                    if(item is not JObject||!Enum.TryParse<ResourceUse>(Text(item,"use"),out var use)||use.ToString()!=Text(item,"use")||
                        !Enum.TryParse<ResourceVisibility>(Text(item,"visibility"),out var visibility)||visibility.ToString()!=Text(item,"visibility"))
                        throw new InvalidDataException("Invalid resource purpose or visibility.");
                    try{d=d.WithUsage(use,Text(item,"subject"),visibility);}
                    catch(ArgumentException ex){throw new InvalidDataException("Incompatible resource purpose.",ex);}
                }
                if(d.Usages.Count!=entries.Count)throw new InvalidDataException("Duplicate resource use.");
            }
            if (!ValidReference(r) || j["size"]?.Type != JTokenType.Integer || (long)j["size"]! < 0)
                throw new InvalidDataException("Invalid archived identity or byte length.");
            return new PublishedResource(r,d,(long)j["size"]!,Version.Parse(Text(j,"providerVersion")));
        }

        private sealed class Session : IResourceApi
        {
            private readonly ResourceCatalog owner; private readonly SessionAccess access;
            internal Session(ResourceCatalog owner, SessionAccess access) { this.owner = owner; this.access = access; }
            public Result<CatalogHandle> RegisterResource(ResourceDescriptor descriptor) => Save(descriptor,null,null);
            public Result<CatalogHandle> UpdateResource(CatalogHandle handle, Revision expected, ResourceDescriptor descriptor) =>
                handle == null ? Result<CatalogHandle>.Failure(CoreErrorCode.InvalidInput,"Missing update handle.") : Save(descriptor,handle,expected);
            private Result<CatalogHandle> Save(ResourceDescriptor descriptor, CatalogHandle? handle, Revision? expected) =>
                descriptor == null ? Result<CatalogHandle>.Failure(CoreErrorCode.InvalidInput,"Missing resource descriptor.") :
                owner.declarations.Set(access,descriptor.LocalId,descriptor.LocalId,descriptor,handle,expected);
            public Result<Unit> Unregister(CatalogHandle handle, Revision expected) => owner.declarations.Remove(access,handle,expected);
            public Result<PublishedResource> ResolveResource(ResourceId id, ScopeRef scope)
            {
                var guard = access.CheckRead(scope);
                return guard.IsSuccess ? owner.Active(id) : Result<PublishedResource>.Failure(guard.Error);
            }
            public Result<PublishedResource> ResolveResource(PublishedResourceRef reference, ScopeRef scope)
            {
                var guard = access.CheckRead(scope);
                return guard.IsSuccess ? owner.Stored(reference) : Result<PublishedResource>.Failure(guard.Error);
            }
            public Result<byte[]> ReadPublished(PublishedResourceRef reference, ScopeRef scope)
            {
                var found = ResolveResource(reference,scope);
                if (!found.IsSuccess) return Result<byte[]>.Failure(found.Error);
                try
                {
                    var bytes = File.ReadAllBytes(owner.BlobPath(found.Value));
                    if (AtomicFileStore.Digest(bytes) != reference.Sha256) return Result<byte[]>.Failure(CoreErrorCode.Conflict,"Archived resource digest changed.");
                    return Result<byte[]>.Success(bytes);
                }
                catch (Exception ex) when (FileError(ex)) { return Result<byte[]>.Failure(CoreErrorCode.SourceUnavailable,ex.Message); }
            }
            public Result<PublishedResourceManifest> GetPublishedManifest(ScopeRef scope)=>
                Manifest(scope,owner.active.Values.Concat(owner.authored.Values),false);
            public Result<PublishedResourceManifest> GetActiveResources(ScopeRef scope)=>Manifest(scope,owner.ActiveRoots());
            public Result<PublishedResourceManifest> GetCandidates(ResourceTarget target,ScopeRef scope)=>
                target==null?Result<PublishedResourceManifest>.Failure(CoreErrorCode.InvalidInput,"Missing resource usage."):
                    Manifest(scope,owner.Candidates(target));
            public Result<PublishedResourceManifest> GetCreativeResources(ResourceKind kind,ScopeRef scope)=>
                !Enum.IsDefined(typeof(ResourceKind),kind)?Result<PublishedResourceManifest>.Failure(CoreErrorCode.InvalidInput,"Invalid asset kind."):
                    Manifest(scope,owner.ActiveRoots().Where(r=>r.Descriptor.Kind==kind&&r.Descriptor.Creative));
            private Result<PublishedResourceManifest> Manifest(ScopeRef scope,IEnumerable<PublishedResource> roots,bool effective=true)
            {
                var guard = access.CheckRead(scope);
                if (!guard.IsSuccess) return Result<PublishedResourceManifest>.Failure(guard.Error);
                var items = new List<PublishedResource>();
                var missing = new Dictionary<ResourceId,CoreError>();
                foreach (var resource in roots.OrderBy(r=>r.Identity.Id.ToString(),StringComparer.Ordinal))
                {
                    var found=effective?owner.Active(resource.Identity.Id):owner.Local(resource.Identity.Id);
                    if (found.IsSuccess) items.Add(found.Value);
                    else missing.Add(resource.Identity.Id,found.Error);
                }
                return Result<PublishedResourceManifest>.Success(new PublishedResourceManifest(owner.Revision,items,missing));
            }
        }
    }
}
