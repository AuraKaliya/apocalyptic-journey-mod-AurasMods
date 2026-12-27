#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.GUI;
using Aura.Core.Content.Resources;
using Aura.Core.Api.Operations;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Aura.Tests;
using static Aura.Tests.ContentTableFixture;

namespace Aura.Content.Tests
{
    public static class ContentContractChecks
    {
        public static void Run(string fixtureRoot)
        {
            Directory.CreateDirectory(fixtureRoot);
            NativeFileConvention(fixtureRoot);
            MoonRewardPool();
            Check(GameContentBoundary.FormatKeywordDescription("({0}){0}/{1}/{tag}/{missing} <color=red>x</color>",
                Fields("DesVal1","7"),Fields("DesVal1","4","DesVal2","9","tag","blue"))=="7/9/blue/{missing} <color=red>x</color>",
                "keyword projection removes parenthesized alternatives, resolves existing initialized and named Vars, preserves missing placeholders and tags");
            PublicationRace(Path.Combine(fixtureRoot,"release-race"),sameBytes:false);
            PublicationRace(Path.Combine(fixtureRoot,"repeated-release"),sameBytes:true);
            var log=new List<string>();
            var world=new ContentCatalog(PlayerDataRoot(fixtureRoot),log.Add);
            var scopes=new ScopeCatalog("catalog-contract",1,log.Add);
            scopes.Released+=world.CloseScope;
            var a=new SessionAccess(scopes,"AtlasA","Main",log.Add);
            var a2=new SessionAccess(scopes,"AtlasA","Second",log.Add);
            var b=new SessionAccess(scopes,"AtlasB","Main",log.Add);
            AddPackage(world,fixtureRoot,"AtlasA","Installed_A","blue","green");
            AddPackage(world,fixtureRoot,"AtlasB","Installed_B","amber","gold");
            var host=new ContentTableFixture();
            world.AttachNative(host);
            var api=world.Bind(a);
            var second=world.Bind(a2);
            var other=world.Bind(b);
            var initial=Ok(api.ResolveNative(ContentKind.Card,"card_3",scopes.Root));
            Check(initial.Name=="原名" && initial.Description=="第一行\n第二行" && initial.IsAvailable && initial.IsVisible==true &&
                initial.EligibleForShopPool==true && initial.Source==ContentSource.Game,"native baseline, locale, cache and admission");
            Check(Ok(api.ResolveNative(ContentKind.Card,"card_3",scopes.Root,"en")).Name=="Original","English translation");
            Check(Ok(api.ResolveNative(ContentKind.Card,"card_3",scopes.Root,"ja")).Name=="","native empty locale stays empty");
            Check(Ok(api.ResolveNative(ContentKind.Card,"card_3",scopes.Root,"ko")).Name=="原名","native missing locale uses fallback");
            var alias=new ContentDefinition("Brush",ContentKind.Card,null,new NativeTableRow("Atlas","Brush"));
            var first=Ok(api.RegisterContent(alias)); var held=Ok(second.RegisterContent(alias));
            Check(first.Revision.Equals(held.Revision),"same provider modules share same declaration");
            Ok(other.RegisterContent(alias));
            var left=Ok(api.ResolveContent(new DefinitionId(a.Provider,ContentKind.Card,"Brush"),scopes.Root));
            var right=Ok(api.ResolveContent(new DefinitionId(b.Provider,ContentKind.Card,"Brush"),scopes.Root));
            Check(left.NativeId=="Installed_A_Atlas_Brush" && right.NativeId=="Installed_B_Atlas_Brush" &&
                left.PackageVersion!.Equals(new Version(1,0,0)) && left.Name==right.Name,"separate stable identities and real installation folder");
            Check(Ok(api.ResolveContent(new DefinitionId(a.Provider,ContentKind.Card,left.NativeId!),scopes.Root)).Id.Equals(left.Id),"canonical native alias survives friendly mapping");
            var copy=Ok(api.GetCardTable(new ContentQuery(scopes.Root,provider:a.Provider))).Rows;
            Check(copy.Count==1 && copy[0].Id.Equals(left.Id),"provider query");
            Reject(other.Unregister(first,first.Revision),CoreErrorCode.NotAuthorized);
            Reject(second.RegisterContent(new ContentDefinition("Brush",ContentKind.Card,Fields("Name","changed"),new NativeTableRow("Atlas","Brush"))),CoreErrorCode.Conflict);
            Reject(api.RegisterContent(new ContentDefinition("Invalid",ContentKind.Card,null,new NativeTableRow("Atlas",null!))),CoreErrorCode.InvalidInput);

            var changeA=new CardTableOverride("Paint", "card_3",Fields("Name","A","Name_en","English A"));
            var paint=Ok(api.SetCardTable(changeA));
            var tied=Ok(second.SetCardTable(changeA));
            Check(paint.Revision.Equals(tied.Revision),"idempotent card override");
            var fixedA=Ok(api.ResolveNative(ContentKind.Card,"card_3",scopes.Root));
            var paintB=Ok(other.SetCardTable(new CardTableOverride("Paint","card_3",Fields("Name","B","Icon","NewArt"))));
            var top=Ok(api.ResolveNative(ContentKind.Card,"card_3",scopes.Root));
            Check(top.Name=="B" && top.FieldSources["Name"]=="AtlasB/Paint" && top.Localize("Name")=="B" &&
                fixedA.Name=="A" && initial.Name=="原名" && top.Baseline["Name"]=="原名","per-field later application and fixed snapshots");
            Check(Ok(api.ResolveNative(ContentKind.Card,"card_3",scopes.Root,"en")).Name=="English A","different fields retain other providers");
            Reject(api.SetCardTable(new CardTableOverride("Old","card_3",Fields("Name","bad")),initial.Revision),CoreErrorCode.StaleRevision);
            var changed=Ok(second.UpdateCardOverride(tied,tied.Revision,new CardTableOverride("Paint","card_3",Fields("Name","A2"))));
            Check(Ok(api.ResolveNative(ContentKind.Card,"card_3",scopes.Root)).Name=="A2","explicit update becomes last application");
            Reject(api.Unregister(paint,paint.Revision),CoreErrorCode.StaleRevision);
            Reject(api.SetCardTable(new CardTableOverride("Bad","card_3",Fields("Id","renamed"))),CoreErrorCode.InvalidInput);
            Reject(api.SetCardTable(new CardTableOverride("BadNumber","card_3",Fields("Expend","bad"))),CoreErrorCode.InvalidInput);
            host.RejectNext=true;
            Reject(api.SetCardTable(new CardTableOverride("Failed","card_3",Fields("Name","no"))),CoreErrorCode.SourceUnavailable);
            Check(Ok(api.ResolveNative(ContentKind.Card,"card_3",scopes.Root)).Name=="A2" && host.Live["card_3"]["Name"]=="A2","native failure preserves catalog and cache");

            var watchScope=Ok(a.OpenInteraction(scopes.Root,a.LocalPlayer,"catalog"));
            int calls=0;
            using(var watch=Ok(api.Observe(new ContentQuery(watchScope,nativeId:"card_3"), snapshot=>
            {
                calls++;
                Check(snapshot.Rows.Count==1,"filtered subscription");
                Reject(other.SetCardTable(new CardTableOverride("Escalate","card_3",Fields("Name","guarded"))),CoreErrorCode.NotAuthorized);
            })))
            {
                Ok(second.Unregister(changed,changed.Revision));
                Check(calls==1,"removing one holder has no change");
                Ok(api.Unregister(changed,changed.Revision));
                Check(calls==2 && Ok(api.ResolveNative(ContentKind.Card,"card_3",scopes.Root)).Name=="B","withdraw exposes prior writer");
                Ok(a.CloseInteraction(watchScope));
                Ok(other.Unregister(paintB,paintB.Revision));
                Check(calls==2 && host.Live["card_3"]["Name"]=="原名","closed view stops receiving and last removal restores native baseline");
                Reject(api.GetCardTable(new ContentQuery(watchScope)),CoreErrorCode.ScopeClosed);
            }
            var generatedFields=Fields("Name","created","Type","技能牌","Description","preview","Icon","Icon/Card/placeholder","Rarity","1","Expend","2");
            var created=Ok(api.RegisterContent(new ContentDefinition("Made",ContentKind.Card,generatedFields)));
            var made=Ok(api.ResolveContent(new DefinitionId(a.Provider,ContentKind.Card,"Made"),scopes.Root));
            Check(made.NativeId=="Installed_A_CoreContent_Made" && host.Live.ContainsKey(made.NativeId!),"managed card publishes into native table");
            Ok(api.Unregister(created,created.Revision));
            Reject(api.ResolveNative(ContentKind.Card,made.NativeId!,scopes.Root),CoreErrorCode.SourceUnavailable);
            Check(!host.Live.ContainsKey(made.NativeId!),"managed card removes its actual row and cache");
            var text=Ok(api.RegisterContent(new ContentDefinition("Label",ContentKind.Text,Fields("Name","文本"))));
            Check(Ok(api.ResolveContent(new DefinitionId(a.Provider,ContentKind.Text,"Label"),scopes.Root)).NativeId==null,"registered non-native metadata");
            Ok(api.Unregister(text,text.Revision));

            var departing=new SessionAccess(scopes,"AtlasA","Departing",log.Add);
            var pending=new CardTableOverride("Retry","card_3",Fields("Name","pending-owner"));
            var prior=Ok(world.Bind(departing).SetCardTable(pending));
            host.RejectNext=true; departing.Close();
            Check(host.Live["card_3"]["Name"]=="pending-owner","failed native withdrawal remains observable");
            var returning=new SessionAccess(scopes,"AtlasA","Returning",log.Add);
            var recovered=Ok(world.Bind(returning).SetCardTable(pending));
            Check(recovered.Revision.Equals(prior.Revision),"equivalent live holder adopts pending declaration");
            Ok(world.Bind(returning).Unregister(recovered,recovered.Revision));
            Check(host.Live["card_3"]["Name"]=="原名","dead holder cannot keep the native overlay after the new holder withdraws");
            Ok(world.Bind(returning).SetCardTable(pending));
            host.RejectNext=true; returning.Close();
            var isolated=Ok(other.SetCardTable(new CardTableOverride("OtherField","card_3",Fields("Icon","after-return"))));
            Check(host.Live["card_3"]["Name"]=="原名" && host.Live["card_3"]["Icon"]=="after-return","later independent write retries pending native withdrawal");
            Ok(other.Unregister(isolated,isolated.Revision));
            CheckResources(world,scopes,a,a2,b,fixtureRoot);
            MediaCandidateChecks.Run(Path.Combine(fixtureRoot,"Presentation"));
            var role=new Dictionary<string,string>{{"Avatar","face"},{"ChoiceIcon","choice"}};
            var profile=new Dictionary<string,string>{{"CharacterImage","profile"}};
            Check(RoleArtwork.Card(role,profile)=="profile"&&RoleArtwork.Snapshot(role,profile)=="face",
                "A role card must honor the profile image before the face. A replay preserves the captured portrait.");
            role["Character"]="character";Check(RoleArtwork.Card(role,profile)=="character","Missing character fallback.");
            role["CareerImage"]="career";Check(RoleArtwork.Card(role,profile)=="career","Career image must win on transformed cards.");
            a2.Close(); a.Close(); b.Close(); world.Close();
            Reject(api.ListContributions(new ContentQuery(scopes.Root)),CoreErrorCode.ScopeClosed);
            Check(log.Any(x=>x.Contains("event=content.applied")) && log.Any(x=>x.Contains("event=resource.published")),"observable ownership logs");
            Console.WriteLine("content checks passed: native IDs, source, scope guards, field composition, immutable snapshots, both resource policies and historical bytes.");
        }

