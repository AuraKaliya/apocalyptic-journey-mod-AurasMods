#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Content.Resources;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;

namespace Aura.Core.Content.Catalog
{
    internal sealed partial class ContentCatalog
    {
        private sealed class Row
        {
            internal readonly DefinitionId Id;
            internal readonly ContentSource Source;
            internal readonly string? NativeId;
            internal readonly Version? PackageVersion;
            internal readonly IReadOnlyDictionary<string,string> Baseline, Effective, Owners;
            internal readonly IReadOnlyList<PublishedResourceRef> Needs;
            internal readonly bool HasNativeBaseline;
            internal Row(DefinitionId id, string? nativeId, ContentSource source, Version? version,
                IReadOnlyDictionary<string,string> baseline, IReadOnlyDictionary<string,string> effective,
                IReadOnlyDictionary<string,string> owners, IReadOnlyList<PublishedResourceRef> needs, bool hasNativeBaseline)
            { Id=id; NativeId=nativeId; Source=source; PackageVersion=version; Baseline=baseline; Effective=effective;
                Owners=owners; Needs=needs; HasNativeBaseline=hasNativeBaseline; }
        }

        private readonly Dictionary<string,ContentPackage> packages = new Dictionary<string,ContentPackage>(StringComparer.Ordinal);
        private readonly Dictionary<(ContentKind,string),NativeDefinition> originals = new Dictionary<(ContentKind,string),NativeDefinition>();
        private ILookup<string,NativeDefinition> cardImages=IndexCardImages(Array.Empty<NativeDefinition>());

        // Only an original, entitled game row can contribute a native illustration.
        // A package can reuse one but cannot designate an unrelated address as game art.
        internal static ILookup<string,NativeDefinition> IndexCardImages(IEnumerable<NativeDefinition> source) =>
            source.Where(n=>n.Kind==ContentKind.Card&&n.Source==ContentSource.Game&&
                n.Fields.TryGetValue("Icon",out var icon)&&icon.StartsWith("Icon/Card/",StringComparison.Ordinal))
                .ToLookup(n=>n.Fields["Icon"],StringComparer.Ordinal);

        internal bool AllowsCardImage(string icon,DlcContent? entitlement) =>
            entitlement!=null&&cardImages[icon].Any(n=>HostContentAccess.Allows(entitlement,n.Id,n.Fields));

        internal bool AllowsProofImage(string icon)=>icon=="Icon/Card/卡面占位"||
            (AllowsCardImage(icon,GameConfigManager.Instance?.Dlc)&&Presentation.Media.NativeMediaSource.Canonical(icon));
        private readonly Dictionary<(ContentKind,string),Row> rows = new Dictionary<(ContentKind,string),Row>();
        private readonly Dictionary<DefinitionId,(ContentKind,string)> identities = new Dictionary<DefinitionId,(ContentKind,string)>();
        private readonly CatalogDeclarations<ContentDefinition> definitions;
        private readonly CatalogDeclarations<CardTableOverride> overrides;
        private readonly ResourceCatalog resources;
        private sealed class Watch
        {
            internal readonly SessionAccess Access;
            internal readonly ContentQuery Query;
            internal readonly Action<ContentList> Send;
            internal Action Release = null!;
            internal Watch(SessionAccess access,ContentQuery query,Action<ContentList> send)
            { Access=access; Query=query; Send=send; }
        }
        private readonly List<Watch> observers = new List<Watch>();
        private readonly Action<string> log;
        private static readonly IReadOnlyDictionary<string,string> Empty = ContentValues.Fields(null);
        private INativeContentBoundary? native;
        private long sequence;
        private Revision revision;
        private bool closed;
        private int batching;
        private bool batchChanged,batchDefinitions;
        internal event Action? ResourcesChanged;
        internal event Action? DefinitionsChanged;

        internal Presentation.Media.MediaResourcePool MediaResources {get;}
        internal ContentCatalog(string dataRoot, Action<string> log)
        {
            this.log = log;
            MediaResources=new Presentation.Media.MediaResourcePool(this,
                ex=>Diag.For(log,"resource.release-failed")?.Write(("reason",ex.GetBaseException())),
                (hit,start)=>Diag.Owner(log)?.Measure(hit?"media.reuse":"media.open",1,Hosting.FrameWork.Elapsed(start)));
            resources = new ResourceCatalog(dataRoot, packages, Next, log, () => { NotifyCatalog(false); ResourcesChanged?.Invoke(); });
            definitions = new CatalogDeclarations<ContentDefinition>(CatalogDeclarationKind.Definition,CatalogRules.Equal,Next,PublishDefinition,log,Changed);
            overrides = new CatalogDeclarations<CardTableOverride>(CatalogDeclarationKind.CardOverride,CatalogRules.Equal,Next,PublishOverride,log,Changed);
        }
        internal void AddPackage(string provider, Version productVersion, string root, IReadOnlyDictionary<string,PublishedFile> files) =>
            packages.Add(provider,new ContentPackage(provider,productVersion,root,files));
        internal string? PackageRoot(string provider) => packages.TryGetValue(provider, out var package) ? package.Root : null;
        internal PublishedFile? TacticalAgent()=>
            packages.TryGetValue(ProviderRoles.Tools,out var package)&&
            package.Files.TryGetValue("Resources/TacticalAgent/Aura.TacticalAgent.exe",out var file)&&
            file.Role=="resource"&&file.Size is >0 and <160*1024*1024?file:null;
        internal byte[] ReadLibrarySearch(string digest)=>ReadSharedGui("librarysearch.bundle",digest);
        internal byte[] ReadCommonControls()=>ReadSharedGui(Aura.Core.Presentation.CommonBindings.BundleName,
            Aura.Core.Presentation.CommonBindings.BundleSha256);
        private byte[] ReadSharedGui(string name,string digest)
        {
            string path="Resources/GUI/"+name;
            foreach(var package in packages.Values.OrderBy(p=>p.Provider,StringComparer.Ordinal))
            {
                if(!ProviderRoles.ShipsSharedGui(package.Provider))continue;
                if(!package.Files.TryGetValue(path,out var file) || file.Role!="resource" ||
                   !string.Equals(file.Digest,digest,StringComparison.OrdinalIgnoreCase))continue;
                try { return file.ReadVerified(); }
                catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                { Diag.For(log, "gui.library.bundle-unavailable")?.Write(("provider", package.Provider), ("reason", ex)); }
            }
            throw new FileNotFoundException("缺少与当前 Core 匹配的共享界面资源",path);
        }
        internal string ReplayEncoder()
        {
            const string folder="Resources/Encoder/win-x64/";
            if(!packages.TryGetValue(ProviderRoles.Tools,out var package))
                throw new FileNotFoundException("当前未安装视频导出组件。");
            // Only the shipped executable and matching shared libraries may be started.
            void Verify(string name,string digest)
            {
                if(!package.Files.TryGetValue(folder+name,out var file)||file.Role!="resource"||
                   !string.Equals(file.Digest,digest,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("回放编码组件不完整，请检查妙妙工具安装。");
                file.ReadVerified();
            }
            Verify("avcodec-63.dll","07fff4c7644cb1eddb4b5a3aaad888d68f9651ebbd50ed13cd69adaf1330bb2a");
            Verify("avfilter-12.dll","91cda04dc01327b1221fe1c047efdfa74e045dcaddc4ad86b25ba7293bb1a43f");
            Verify("avformat-63.dll","c0fba5110f10529ff07fb107960acc3b43ca315ebb93eb49972b02d1f737d152");
            Verify("avutil-61.dll","8ae8f4c8c5975a3d9b3423ca0492268ea4df3be2be5649e2abeb49e7c401aadc");
            Verify("ffmpeg.exe","ce91fcd107e3bf234dd7c895bbe1ae4b275a077299d6cb4b5219f434bb4051a5");
            Verify("ffprobe.exe","0c9a3fa0b5b893d3a6de087b7bd3e738523462e1c3af3571f4e79e6aa2aa6358");
            Verify("swresample-7.dll","1730e8a5b54b33ce0205bbb9c8588ec81e89b6dce44bc305178e957dcdafdef2");
            Verify("swscale-10.dll","2c6cac81912ed847eb52c73a3d329292b7ab3f3a50eb30e6f41d34bf2b29255b");
            return package.Files[folder+"ffmpeg.exe"].FullPath;
        }
        internal byte[] ReadWorldAsset(string provider,string path)
        {
            if(!packages.TryGetValue(provider,out var package)||!package.Files.TryGetValue(path,out var file)||
                file.Role!="resource"||file.Size<=0||file.Size>32*1024*1024||
                !path.EndsWith(".png",StringComparison.OrdinalIgnoreCase)&&
                !(path.StartsWith("Resources/Audio/",StringComparison.Ordinal)&&path.EndsWith(".wav",StringComparison.Ordinal)&&file.Size<=960044))
                throw new InvalidDataException("Missing registered world asset "+provider+"/"+path);
            return resources.ReadPackageOriginal(file);
        }
        internal byte[] ReadArchiveAsset(string provider,string name)
        {
            string path="Resources/GUI/"+name;
            if(!packages.TryGetValue(provider,out var package) || !package.Files.TryGetValue(path,out var file) ||
                file.Role!="resource")throw new InvalidDataException("缺少已登记的档案资源 "+provider+"/"+path);
            return resources.ReadPackageOriginal(file);
        }
        internal void AttachNative() => AttachNative(new GameContentBoundary(log, Changed, id =>
            rows.TryGetValue((ContentKind.Card,id),out var row) ? row.Id.Provider.Value : null, MediaResources));
        internal void AttachNative(INativeContentBoundary boundary)
        {
            native = boundary;
            foreach (var original in boundary.Read(packages.Values))
            {
                var key = (original.Kind,original.Id);
                originals[key] = original;
                var row = Original(original); rows[key] = row; identities[row.Id] = key;
            }
            cardImages=IndexCardImages(originals.Values);
            Changed();
        }
        internal IContentApi Bind(SessionAccess access) => new Session(this,access);
        internal IResourceApi BindResources(SessionAccess access) => resources.Bind(access);
        internal ResourceCatalog ResourceStore => resources;
        internal void SetRoomResources(IReadOnlyList<PublishedResource>? effective, IEnumerable<PublishedResourceRef>? roots = null)=>resources.SetRoomResources(effective,roots);
        internal IReadOnlyList<ModuleHealthRow> DiagnosticDependencies(string? provider)
        {
            var affected=new List<ModuleHealthRow>();
            foreach(var row in rows.Values.Where(r=>r.PackageVersion!=null&&r.Needs.Count>0&&(provider==null||r.Id.Provider.Value==provider)))
            {
                PublishedResourceRef? missing=row.Needs.Where(dep=>!resources.Dependency(dep).IsSuccess).Select(dep=>(PublishedResourceRef?)dep).FirstOrDefault();
                if(missing!=null)affected.Add(new ModuleHealthRow(row.Id.Provider.Value,"资源/"+row.Id.LocalId,ModuleHealth.Degraded,
                    "缺少发布依赖 "+missing));
            }
            return affected;
        }
        internal IReadOnlyList<ViewInspection> InspectNative(ScopeRef scope)=>native is IGameContentBoundary game?game.Inspect(scope.Kind,revision.Value):Array.Empty<ViewInspection>();
        internal Revision ResourceRevision => resources.Revision;
        internal PublishedResource? GetPublishedResource(SessionAccess reader,string stableKey,ScopeRef scope)
        {
            if (!ResourceId.TryParse(stableKey,out var id) || !reader.CheckRead(scope).IsSuccess) return null;
            var result=resources.Active(id);
            return result.IsSuccess ? result.Value : null;
        }
        internal ResourceKind? GetNativeResourceKind(SessionAccess reader,string stableKey,ScopeRef scope)
        {
            if(!(native is IGameContentBoundary) || !reader.CheckRead(scope).IsSuccess || !GameMedia.TryResolveAddress(stableKey,out var kind,out var path))return null;
            return (kind==ResourceKind.Image ? (UnityEngine.Object?)Presentation.Media.NativeMediaSource.Sprite(path) :
                Presentation.Media.NativeMediaSource.Clip(path))!=null ? kind : (ResourceKind?)null;
        }
        internal Result<string> ResolveFile(SessionAccess reader, string stableKey, ScopeRef scope)
        {
            var guard = reader.CheckRead(scope);
            if (!guard.IsSuccess) return Result<string>.Failure(guard.Error);
            if(stableKey!=null && stableKey.StartsWith("game:",StringComparison.Ordinal))
                return GetNativeResourceKind(reader,stableKey,scope).HasValue?Result<string>.Success(stableKey):
                    Result<string>.Failure(CoreErrorCode.SourceUnavailable,"The requested game media is unavailable.");
            if (stableKey==null || !ResourceId.TryParse(stableKey,out var id)) return Result<string>.Failure(CoreErrorCode.InvalidInput,"Expected Provider/LocalId.");
            var item = resources.Active(id);
            if (!item.IsSuccess) return Result<string>.Failure(item.Error);
            return resources.PresentationFile(item.Value);
        }
        internal void CloseScope(ScopeRef scope)
        { foreach (var watch in observers.Where(x=>x.Query.Scope.Equals(scope)).ToArray()) watch.Release(); }
        internal void Close()
        {
            if(closed)return;
            closed=true;
            try
            {
                foreach(var watch in observers.ToArray())watch.Release();
                ResourcesChanged=null;DefinitionsChanged=null;
                native?.Close();
            }
            finally { workImages.Clear();MediaResources.Dispose(); }
        }
        private Revision Next() => new Revision(++sequence);
        private void Changed()=>NotifyCatalog(true);
        private void NotifyCatalog(bool definitionsUpdated)
        {
            if (closed) return;
            if (batching > 0) { batchChanged = true; batchDefinitions|=definitionsUpdated; return; }
            revision = Next();
            if(definitionsUpdated)DefinitionsChanged?.Invoke();
            foreach (var observer in observers.ToArray())
            {
                if (!observers.Contains(observer) || !observer.Access.CheckRead(observer.Query.Scope).IsSuccess) continue;
                try { using (ExecutionGuard.Restrict(observer.Access)) observer.Send(Query(observer.Query,false)); }
                catch (Exception ex) { Diag.For(log, "content.observer-failed")?.Write(("provider", observer.Access.Provider), ("reason", ex.GetBaseException())); }
            }
        }
        internal IDisposable BatchNotifications()
        {
            batching++;
            return new ReleaseAction(() => { if (--batching == 0 && batchChanged) { bool definitionsUpdated=batchDefinitions;batchDefinitions=batchChanged=false;NotifyCatalog(definitionsUpdated); } });
        }

        private Row Original(NativeDefinition n) => new Row(new DefinitionId(new ProviderId(n.Provider),n.Kind,n.Id),
            n.Id,n.Source,packages.TryGetValue(n.Provider,out var pkg) ? pkg.Version : null,n.Fields,n.Fields,Empty,
            Array.Empty<PublishedResourceRef>(),true);
        private (ContentKind,string) Key(string provider, ContentDefinition d)
        {
            var folder = packages.TryGetValue(provider,out var package) ? package.Folder : provider;
            if (d.PackageRow != null) return (d.Kind, folder + "_" + d.PackageRow.FileStem + "_" + d.PackageRow.RowId.Replace("*",""));
            if (d.Kind == ContentKind.Card) return (d.Kind,folder + "_CoreContent_" + d.LocalId);
            return (d.Kind,provider + "/" + d.LocalId);
        }

        private Result<Unit> PublishDefinition(CatalogDeclarations<ContentDefinition>.Entry? old, CatalogDeclarations<ContentDefinition>.Entry? change)
        {
            var entry = change ?? old!;
            string provider = entry.Handle.Provider.Value;
            if (entry.Value.PackageRow != null && (!CatalogRules.Identifier(entry.Value.PackageRow.FileStem) ||
                !CatalogRules.Identifier(entry.Value.PackageRow.RowId?.Replace("*",""))))
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Invalid native table row.");
            var key = Key(provider,entry.Value);
            if (old != null && change != null && !Key(provider,old.Value).Equals(key))
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Changing a native row identity requires a separate definition.");
            originals.TryGetValue(key,out var original);
            if (change != null)
            {
                var def = change.Value;
                if (!Enum.IsDefined(typeof(ContentKind),def.Kind) || !packages.ContainsKey(provider))
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Invalid content kind or unknown provider.");
                if (def.PackageRow != null)
                {
                    if (original == null || original.Source != ContentSource.Package || original.Provider != provider)
                        return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The verified package has no matching native row: " + key.Item2);
                }
                else if (original != null) return Result<Unit>.Failure(CoreErrorCode.Conflict,"Managed native ID already exists: " + key.Item2);
                if (definitions.Entries.Any(e => e.Key != change.Key && Key(e.Handle.Provider.Value,e.Value).Equals(key)))
                    return Result<Unit>.Failure(CoreErrorCode.Conflict,"Another definition already maps to " + key.Item2);
                if (identities.TryGetValue(new DefinitionId(entry.Handle.Provider,def.Kind,def.LocalId),out var assigned) && !assigned.Equals(key))
                    return Result<Unit>.Failure(CoreErrorCode.Conflict,"A different native row already has this catalog identity.");
                var valid = Fields(def.Fields);
                if (!valid.IsSuccess) return valid;
                foreach (var dep in def.Requires)
                {
                    var found = resources.Dependency(dep);
                    if (!found.IsSuccess) return Result<Unit>.Failure(found.Error);
                }
            }
            return Apply(key, original, change, overrides.Entries.Where(e => e.Value.NativeId == key.Item2));
        }

        private Result<Unit> PublishOverride(CatalogDeclarations<CardTableOverride>.Entry? old, CatalogDeclarations<CardTableOverride>.Entry? change)
        {
            var entry = change ?? old!;
            string id = entry.Value.NativeId;
            if (string.IsNullOrWhiteSpace(id)) return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Missing native card ID.");
            if (old != null && change != null && old.Value.NativeId != id)
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"A card override cannot change target ID.");
            var key = (ContentKind.Card,id);
            originals.TryGetValue(key,out var orig);
            var def = definitions.Entries.FirstOrDefault(e => Key(e.Handle.Provider.Value,e.Value).Equals(key));
            if (def == null) workCards.TryGetValue(id, out def);
            if (change != null)
            {
                if (orig == null && def == null) return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Card definition is absent: " + id);
                if (change.Value.Fields.Count == 0) return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"A card override needs a field.");
                var valid = Fields(change.Value.Fields);
                if (!valid.IsSuccess) return valid;
            }
            var additions = overrides.Entries.Where(e => e.Value.NativeId == id && e.Key != entry.Key).ToList();
            if (change != null) additions.Add(change);
            return Apply(key,orig,def,additions);
        }