        private static string PlayerDataRoot(string root) =>
            ModuleRound.DataDirectory(new DirectoryInfo(Path.Combine(root,"game_Data","Mods")),true);

        private static readonly string[] PrivatePaths = {
            "ModData/Drafts/private", "ModsData/AuraCore/private.bin", "Resources/mOdDaTa/private.bin", "Resources/Drafts/private.bin"
        };

        private static void CheckResources(ContentCatalog world,ScopeCatalog scopes,SessionAccess a,SessionAccess a2,SessionAccess b,string root)
        {
            var api=world.BindResources(a); var other=world.BindResources(b); var extra=world.BindResources(a2);
            var v1=new Version(1,0,0); var v2=new Version(1,1,0);
            var original=D("Skin",v1,"Resources/skin.bin","blue",ResourceSyncPolicy.SyncFromHost);
            var name=new GuiText("青空","青空","Sky","あおぞら");
            var general=new ResourceTarget(ResourceUse.RoleSkin);
            var hero=new ResourceTarget(ResourceUse.RoleSkin,"hero");
            var blocked=new ResourceTarget(ResourceUse.RoleSkin,"other");
            var blue=original.WithUsage(general).WithUsage(blocked,ResourceVisibility.Internal)
                .WithUsage(ResourceUse.ArchivePortrait,"hero",ResourceVisibility.Creator).WithDisplayName(name);
            Check(!original.Supports(hero)&&blue.Supports(hero)&&blue.Supports(general)&&!blue.Supports(blocked)&&
                !blue.Supports(new ResourceTarget(ResourceUse.ArchivePortrait,"hero"))&&blue.Usages.Count==3&&
                ReferenceEquals(blue,blue.WithUsage(general)),"purpose declarations must be independent, specific and idempotent");
            foreach(Action bad in new Action[]{()=>blue.WithUsage(ResourceUse.Voice),()=>blue.WithUsage(blocked),
                ()=>blue.WithUsage(ResourceUse.RoleSkin,"hero*"),()=>blue.WithUsage((ResourceUse)99)})
            {
                try{bad();throw new InvalidOperationException("Accepted invalid usage or format.");}
                catch(ArgumentException){}
            }
            Check(original.DisplayName==null&&CatalogRules.Equal(original,blue),"captions may not mutate the declaration or alter byte identity");
            foreach(string invalid in new[]{" ",new string('a',161),"A\nB"})
            {
                try{blue.WithDisplayName(new GuiText("甲","甲",invalid,"甲"));throw new InvalidOperationException("Invalid caption was accepted.");}
                catch(ArgumentException){}
            }
            var gold=D("Skin",v1,"Resources/skin.bin","amber",ResourceSyncPolicy.SyncFromAllMembers);
            var aId=new ResourceId(a.Provider,"Skin"); var bId=new ResourceId(b.Provider,"Skin");
            var blueRef=new PublishedResourceRef(aId,v1,blue.Sha256);
            int events=0; world.ResourcesChanged+=()=>events++;
            var h=Ok(api.RegisterResource(blue)); var same=Ok(extra.RegisterResource(blue));
            Check(h.Revision.Equals(same.Revision) && events==1,"resource registration is shared and idempotent");
            var hb=Ok(other.RegisterResource(gold));
            var needs=D("Dependent",v1,"Resources/second.bin","gold",ResourceSyncPolicy.SyncFromAllMembers,blueRef);
            var hd=Ok(other.RegisterResource(needs));
            var manifest=Ok(other.GetPublishedManifest(scopes.Root));
            var active=manifest.Entries.Single(e=>e.Identity.Equals(blueRef));
            var copy=ResourceCatalog.Decode(ResourceCatalog.Encode(active).ToString());
            Check(copy.Descriptor.Usages.SequenceEqual(blue.Usages)&&copy.Descriptor.Supports(hero)&&!copy.Descriptor.Supports(blocked)&&
                Ok(other.GetCandidates(hero,scopes.Root)).Entries.Single().Identity.Equals(blueRef)&&
                !Ok(other.GetCandidates(blocked,scopes.Root)).Entries.Any()&&
                !Ok(other.GetCandidates(new ResourceTarget(ResourceUse.ArchivePortrait,"hero"),scopes.Root)).Entries.Any()&&
                Ok(other.GetCreativeResources(ResourceKind.Skin,scopes.Root)).Entries.Single().Identity.Equals(blueRef),
                "candidates must preserve release purposes, with no implicit access by storage format alone");
            Check(copy.Identity.Equals(blueRef)&&name.Equals(copy.Descriptor.DisplayName)&&GuiControls.ResourceTitle(copy,"ja")=="あおぞら"&&
                GuiControls.ResourceTitle(copy,"en")=="Sky","localized resource caption roundtrip");
            foreach(var plain in new[]{original,original.WithDisplayName(aId.ToString()),original.WithDisplayName(blue.Sha256),original.WithDisplayName(blue.PackagePath)})
            {
                var encoded=ResourceCatalog.Encode(active);
                if(plain.DisplayName==null)encoded.Remove("displayName");
                else encoded["displayName"]!["zh"]=plain.DisplayName.Chinese;
                Check(GuiControls.ResourceTitle(ResourceCatalog.Decode(encoded.ToString()),"zh")=="立绘","fallback printed a storage identifier");
            }
            Check(manifest.Entries.Count==3 && manifest.Entries.Count(x=>x.Descriptor.Policy==ResourceSyncPolicy.SyncFromAllMembers)==2,"only explicit published entries in both policies");
            Check(world.GetPublishedResource(b,"AtlasA/Draft",scopes.Root)==null &&
                Ok(world.ResolveFile(b,"AtlasA/Skin",scopes.Root)).EndsWith(blue.Sha256+".bin",StringComparison.Ordinal) &&
                world.GetPublishedResource(b,"AtlasA/Skin",scopes.Root)?.Descriptor.Kind==ResourceKind.Skin,"verified typed presentation source");
            var bytes=Ok(api.ReadPublished(blueRef,scopes.Root)); bytes[0]=0;
            Check(AtomicFileStore.ReadUtf8(Ok(api.ReadPublished(blueRef,scopes.Root)))=="blue","readonly cached bytes");
            var falseDigest=D("Mismatch",v1,"Resources/skin.bin","wrong",ResourceSyncPolicy.SyncFromHost);
            Reject(api.RegisterResource(falseDigest),CoreErrorCode.Conflict);
            foreach(var path in PrivatePaths)
                Reject(api.RegisterResource(D("Private",v1,path,"blue",ResourceSyncPolicy.SyncFromHost)),CoreErrorCode.SourceUnavailable);
            Reject(api.RegisterResource(D("Entry",v1,"Scripts/Entry.dll","blue",ResourceSyncPolicy.SyncFromHost)),CoreErrorCode.SourceUnavailable);
            Reject(api.RegisterResource(new ResourceDescriptor("Work",ResourceKind.AuthoredCard,v1,"Resources/skin.bin",blue.Sha256,ResourceSyncPolicy.SyncFromHost)),CoreErrorCode.InvalidInput);
            var absent=new PublishedResourceRef(aId,new Version(9,0,0),blue.Sha256);
            var failure=api.RegisterResource(D("Unresolved",v1,"Resources/second.bin","green",ResourceSyncPolicy.SyncFromHost,absent));
            Reject(failure,CoreErrorCode.SourceUnavailable);
            Check(failure.Error.RelatedIds.Contains(absent.ToString()),"dependency failure identifies exact missing release");
            var pinnedFile=Ok(world.ResolveFile(a,"AtlasA/Skin",scopes.Root));
            var shared=Path.Combine(root,"game_Data","ModsData","AuraCore","Cache","Resources");
            Check(pinnedFile==Path.Combine(shared,"Blobs",blue.Sha256+".bin") &&
                Directory.EnumerateFiles(Path.Combine(shared,"Manifests"),"*.json").Any() &&
                Ok(other.ResolveResource(aId,scopes.Root)).Identity.Equals(blueRef) &&
                AtomicFileStore.ReadUtf8(Ok(other.ReadPublished(blueRef,scopes.Root)))=="blue",
                "A different provider discovers and reads the owner's edition through the shared Core store");
            var source=Path.Combine(root,"Installed_A","Resources","skin.bin");
            File.WriteAllText(source,"tampered");
            var unavailable=Ok(other.GetPublishedManifest(scopes.Root));
            Check(unavailable.Entries.Count==1 && unavailable.Unavailable.ContainsKey(aId) && unavailable.Unavailable.ContainsKey(new ResourceId(b.Provider,"Dependent")),"tamper suppresses dependent and preserves other source");
            File.WriteAllBytes(source,AtomicFileStore.Utf8("blue"));
            Check(Ok(other.GetPublishedManifest(scopes.Root)).Entries.Count==3,"restored source resolves");
            var green=D("Skin",v2,"Resources/second.bin","green",ResourceSyncPolicy.SyncFromHost);
            var latest=Ok(api.UpdateResource(h,h.Revision,green));
            Check(Ok(api.ResolveResource(aId,scopes.Root)).Identity.Version==v2 && manifest.Entries[0].Identity.Version==v1 &&
                Ok(world.ResolveFile(a,"AtlasA/Skin",scopes.Root))!=pinnedFile && File.ReadAllText(pinnedFile)=="blue","new reads and queued loads keep separate releases");
            Check(Ok(api.ReadPublished(blueRef,scopes.Root)).SequenceEqual(AtomicFileStore.Utf8("blue")),"older release remains available");
            Reject(api.UpdateResource(latest,latest.Revision,D("Skin",v1,"Resources/second.bin","green",ResourceSyncPolicy.SyncFromHost)),CoreErrorCode.Conflict);
            Reject(other.Unregister(latest,latest.Revision),CoreErrorCode.NotAuthorized);
            Ok(extra.Unregister(latest,latest.Revision)); Ok(api.Unregister(latest,latest.Revision));
            var removed=Ok(other.GetPublishedManifest(scopes.Root));
            Check(removed.Entries.Count==1 && removed.Entries[0].Identity.Id.Equals(bId) && removed.Unavailable.Count==1,"absence preserves dependent reason");
            var again=Ok(api.RegisterResource(blue));
            Check(Ok(other.GetPublishedManifest(scopes.Root)).Entries.Count==3,"declaration reinstatement restores dependent");
            Ok(api.Unregister(again,again.Revision)); Ok(other.Unregister(hd,hd.Revision)); Ok(other.Unregister(hb,hb.Revision));
            var reopened=new ContentCatalog(PlayerDataRoot(root),_=>{});
            var observer=reopened.BindResources(b);
            Check(File.Exists(pinnedFile) && !Ok(observer.GetCandidates(hero,scopes.Root)).Entries.Any() &&
                !Ok(observer.GetActiveResources(scopes.Root)).Entries.Any(),
                "Retained bytes alone must not restore an active provider or selectable original");
            Check(Ok(reopened.BindResources(a).ReadPublished(blueRef,scopes.Root)).SequenceEqual(AtomicFileStore.Utf8("blue")) &&
                Ok(reopened.BindResources(a).GetPublishedManifest(scopes.Root)).Entries.Count==0,"archived exact bytes survive restart without inventing a publishing source");
            AddPackage(reopened,root,"AtlasA","Installed_A_Upgraded","blue","green",new Version(2,0,0));
            var reissued=reopened.BindResources(a);
            Ok(reissued.RegisterResource(original.WithDisplayName("深空").WithUsage(ResourceUse.RoleSkin,"hero",ResourceVisibility.Creator)));
            Check(!Ok(reissued.GetCandidates(hero,scopes.Root)).Entries.Any()&&
                Ok(reissued.GetCreativeResources(ResourceKind.Skin,scopes.Root)).Entries.Single().Identity.Equals(blueRef),
                "reissue of identical bytes uses current visibility without losing creative access");
            Check(GuiControls.ResourceTitle(Ok(reissued.ResolveResource(aId,scopes.Root)),"zh")=="深空",
                "reissue must use the current caption even when it reuses archived bytes");
            var archived=Ok(reissued.ResolveResource(blueRef,scopes.Root));
            Check(archived.ProviderVersion.Equals(new Version(1,0,0)) &&
                Ok(reissued.ResolveResource(aId,scopes.Root)).ProviderVersion.Equals(archived.ProviderVersion) &&
                Ok(reissued.GetPublishedManifest(scopes.Root)).Entries.Single().ProviderVersion.Equals(archived.ProviderVersion),
                "reissued identical release retains its original publisher version in active, historical and synchronization views");
            reopened.SetRoomResources(new[]{archived});
            Check(Ok(reissued.GetCandidates(hero,scopes.Root)).Entries.Single().Identity.Equals(blueRef),
                "room choices must reflect the room release rather than local visibility");
            Check(GuiControls.ResourceTitle(Ok(reissued.GetActiveResources(scopes.Root)).Entries.Single(),"zh")=="青空",
                "the room uses the name on its active release");
            reopened.SetRoomResources(Ok(reissued.GetPublishedManifest(scopes.Root)).Entries);
            Check(!Ok(reissued.GetCandidates(hero,scopes.Root)).Entries.Any(),"same bytes with withdrawn eligibility leaked from the prior room");
            Check(GuiControls.ResourceTitle(Ok(reissued.GetActiveResources(scopes.Root)).Entries.Single(),"zh")=="深空",
                "a new room caption should refresh even when pre-existing bytes match");
            reopened.SetRoomResources(null);
            reopened.Close();
        }