        private static Result<Unit> Fields(IReadOnlyDictionary<string,string> fields)
        {
            foreach (var field in fields)
                if (string.IsNullOrWhiteSpace(field.Key) || field.Value == null || field.Key.Equals("Id",StringComparison.OrdinalIgnoreCase) ||
                    field.Key == "RawData" || field.Key == "InstanceID")
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Invalid or identity-bearing field: " + field.Key);
            return Result<Unit>.Success(Unit.Value);
        }

        private Result<Unit> Apply((ContentKind Kind,string Id) key, NativeDefinition? original, CatalogDeclarations<ContentDefinition>.Entry? def,
            IEnumerable<CatalogDeclarations<CardTableOverride>.Entry> changes, bool workshop=false)
        {
            rows.TryGetValue(key,out var before);
            Row? after = null;
            if (original != null || def != null)
            {
                var baseline = original?.Fields ?? Empty;
                var values = baseline.ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal);
                var owners = new Dictionary<string,string>(StringComparer.Ordinal);
                var writes = changes.Select(e => (e.Handle.Revision.Value,e.Handle.Provider + "/" + e.Handle.LocalId,e.Value.Fields)).ToList();
                if (def != null) writes.Add((def.Handle.Revision.Value,def.Handle.Provider + "/" + def.Handle.LocalId,def.Value.Fields));
                foreach (var write in writes.OrderBy(w => w.Item1))
                    foreach (var field in write.Item3) { values[field.Key] = field.Value; owners[field.Key] = write.Item2; }
                bool hasNative = original != null || key.Kind == ContentKind.Card;
                if (hasNative) values["Id"] = key.Id;
                if (def != null && key.Kind == ContentKind.Card && original == null)
                {
                    foreach (string name in new[] { "Name","Description","Type","Icon","Rarity","Expend" })
                        if (!values.TryGetValue(name,out var v) || string.IsNullOrWhiteSpace(v)) return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Managed card is missing " + name);
                    foreach (string optional in new[] { "Tag","Note","Effects","Action","InitScript","UseScript","DrawScript","DropScript" })
                        if (!values.ContainsKey(optional)) values.Add(optional,"");
                }
                if (key.Kind == ContentKind.Card && writes.Count != 0)
                {
                    if (owners.ContainsKey("Rarity") && !new[] { "1","2","3","4","5","7" }.Contains(values["Rarity"]))
                        return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Unsupported native card rarity.");
                    if (owners.ContainsKey("Expend") && !int.TryParse(values["Expend"],out _))
                        return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Expend must be an integer.");
                }
                var id = def != null ? new DefinitionId(def.Handle.Provider,key.Kind,def.Value.LocalId) :
                    new DefinitionId(new ProviderId(original!.Provider),key.Kind,key.Id);
                after = new Row(id,hasNative ? key.Id : null,original?.Source ?? (workshop || key.Kind==ContentKind.Card && workCards.ContainsKey(key.Id) ? ContentSource.Workshop : ContentSource.Registered),
                    packages.TryGetValue(id.Provider.Value,out var pkg) ? pkg.Version : null,baseline,ContentValues.Fields(values),
                    ContentValues.Fields(owners),def?.Value.Requires ?? Array.Empty<PublishedResourceRef>(),original != null);
            }
            if (native != null && (before?.NativeId != null || after?.NativeId != null) &&
                (before == null || after == null || !CatalogRules.FieldsEqual(before.Effective,after.Effective)))
            {
                var result = native.Apply(key.Kind,key.Id,original?.Fields,before?.Effective,after?.Effective);
                if (!result.IsSuccess) return result;
            }
            if (before != null) identities.Remove(before.Id);
            if (after == null) rows.Remove(key);
            else { rows[key] = after; identities[after.Id] = key; }
            if (original != null)
                identities[new DefinitionId(new ProviderId(original.Provider),key.Kind,key.Id)] = key;
            Diag.For(log, "content.applied")?.Write(
                ("id", key.Id), ("provider", (def?.Handle.Provider.Value ?? original?.Provider ?? "-")), ("revision", (sequence + 1)),
                ("removed", (after == null)));
            return Result<Unit>.Success(Unit.Value);
        }

        private ContentSnapshot Snapshot(Row row, string? locale,HashSet<string>? eligible=null)
        {
            string? missing = null;
            foreach (var dep in row.Needs)
            {
                var checkedDep = resources.Dependency(dep);
                if (!checkedDep.IsSuccess) { missing = dep + " " + checkedDep.Error.Message; break; }
            }
            if (missing == null && row.NativeId != null && native != null && !native.Cached(row.Id.Kind,row.NativeId))
                missing = "Native instance cache is not ready: " + row.NativeId;
            var admission = row.NativeId==null||native==null?((bool?)null,(bool?)null):
                native is IGameContentBoundary game?game.Admission(row.Id.Kind,row.NativeId,row.Effective,eligible):
                native.Admission(row.Id.Kind,row.NativeId,row.Effective);
            return new ContentSnapshot(row.Id,row.NativeId,row.Source,row.PackageVersion,revision,
                string.IsNullOrWhiteSpace(locale) ? native?.Locale ?? "zh-CN" : locale!,row.Baseline,row.Effective,row.Owners,
                missing == null,missing,admission.Item1,admission.Item2,
                row.Id.Kind==ContentKind.CardPack && row.NativeId!=null && native is INativeCardPackSelection packs
                    ? packs.IsLocalPackEnabled(row.NativeId) : null);
        }
        private bool CurrentEntry(Row row) => row.Id.Kind!=ContentKind.Card || row.NativeId == null ||
            !workCards.TryGetValue(row.NativeId, out var work) || work.Value.Fields["PackBelong"] != Workshop.WorkFormat.HistoryPack;