        private static ResourceDescriptor D(string id,Version version,string path,string value,ResourceSyncPolicy policy,params PublishedResourceRef[] deps) =>
            new ResourceDescriptor(id,ResourceKind.Skin,version,path,AtomicFileStore.Digest(AtomicFileStore.Utf8(value)),policy,deps);
        private static void PublicationRace(string root,bool sameBytes)
        {
            using var ready=new Barrier(2);
            var version=new Version(2,0,0);
            var outcomes=new Result<CatalogHandle>[2];
            var data=new[] { "first",sameBytes?"first":"second" };
            var tasks=Enumerable.Range(0,2).Select(index=>Task.Factory.StartNew(() =>
            {
                var local=new ContentCatalog(Path.Combine(root,"shared-cache"),_=>{});
                var scopes=new ScopeCatalog("writer-"+index,1,_=>{});
                var access=new SessionAccess(scopes,"Writer","Module",_=>{});
                AddPackage(local,root,"Writer","copy-"+index,data[index],"spare");
                var api=local.BindResources(access);
                if (!ready.SignalAndWait(TimeSpan.FromSeconds(12))) throw new TimeoutException("Concurrent publisher did not arrive.");
                outcomes[index]=api.RegisterResource(D("Race",version,"Resources/skin.bin",data[index],ResourceSyncPolicy.SyncFromHost));
                access.Close(); local.Close();
            },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default)).ToArray();
            Task.WaitAll(tasks);
            Check(outcomes.Count(r=>r.IsSuccess)==(sameBytes?2:1),"concurrent immutable publication winners");
            if (!sameBytes) Reject(outcomes.Single(r=>!r.IsSuccess),CoreErrorCode.Conflict);
            int winner=Array.FindIndex(outcomes,r=>r.IsSuccess);
            var reopened=new ContentCatalog(Path.Combine(root,"shared-cache"),_=>{});
            var verification=new ScopeCatalog("read",1,_=>{});
            var reader=new SessionAccess(verification,"Observer","Module",_=>{});
            var release=new ResourceId(new ProviderId("Writer"),"Race");
            var expected=new PublishedResourceRef(release,version,AtomicFileStore.Digest(AtomicFileStore.Utf8(data[winner])));
            Check(AtomicFileStore.ReadUtf8(Ok(reopened.BindResources(reader).ReadPublished(expected,verification.Root)))==data[winner],"winning archive remains intact");
            if (!sameBytes)
            {
                var loser=new PublishedResourceRef(release,version,AtomicFileStore.Digest(AtomicFileStore.Utf8(data[1-winner])));
                Reject(reopened.BindResources(reader).ReadPublished(loser,verification.Root),CoreErrorCode.SourceUnavailable);
            }
            reader.Close(); reopened.Close();
        }
        private static void AddPackage(ContentCatalog world,string root,string provider,string folder,string skin,string second,Version? installed=null)
        {
            var path=Path.Combine(root,folder);
            var files=new Dictionary<string,PublishedFile>(StringComparer.OrdinalIgnoreCase);
            foreach (var input in new[] { ("Resources/skin.bin",skin,"resource"),("Resources/second.bin",second,"resource"),
                ("Scripts/Entry.dll",skin,"entry") }.Concat(PrivatePaths.Select(p=>(p,skin,"resource"))))
            {
                var target=Path.Combine(path,input.Item1);
                var bytes=AtomicFileStore.Utf8(input.Item2);
                AtomicFileStore.Write(target,bytes);
                files.Add(input.Item1,new PublishedFile(target,input.Item3,bytes.Length,AtomicFileStore.Digest(bytes)));
            }
            world.AddPackage(provider,installed ?? new Version(1,0,0),path,files);
        }
        private static void MoonRewardPool()
        {
            const string prefix="Terrias_terrias_", pack=prefix+"cardpack_moon_homecoming", blessing=prefix+"new_moon_blessing";
            var expected=new[]{"frostmoon_new_god","flower_sea_moon_night","moon_offering","kuutar_morning_mist",
                "moon_homecoming_night","moon_chronicle_i","moon_chronicle_ii","moon_chronicle_iii","luonnotar","new_moon_blessing"}
                .Select(id=>prefix+id).ToArray();
            var core=Assembly.Load("Witch.Core");
            var reader=FormatterServices.GetUninitializedObject(core.GetType("ExcelTableReader",true)!);
            var table=core.GetType("GameConfigData",true)!;
            object Read(string folder,string group)
            {
                string csv=Path.Combine(Directory.GetCurrentDirectory(),"src","resource","Terrias",folder,group,"terrias.csv");
                using var rows=(DataTable)reader.GetType().GetMethod("ReadCsvWindows")!.Invoke(reader,new object[]{csv})!;
                return Activator.CreateInstance(table,new object[]{rows,"Terrias_terrias"})!;
            }
            var packs=Read("Data","CardPack");
            Check(((Dictionary<string,string>)table.GetMethod("GetOneById")!.Invoke(packs,new object[]{pack})!)["Type"]=="Normal",
                "The Homecoming Moon must use an ordinary pack.");
            var cards=table.GetMethod("Concat")!.Invoke(null,new[]{Read("Data","Card"),Read("Text","Card")})!;
            var all=(List<Dictionary<string,string>>)table.GetMethod("Getlines")!.Invoke(cards,null)!;
            var witch=Assembly.Load("Witch");
            var config=witch.GetType("GameConfigManager",true)!;
            var runtime=witch.GetType("GameRuntimeData",true)!;
            var game=config.BaseType!.GetProperty("Instance")!.GetValue(null)!;
            var profile=runtime.BaseType!.GetProperty("Instance")!.GetValue(null)!;
            var dlc=config.GetProperty("Dlc")!;
            var previousDlc=dlc.GetValue(game);
            var enabled=runtime.GetField("UseCardPack")!;
            var unlocked=runtime.GetField("UnLockDataConfigs")!;
            var locked=config.GetField("LockedIds")!;
            var seeds=witch.GetType("TempDataManager",true)!.GetField("seeds")!;
            var previous=(enabled.GetValue(profile),unlocked.GetValue(profile),locked.GetValue(game),seeds.GetValue(null));
            var active=new HashSet<string>();
            var granted=new HashSet<string>();
            var gated=new HashSet<string>((HashSet<string>)table.GetField("LockedIds")!.GetValue(cards)!);
            var isLocked=runtime.GetMethod("IsLocked")!;
            bool Unlocked(string id)=>!(bool)isLocked.Invoke(profile,new object[]{id})!;
            void AssertPool(string[] wanted)
            {
                // CardChoiceUI.Start. Draw the entire eligible set without replacement
                // so a lucky draw cannot conceal a missing or unexpected candidate. Never call Select.
                var packed=(List<Dictionary<string,string>>)config.GetMethod("CardPackCheck")!.Invoke(game,new object[]{all})!;
                var candidates=packed.Where(row=>row["Type"]!="诅咒" && Unlocked(row["Id"])).ToList();
                var pool=witch.GetType("RandomPool",true)!;
                var dice=witch.GetType("Dice",true)!.GetProperty("Default")!.GetValue(null)!;
                var instance=Activator.CreateInstance(pool,new object[]{candidates,dice})!;
                var drawn=(List<Dictionary<string,string>>)pool.GetMethod("DrawByRarity")!.Invoke(instance,new object[]{candidates.Count})!;
                Check(candidates.Count==wanted.Length && drawn.Count==wanted.Length &&
                    new HashSet<string>(drawn.Select(row=>row["Id"])).SetEquals(wanted),
                    "Wrong Moon reward candidates: "+string.Join(",",drawn.Select(row=>row["Id"])));
            }
            try
            {
                dlc.SetValue(game,new DlcContent(true,new Dictionary<DataType,GameConfigData>()));
                enabled.SetValue(profile,active); unlocked.SetValue(profile,granted); locked.SetValue(game,gated);
                seeds.SetValue(null,new[]{.13f,.72f,.41f});
                Check(expected.All(Unlocked) && all.Count(row=>expected.Contains(row["Id"]))==10,"All ten rows must exist and be unlocked before pack selection.");
                AssertPool(Array.Empty<string>());
                active.Add(pack); AssertPool(expected);
                gated.Add(blessing); AssertPool(expected.Where(id=>id!=blessing).ToArray());
                granted.Add(blessing); AssertPool(expected);
                Console.WriteLine("Moon rewards: disabled=0 enabled=10 locked=9 unlocked=10");
            }
            finally
            {
                enabled.SetValue(profile,previous.Item1); unlocked.SetValue(profile,previous.Item2);
                dlc.SetValue(game,previousDlc);
                locked.SetValue(game,previous.Item3); seeds.SetValue(null,previous.Item4);
            }
        }
        private static void NativeFileConvention(string root)
        {
            // Executes the installed game's actual prefix builder and row merger without initializing the Unity player.
            var assembly=Assembly.Load("Witch.Core"); var reader=assembly.GetType("ExcelTableReader",true)!;
            var build=reader.GetMethod("BuildPrefix",BindingFlags.Instance|BindingFlags.NonPublic)!;
            string dir=Path.Combine(root,"renamed_package","Data","Card");
            var prefix=(string)build.Invoke(FormatterServices.GetUninitializedObject(reader),new object[] { dir,Path.Combine(dir,"Atlas.csv") })!;
            Check(prefix=="renamed_package_Atlas","actual native directory/filename prefix");
            using var d=new DataTable(); d.Columns.Add("A"); d.Columns.Add("B"); d.Rows.Add("Id","Name"); d.Rows.Add("explanation","explanation"); d.Rows.Add("*Brush","first");
            var gameData=assembly.GetType("GameConfigData",true)!;
            var first=Activator.CreateInstance(gameData,new object[]{d,prefix})!; d.Rows[2][1]="later";
            var second=Activator.CreateInstance(gameData,new object[]{d,prefix})!;
            var merged=gameData.GetMethod("Concat")!.Invoke(null,new[]{first,second});
            var actual=(Dictionary<string,string>)gameData.GetMethod("GetOneById")!.Invoke(merged,new object[]{prefix+"_Brush"})!;
            Check(actual["Id"]==prefix+"_Brush" && actual["Name"]=="first","native locked marker and first-data/second-text merge");
        }
        private static T Ok<T>(Result<T> result) => result.IsSuccess ? result.Value : throw new Exception(result.Error.Code + " " + result.Error.Message);
        private static void Reject<T>(Result<T> r,CoreErrorCode code) => Check(!r.IsSuccess && r.Error.Code==code,"expected " + code + (r.IsSuccess?" (succeeded)":" but got " + r.Error.Code+" "+r.Error.Message));
        private static void Check(bool okay,string detail) { if (!okay) throw new InvalidOperationException(detail); }
    }
}