        private ContentList Query(ContentQuery q, bool cards)
        {
            IEnumerable<Row> selected = rows.Values;
            if (q.NativeId == null) selected = selected.Where(CurrentEntry);
            if (cards) selected = selected.Where(x=>x.Id.Kind == ContentKind.Card);
            if (q.Kind.HasValue) selected = selected.Where(x=>x.Id.Kind == q.Kind.Value);
            if (q.Provider.HasValue) selected = selected.Where(x=>x.Id.Provider.Equals(q.Provider.Value));
            if (q.NativeId != null) selected = selected.Where(x=>x.NativeId == q.NativeId);
            if (q.Pack != null) selected = selected.Where(x=>string.Equals(x.Effective.TryGetValue("PackBelong",out var pack) && !string.IsNullOrWhiteSpace(pack) ? pack.Trim() : "cardpack_1", q.Pack,StringComparison.OrdinalIgnoreCase));
            if (q.Type != null) selected = selected.Where(x=>x.Effective.TryGetValue("Type",out var type) && type == q.Type);
            if (q.Rarity != null) selected = selected.Where(x=>x.Effective.TryGetValue("Rarity",out var rarity) && rarity == q.Rarity);
            var ordered=selected.OrderBy(x=>x.Id.ToString(),StringComparer.Ordinal).ToArray();
            var eligible=ordered.Length>1&&(cards||q.Kind==null||q.Kind==ContentKind.Card)&&native is IGameContentBoundary game
                ?game.EligibleCards(ordered.Where(x=>x.Id.Kind==ContentKind.Card&&x.NativeId!=null).Select(x=>x.NativeId!)):null;
            var result=ordered.Select(x=>Snapshot(x,q.Locale,eligible));
            return new ContentList(revision,q.Visible.HasValue ? result.Where(x=>x.IsVisible == q.Visible) : result);
        }

        private sealed class Session : IContentApi, IAdventureContentApi
        {
            private readonly ContentCatalog owner; private readonly SessionAccess access;
            internal Session(ContentCatalog owner, SessionAccess access) { this.owner=owner; this.access=access; }
            public Result<Unit> RegisterAdventureBlessings(IEnumerable<string> permanentBlessings)=>
                access.CheckContentControl() is { IsSuccess:false } denied?denied:owner.AdventureContent.Register(access,permanentBlessings);
            public Result<CatalogHandle> RegisterContent(ContentDefinition definition) => Content(definition,null,null);
            public Result<CatalogHandle> UpdateContent(CatalogHandle handle, Revision expected, ContentDefinition definition) =>
                handle == null ? BadHandle() : Content(definition,handle,expected);
            private Result<CatalogHandle> Content(ContentDefinition definition, CatalogHandle? h, Revision? r) =>
                definition == null ? Result<CatalogHandle>.Failure(CoreErrorCode.InvalidInput,"Missing definition.") :
                owner.definitions.Set(access,definition.Kind + "/" + definition.LocalId,definition.LocalId,definition,h,r);
            public Result<CatalogHandle> SetCardTable(CardTableOverride declaration, Revision? expectedCatalog = null)
            {
                var guard = access.CheckControl();
                if (!guard.IsSuccess) return Result<CatalogHandle>.Failure(guard.Error);
                if (expectedCatalog.HasValue && !expectedCatalog.Value.Equals(owner.revision))
                    return Result<CatalogHandle>.Failure(new CoreError(CoreErrorCode.StaleRevision,"Catalog changed.","revision",owner.revision.Value,null));
                return Override(declaration,null,null);
            }
            public Result<CatalogHandle> UpdateCardOverride(CatalogHandle handle, Revision expected, CardTableOverride replacement) =>
                handle == null ? BadHandle() : Override(replacement,handle,expected);
            private Result<CatalogHandle> Override(CardTableOverride d,CatalogHandle? h,Revision? r) => d == null ?
                Result<CatalogHandle>.Failure(CoreErrorCode.InvalidInput,"Missing card override.") : owner.overrides.Set(access,d.LocalId,d.LocalId,d,h,r);
            private static Result<CatalogHandle> BadHandle() => Result<CatalogHandle>.Failure(CoreErrorCode.InvalidInput,"Missing update handle.");
            public Result<Unit> Unregister(CatalogHandle handle, Revision expected) => handle?.Kind == CatalogDeclarationKind.Definition ?
                owner.definitions.Remove(access,handle,expected) : owner.overrides.Remove(access,handle!,expected);
            public Result<ContentSnapshot> ResolveContent(DefinitionId id, ScopeRef scope, string? locale = null)
            {
                var guard = access.CheckRead(scope);
                if (!guard.IsSuccess) return Result<ContentSnapshot>.Failure(guard.Error);
                if (!owner.identities.TryGetValue(id,out var key)) return Result<ContentSnapshot>.Failure(CoreErrorCode.SourceUnavailable,"Unknown definition: " + id);
                return Result<ContentSnapshot>.Success(owner.Snapshot(owner.rows[key],locale));
            }
            public Result<ContentSnapshot> ResolveNative(ContentKind kind, string nativeId, ScopeRef scope, string? locale = null)
            {
                var guard = access.CheckRead(scope);
                if (!guard.IsSuccess) return Result<ContentSnapshot>.Failure(guard.Error);
                if (string.IsNullOrEmpty(nativeId) || !owner.rows.TryGetValue((kind,nativeId.Replace("*","")),out var row))
                    return Result<ContentSnapshot>.Failure(CoreErrorCode.SourceUnavailable,"Unknown native row: " + nativeId);
                return Result<ContentSnapshot>.Success(owner.Snapshot(row,locale));
            }
            public Result<ContentList> GetCardTable(ContentQuery query) => Read(query,true);
            public Result<ContentList> ListContributions(ContentQuery query) => Read(query,false);
            private Result<ContentList> Read(ContentQuery q,bool cards)
            {
                if (q == null) return Result<ContentList>.Failure(CoreErrorCode.InvalidInput,"Missing query.");
                var guard = access.CheckRead(q.Scope);
                return guard.IsSuccess ? Result<ContentList>.Success(owner.Query(q,cards)) : Result<ContentList>.Failure(guard.Error);
            }
            public Result<IDisposable> Observe(ContentQuery query,Action<ContentList> onChange)
            {
                if (query == null || onChange == null) return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"Missing query or listener.");
                var guard = access.CheckWrite(query.Scope);
                if (!guard.IsSuccess) return Result<IDisposable>.Failure(guard.Error);
                var listener = new Watch(access,query,onChange);
                listener.Release = () => { if (owner.observers.Remove(listener)) access.RemoveCleanup(listener.Release); };
                owner.observers.Add(listener); access.OnClose(listener.Release);
                try { using (ExecutionGuard.Restrict(access)) onChange(owner.Query(query,false)); }
                catch (Exception ex) { listener.Release(); return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,ex.GetBaseException().Message); }
                return Result<IDisposable>.Success(new ReleaseAction(listener.Release));
            }
        }
    }
}
