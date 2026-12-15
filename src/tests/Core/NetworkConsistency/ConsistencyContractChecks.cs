#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking.Consistency;
using Aura.Core.Api.Operations;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Aura.Core.Hosting.Bootstrap;
using Aura.Core.Networking.Consistency;
using Aura.Core.Presentation;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Networking.Tests
{
    public static class ConsistencyContractChecks
    {
        private sealed class Peer
        {
            internal readonly string Id,Root;
            internal readonly ScopeCatalog Scopes;
            internal readonly ScopeRef Lobby;
            internal readonly SessionAccess Access;
            internal readonly ContentCatalog Content;
            internal readonly IResourceApi Published;
            internal readonly ConsistencyService Service;
            internal readonly IRoomConsistencyApi Api;
            internal readonly Dictionary<string,byte[]> Files=new Dictionary<string,byte[]>();
            internal readonly List<string> Logs=new List<string>();
            internal Peer(string root,string id)
            {
                Id=id; Root=Path.Combine(root,id);
                Scopes=new ScopeCatalog(id+"-runtime",1,Logs.Add);Access=new SessionAccess(Scopes,"Ink"+id,"Module",Logs.Add);
                Lobby=Scopes.Open(ScopeKind.Lobby,Scopes.Root,OwnerRef.System,"native");
                Content=new ContentCatalog(Path.Combine(Root,"ModData"),Logs.Add);
                Published=Content.BindResources(Access);Service=new ConsistencyService(Path.Combine(Root,"ModData"),Published,Scopes.Root,Logs.Add);
                Service.ProjectedResourcesChanged += list => Content.SetRoomResources(list, Service.SelectedRoots);
                Content.ResourcesChanged += Service.RefreshLocal;
                Api=Service.Bind(Access);
                AtomicFileStore.Write(Path.Combine(Root,"ModData","Players","draft.txt"),AtomicFileStore.Utf8(id+"-PRIVATE-DRAFT"));
            }
            internal void PublishCatalog()
            {
                string pkg=Path.Combine(Root,"published-package");
                var descriptors=new Dictionary<string,PublishedFile>(StringComparer.Ordinal);
                foreach(var pair in Files)
                {
                    string path=Path.Combine(pkg,pair.Key);AtomicFileStore.Write(path,pair.Value);
                    descriptors.Add(pair.Key,new PublishedFile(path,"resource",pair.Value.Length,AtomicFileStore.Digest(pair.Value)));
                }
                Content.AddPackage(Access.Provider.Value,new Version(1,0,0),pkg,descriptors);
            }
            internal PublishedResourceRef Publish(string id,string file,ResourceSyncPolicy policy,params PublishedResourceRef[] deps)
            {
                var descriptor=new ResourceDescriptor(id,ResourceKind.Other,new Version(1,0,0),file,AtomicFileStore.Digest(Files[file]),policy,deps);
                Ok(Published.RegisterResource(descriptor));return new PublishedResourceRef(new ResourceId(Access.Provider,id),descriptor.Version,descriptor.Sha256);
            }
            internal void Package(string id,bool enabled,string version,string hash,string workshop="",string name="")=>
                Service.ObservePackage("LOCAL-DRIVE/"+id+"/"+name,id,name.Length==0?id:name,"Author",workshop,enabled,version,"0.1",hash,hash.Length==0?"unverified":"release-v1");
        }
        private sealed class Link
        {
            internal readonly Peer Host,Guest;
            internal readonly Queue<(Peer From,Peer To,string Packet)> Queue=new Queue<(Peer,Peer,string)>();
            internal readonly List<string> Wire=new List<string>();
            internal Link(Peer host,Peer guest)
            {
                Host=host;Guest=guest;
                host.Service.Send+=(target,payload)=>{Check(target==guest.Id,"true host destination");Queue.Enqueue((host,guest,payload));};
                guest.Service.Send+=(target,payload)=>{Check(target==host.Id,"true guest destination");Queue.Enqueue((guest,host,payload));};
            }
            internal void Join(long generation)
            {
                var ids=new[]{Host.Id,Guest.Id};Host.Service.SetRoom("room",generation,Host.Id,Host.Id,ids);
                Guest.Service.SetRoom("room",generation,Host.Id,Guest.Id,ids);
            }
            internal void Drain(Func<string,JObject,bool>? intercept=null)
            {
                int limit=0;
                while(Queue.Count>0)
                {
                    if(++limit>5000)throw new InvalidOperationException("Unexpected protocol loop.");
                    var packet=Queue.Dequeue();Wire.Add(packet.Packet);
                    var data=JObject.Parse(packet.Packet);
                    if(intercept!=null && !intercept(packet.From.Id,data))continue;
                    packet.To.Service.Receive(packet.From.Id,data.ToString(Formatting.None));
                }
            }
        }
        private static void LocalSelection(string root)
        {
            var host=new Peer(root,"Host");var guest=new Peer(root,"Guest");var link=new Link(host,guest);
            var folder=Path.Combine(guest.Root,"Mods");var item=Path.Combine(folder,"Ink");
            Directory.CreateDirectory(item);
            var mod=new Witch.Mod.ModConfig{ModName="Ink",ModAuthor="Author",ModVersion="1",DirectoryName=item,WorkshopPublishedFileId=21,Enabled=false};
            string file=Path.Combine(item,"ModConfig.json");
            var config=new JObject{["ModName"]="Ink",["ModVersion"]="1",["Enabled"]=false,["Keep"]=42};
            File.WriteAllText(file,config.ToString());
            guest.Service.ObserveNativeInventory(folder,new[]{mod});
            var record=guest.Service.InstalledForDiagnostics().Single();
            host.Service.ObservePackage("host",record.Id,record.Name,record.Author,"21",true,"1","","","unverified");
            link.Join(1);link.Drain();
            var plan=Ok(guest.Api.CompareSessionConfiguration(guest.Lobby));
            Check(plan.Packages.Any(ConsistencyService.IsLocalSwitch)&&!guest.Service.ApplyLocalSelection(plan,false).IsSuccess&&!mod.Enabled,
                "only an explicit local confirmation may change enabled modules");
            link.Join(2);link.Drain();
            Check(!guest.Service.ApplyLocalSelection(plan,true).IsSuccess&&!mod.Enabled,"old lobby preview cannot be reused");
            var fresh=Ok(guest.Api.CompareSessionConfiguration(guest.Lobby));
            var applied=Ok(guest.Service.ApplyLocalSelection(fresh,true));
            var doc=JObject.Parse(File.ReadAllText(file));
            Check(applied==1&&mod.Enabled&&(bool)doc["Enabled"]!&&(int)doc["Keep"]! ==42&&
                (bool)JObject.Parse(File.ReadAllText(Path.Combine(folder,"WorkshopModStates.json")))["EnabledByPublishedFileId"]!["21"]!,
                "one confirmed switch preserves unrelated fields and updates the workshop flag");
            Check(!guest.Service.ApplyLocalSelection(fresh,true).IsSuccess,"confirmed plan is single-use");
            var switched=guest.Service.InstalledForDiagnostics().Single();
            Check(switched.RequiresRestart&&switched.RunningProductVersion.Length==0,"the inactive mod was never loaded");
            host.Service.ObservePackage("host",record.Id,record.Name,record.Author,"21",false,"1","","","unverified");
            host.Service.RefreshLocal();link.Join(3);link.Drain();
            var back=Ok(guest.Api.CompareSessionConfiguration(guest.Lobby));
            Check(Ok(guest.Service.ApplyLocalSelection(back,true))==1&&!mod.Enabled&&
                !guest.Service.InstalledForDiagnostics().Single().RequiresRestart,"return to startup selection removes a switch-only restart");
        }
        public static void Run(string root)
        {
            LocalSelection(Path.Combine(root,"switch"));
            string nativeRoot=Path.GetFullPath(Path.Combine(root,"Game","Mods"));
            string install=Path.Combine(nativeRoot,"Terrias");
            Check(ConsistencyService.DirectInstallation(nativeRoot,install)==install && ConsistencyService.DirectInstallation(nativeRoot,"Terrias")==install,
                "native absolute and relative package directories resolve to the same direct child");
            try{ConsistencyService.DirectInstallation(nativeRoot,Path.Combine(nativeRoot,"Nested","Terrias"));throw new Exception("nested native directory accepted");}
            catch(InvalidDataException){}
            var host=new Peer(root,"H"); var guest=new Peer(root,"G");
            host.Files["Resources/base.bin"]=Enumerable.Range(0,19777).Select(i=>(byte)(i%251)).ToArray();
            host.Files["Resources/work.bin"]=AtomicFileStore.Utf8("host published work");
            guest.Files["Resources/base.bin"]=AtomicFileStore.Utf8("local host-only resource");
            guest.Files["Resources/work.bin"]=AtomicFileStore.Utf8("guest published work");
            host.PublishCatalog();guest.PublishCatalog();
            var shared=ResourceSyncPolicy.SyncFromAllMembers;
            var fromHost=ResourceSyncPolicy.SyncFromHost;
            var baseAsset=host.Publish("Skin","Resources/base.bin",fromHost);
            var workH=host.Publish("Work","Resources/work.bin",shared,baseAsset);
            var privatePolicy=guest.Publish("GuestSkin","Resources/base.bin",fromHost);
            var workG=guest.Publish("Work","Resources/work.bin",shared);
            string a=new string('a',64),b=new string('b',64);
            host.Package("Missing",true,"2",a,"1234");host.Package("Changed",true,"2",a);guest.Package("Changed",true,"1",b);
            host.Package("Enable",true,"1",a);guest.Package("Enable",false,"1",a);
            host.Package("EnableAndUpdate",true,"2",a);guest.Package("EnableAndUpdate",false,"1",b);
            host.Package("Unknown",true,"1","");guest.Package("Unknown",true,"1","");
            host.Package("BothOff",false,"1",a);guest.Package("BothOff",false,"2",b);guest.Package("Extra",true,"1",a);
            var link=new Link(host,guest);link.Join(1);
            var early=Ok(guest.Api.CompareSessionConfiguration(guest.Lobby));
            Check(early.Unverified.Count>0 && early.Packages.Any(d=>d.Kind==PackageDifferenceKind.Unknown),"pending host is unverified");
            link.Drain();
            var plan=Ok(guest.Api.CompareSessionConfiguration(guest.Lobby));
            Check(plan.Room.Received.Count==2 && plan.Unverified.Count==0,"authenticated host and guest manifests");
            var matrix=RoomComparison.Build(new RoomPackageDetails(plan),new[]{host.Id,guest.Id});
            RoomComparison.Cell Cell(string key,string member)=>matrix.Rows.Single(row=>row.Key==key).Cells.Single(c=>c.Member==member);
            Check(Cell("Changed",host.Id).Version=="2" && Cell("Changed",guest.Id).Caption=="不同\n1" &&
                Cell("Missing",guest.Id).Caption=="缺失" && Cell("Unknown",guest.Id).State=="未核实" &&
                Cell("BothOff",guest.Id).State=="停用","comparison matrix preserves member versions, missing and unavailable evidence");
            var waiting=RoomComparison.Build(new RoomPackageDetails(early),new[]{host.Id,guest.Id});
            Check(waiting.Rows.Count>0&&waiting.Rows.All(row=>row.Cells.All(cell=>cell.State=="未核实")),
                "no absent manifest is reported as a missing release");
            Check(plan.Packages.Any(d=>d.Id=="Missing" && d.Kind==PackageDifferenceKind.Missing && d.Host?.WorkshopId=="1234") &&
                plan.Packages.Any(d=>d.Id=="Changed" && d.Kind==PackageDifferenceKind.Version) &&
                plan.Packages.Any(d=>d.Id=="Changed" && d.Kind==PackageDifferenceKind.Content) &&
                plan.Packages.Any(d=>d.Id=="Enable" && d.Kind==PackageDifferenceKind.EnableLocally) &&
                plan.Packages.Where(d=>d.Id=="EnableAndUpdate").Select(d=>d.Kind).ToHashSet().SetEquals(new[]{PackageDifferenceKind.EnableLocally,PackageDifferenceKind.Version,PackageDifferenceKind.Content}) &&
                plan.Packages.Any(d=>d.Id=="Unknown" && d.Kind==PackageDifferenceKind.Unknown) &&
                plan.Packages.Any(d=>d.Id=="Extra" && d.Kind==PackageDifferenceKind.DisableLocally) &&
                !plan.Packages.Any(d=>d.Id=="BothOff"),"release version, comparable fingerprint, unavailable evidence, enabled differences and missing source");
            Check(plan.Resources.Count==3 && !plan.Resources.Any(r=>r.Release.Identity.Equals(privatePolicy)) &&
                plan.Resources.Select(r=>r.Release.Identity).ToList().IndexOf(baseAsset)<plan.Resources.Select(r=>r.Release.Identity).ToList().IndexOf(workH),
                "host-only host set and all-members union, dependencies first");
            var transfer=Ok(guest.Api.RequestResourceSync(plan));
            bool damaged=false;
            link.Drain((sender,p)=>
            {
                if(!damaged && (string?)p["kind"]=="bytes" && (long)p["body"]!["offset"]!>0)
                {
                    byte[] content=Convert.FromBase64String((string)p["body"]!["data"]!);content[0]^=1;
                    p["body"]!["data"]=Convert.ToBase64String(content);damaged=true;
                }
                return true;
            });
            Check(damaged && Ok(guest.Api.GetJob(transfer.Id)).State==SyncJobState.Interrupted &&
                !guest.Published.ResolveResource(baseAsset,guest.Lobby).IsSuccess && !guest.Published.ResolveResource(workH,guest.Lobby).IsSuccess,
                "invalid digest cannot publish a half asset or dependent");
            Ok(guest.Api.RetryJob(transfer.Id));
            bool lost=false;link.Drain((sender,p)=>{if(!lost && (string?)p["kind"]=="bytes" && (long)p["body"]!["offset"]!>0){lost=true;return false;}return true;});
            Check(lost && Ok(guest.Api.GetJob(transfer.Id)).State==SyncJobState.Receiving,"interrupted multi-packet transfer remains retryable");
            guest.Service.UtcNow=()=>DateTime.UtcNow.AddMinutes(1);guest.Service.Tick();
            var expired=Ok(guest.Api.GetJob(transfer.Id));
            Check(expired.State==SyncJobState.Interrupted && expired.ReceivedBytes==ReleaseEvidence.ChunkSize && expired.ExpectedBytes==19777,"bounded timeout retains exact retry offset");
            Ok(guest.Api.RetryJob(transfer.Id));link.Drain();
            Check(Ok(guest.Api.GetJob(transfer.Id)).State==SyncJobState.Completed && Ok(guest.Published.ReadPublished(baseAsset,guest.Lobby)).SequenceEqual(host.Files["Resources/base.bin"]) &&
                Ok(guest.Published.ReadPublished(workH,guest.Lobby)).SequenceEqual(host.Files["Resources/work.bin"]),"resumed transfer resolves through standard persistent API");
            var hostPlan=Ok(host.Api.CompareSessionConfiguration(host.Lobby));var other=Ok(host.Api.RequestResourceSync(hostPlan));link.Drain();
            Check(Ok(host.Api.GetJob(other.Id)).State==SyncJobState.Completed && Ok(host.Published.ReadPublished(workG,host.Lobby)).SequenceEqual(guest.Files["Resources/work.bin"]),
                "guest release is available to the host");
            Check(Ok(host.Published.ResolveResource(workG.Id,host.Lobby)).Identity.Equals(workG) && Ok(guest.Published.ResolveResource(baseAsset.Id,guest.Lobby)).Identity.Equals(baseAsset) &&
                !guest.Published.ResolveResource(privatePolicy.Id,guest.Lobby).IsSuccess &&
                !Ok(host.Published.GetPublishedManifest(host.Lobby)).Entries.Any(e=>e.Identity.Equals(workG)),"verified room projection activates remote identities without publication echo");
            int sent=link.Wire.Count;
            var verify=Ok(guest.Api.RequestResourceSync(Ok(guest.Api.CompareSessionConfiguration(guest.Lobby))));
            Check(verify.State==SyncJobState.Completed && link.Queue.Count==0 && link.Wire.Count==sent,"new verification reuses previously verified content");
            Check(link.Wire.All(p=>!p.Contains("PRIVATE-DRAFT") && !p.Contains("ModData") && !p.Contains("LOCAL-DRIVE")) &&
                File.ReadAllText(Path.Combine(host.Root,"ModData","Players","draft.txt"))=="H-PRIVATE-DRAFT" &&
                File.ReadAllText(Path.Combine(guest.Root,"ModData","Players","draft.txt"))=="G-PRIVATE-DRAFT","private files never enter wire or package targets");
            var m=JObject.Parse(link.Wire.First(p=>p.Contains("host published")==false && (string?)JObject.Parse(p)["kind"]=="manifest" &&
                JObject.Parse(p)["body"]!["packages"]!.Any(t=>(string?)t["id"]=="Missing")));
            CheckConflicts(guest,host.Id,m,workH);
            link.Join(2);link.Drain();
            Check(!guest.Api.RequestResourceSync(plan).IsSuccess,"old membership plan cannot begin a new write");
            guest.Service.Receive(host.Id,m.ToString(Formatting.None));guest.Service.Receive("unrelated",m.ToString(Formatting.None));
            var latest=Ok(guest.Api.CompareSessionConfiguration(guest.Lobby));
            Check(latest.Room.MemberGeneration==2 && latest.Resources.All(r=>r.State==ResourceTransferState.Verified),"old generation or unbound sender cannot change the new room");
            host.Service.LeaveRoom();guest.Service.LeaveRoom();
            Check(!guest.Api.CompareSessionConfiguration(guest.Lobby).IsSuccess && guest.Published.ReadPublished(workH,guest.Lobby).IsSuccess,"room exit releases plans and keeps archived exact bytes");
            Check(!guest.Published.ResolveResource(workH.Id,guest.Lobby).IsSuccess && Ok(guest.Published.ResolveResource(privatePolicy.Id,guest.Lobby)).Identity.Equals(privatePolicy),
                "room exit restores this player's original effective declarations");
            PackageJobs(Path.Combine(root,"workshop-jobs"));
            HostVersionProjection(Path.Combine(root,"host-version"));
            WorkshopDecisionChecks.Run();
            Console.WriteLine("Consistency passed: native-enabled differences, exact immutable bytes, author/version conflicts, dependency closure, two-way union, corrupt/lost packets, membership generations and private data.");
        }
        private static void HostVersionProjection(string root)
        {
            var host=new Peer(root,"H");var guest=new Peer(root,"G");
            PublishedResourceRef Install(Peer peer,Version version,string value)
            {
                const string file="Resources/background.bin";
                var owner=new SessionAccess(peer.Scopes,"ModeAsset","Resources",_=>{});
                var pkg=Path.Combine(peer.Root,"ModeAsset");var path=Path.Combine(pkg,file);byte[] bytes=AtomicFileStore.Utf8(value);
                AtomicFileStore.Write(path,bytes);string sha=AtomicFileStore.Digest(bytes);
                peer.Content.AddPackage("ModeAsset",version,pkg,new Dictionary<string,PublishedFile>{{file,new PublishedFile(path,"resource",bytes.Length,sha)}});
                var d=new ResourceDescriptor("Backdrop",ResourceKind.Image,version,file,sha,ResourceSyncPolicy.SyncFromHost)
                    .WithUsage(ResourceUse.BattlefieldBackdrop,version.Major==2?"host":"guest");
                Ok(peer.Content.BindResources(owner).RegisterResource(d));
                return new PublishedResourceRef(new ResourceId(owner.Provider,"Backdrop"),version,sha);
            }
            var v2=Install(host,new Version(2,0,0),"host-frame-two");
            var v1=Install(guest,new Version(1,0,0),"guest-frame-one");
            bool Offered(string subject)=>Ok(guest.Published.GetCandidates(new ResourceTarget(ResourceUse.BattlefieldBackdrop,subject),guest.Lobby)).Entries.Any();
            Check(Offered("guest")&&!Offered("host")&&Ok(guest.Published.ResolveResource(v2.Id,guest.Lobby)).Identity.Equals(v1),"before joining the guest uses its own v1");
            var link=new Link(host,guest);link.Join(1);link.Drain();
            Check(!Offered("guest")&&!Offered("host")&&!guest.Published.ResolveResource(v2.Id,guest.Lobby).IsSuccess,"before transfer the target version is unavailable");
            var plan=Ok(guest.Api.CompareSessionConfiguration(guest.Lobby));
            Check(plan.Resources.Count==1 && plan.Resources.Single().Release.Identity.Equals(v2),"room picks only host's declared version");
            var job=Ok(guest.Api.RequestResourceSync(plan));link.Drain();
            Check(!Offered("guest")&&Offered("host")&&Ok(guest.Api.GetJob(job.Id)).State==SyncJobState.Completed && Ok(guest.Published.ResolveResource(v2.Id,guest.Lobby)).Identity.Equals(v2) &&
                File.ReadAllText(Ok(guest.Content.ResolveFile(guest.Access,"ModeAsset/Backdrop",guest.Lobby)))=="host-frame-two" &&
                Ok(guest.Published.GetActiveResources(guest.Lobby)).Entries.Single().Identity.Equals(v2) &&
                Ok(guest.Published.GetPublishedManifest(guest.Lobby)).Entries.Single().Identity.Equals(v1),"read-only settings and loaders see host v2 while the local published manifest continues to describe v1");
            guest.Service.LeaveRoom();
            Check(Offered("guest")&&!Offered("host")&&Ok(guest.Published.ResolveResource(v2.Id,guest.Lobby)).Identity.Equals(v1) &&
                Ok(guest.Published.GetActiveResources(guest.Lobby)).Entries.Single().Identity.Equals(v1) &&
                AtomicFileStore.ReadUtf8(Ok(guest.Published.ReadPublished(v2,guest.Lobby)))=="host-frame-two","after leaving v1 is active again and the exact v2 bytes survive");
        }
        private static void PackageJobs(string root)
        {
            string releaseDirectory=Path.GetFullPath(Path.Combine("dist","Terrias"));
            if(!Directory.Exists(releaseDirectory))
            {
                var candidate=new DirectoryInfo(AppContext.BaseDirectory);
                while(candidate!=null && !Directory.Exists(Path.Combine(candidate.FullName,"dist","Terrias")))candidate=candidate.Parent;
                if(candidate==null)throw new DirectoryNotFoundException("Build the Terrias distribution to test actual verified package installation.");
                releaseDirectory=Path.Combine(candidate.FullName,"dist","Terrias");
            }
            string hostOffer=Path.Combine(root,"workshop","Terrias"),target=Path.Combine(root,"Game","Mods","Terrias");
            CopyRelease(releaseDirectory,hostOffer);CopyRelease(releaseDirectory,target);
            var release=JObject.Parse(File.ReadAllText(Path.Combine(hostOffer,"CorePackage.json")));release["productVersion"]="4.1.2";
            File.WriteAllText(Path.Combine(hostOffer,"CorePackage.json"),release.ToString(Formatting.None));
            var native=JObject.Parse(File.ReadAllText(Path.Combine(hostOffer,"ModConfig.json")));native["ModVersion"]="4.1.2";File.WriteAllText(Path.Combine(hostOffer,"ModConfig.json"),native.ToString());
            var localConfig=JObject.Parse(File.ReadAllText(Path.Combine(target,"ModConfig.json")));localConfig["Enabled"]=false;File.WriteAllText(Path.Combine(target,"ModConfig.json"),localConfig.ToString());
            string notes=Path.Combine(target,"notes.txt");File.WriteAllText(notes,"private local note");
            var host=new Peer(root,"H");var guest=new Peer(root,"G");var link=new Link(host,guest);
            void Inspect(Peer peer,string path,bool enabled)
            {
                var p=ReleaseEvidence.FromPackage(ReleaseEvidence.ReadCandidate(path),"Terrias","Author","55",enabled);
                peer.Service.ObservePackage(path,p.Id,p.Name,p.Author,p.WorkshopId,p.Enabled,p.Version,p.BundledCore,p.ReleaseDigest,p.Evidence);
            }
            Inspect(host,hostOffer,true);Inspect(guest,target,false);
            guest.Package("Extra",true,"1",new string('d',64));
            link.Join(1);link.Drain();
            var plan=Ok(guest.Api.CompareSessionConfiguration(guest.Lobby));
            int acquisitions=0,writes=0;
            Action<PackageSource>? complete=null;
            guest.Service.AcquirePackage=(expected,local,done)=>{acquisitions++;complete=done;};
            guest.Service.InstallVerifiedPackage=(dst,src,provider,log)=>{writes++;VerifiedPackageUpdate.Apply(dst,src,provider,log);};
            Check(!guest.Api.RequestPackageSync(plan,new[]{"Terrias"},false).IsSuccess && acquisitions==0,"player declining starts no source acquisition");
            var wrong=Ok(guest.Api.RequestPackageSync(plan,new[]{"Terrias"},true));
            Check(wrong.State==PackageSyncState.Running && wrong.Items.Single().State==PackageItemState.CheckingWorkshop,"confirmed job asks for its verified workshop release");
            complete!(new PackageSource(releaseDirectory,target,true,"latest"));
            Check(Ok(guest.Api.GetPackageJob(wrong.Id)).Items.Single().State==PackageItemState.ManualInstallation && writes==0,
                "unrelated/latest workshop release cannot replace host target");
            Ok(guest.Api.RetryPackageJob(wrong.Id));complete!(new PackageSource(hostOffer,target,true,"verified download"));
            var installed=Ok(guest.Api.GetPackageJob(wrong.Id));
            Check(installed.Items.Single().State==PackageItemState.RestartRequired && writes==1 && File.ReadAllText(notes)=="private local note" &&
                (string?)JObject.Parse(File.ReadAllText(Path.Combine(target,"CorePackage.json")))["productVersion"]=="4.1.2",
                "exact acquired bytes verified before and after installation; loaded old content requires restart");
            link.Drain();
            var repeat=Ok(guest.Api.CompareSessionConfiguration(guest.Lobby));
            Check(repeat.Packages.Any(d=>d.Id=="Terrias" && d.Kind==PackageDifferenceKind.RestartRequired) &&
                repeat.Room.Received.Single(m=>m.Member==guest.Id).Packages.Single(p=>p.Id=="Terrias").RunningReleaseDigest!=
                    repeat.Room.Received.Single(m=>m.Member==guest.Id).Packages.Single(p=>p.Id=="Terrias").ReleaseDigest,"new comparison retains evidence of resident versus installed bytes");
            var toggle=Ok(guest.Api.RequestPackageSync(repeat,new[]{"Terrias","Extra"},true));
            Check(toggle.Items.Single(i=>i.Id=="Terrias").State==PackageItemState.RestartRequired && toggle.Items.Single(i=>i.Id=="Terrias").DesiredNativeEnabled==true &&
                toggle.Items.Single(i=>i.Id=="Extra").State==PackageItemState.DisableLocally && writes==1 && acquisitions==2,
                "matching files report the two local native toggle choices without installing or writing enabled state");
            var stranger=new SessionAccess(guest.Scopes,"Other","Module",_=>{});
            Check(!guest.Service.Bind(stranger).GetPackageJob(wrong.Id).IsSuccess,"package job is private to its caller");
            // Fresh guest has no installation or workshop metadata. Only a locally confirmed, matched source can install it.
            var missing=new Peer(Path.Combine(root,"fresh"),"G");
            var donor=new Peer(Path.Combine(root,"fresh"),"H");Inspect(donor,hostOffer,true);
            var freshLink=new Link(donor,missing);freshLink.Join(3);freshLink.Drain();
            var none=Ok(missing.Api.CompareSessionConfiguration(missing.Lobby));
            string freshTarget=Path.Combine(root,"NewGame","Mods","Terrias");
            missing.Service.InstallVerifiedPackage=VerifiedPackageUpdate.Apply;
            missing.Service.AcquirePackage=(r,l,done)=>done(new PackageSource(null,null,false,"No trusted local installation path."));
            var unverified=Ok(missing.Api.RequestPackageSync(none,new[]{"Terrias"},true));
            Check(unverified.Items.Single().State==PackageItemState.ManualInstallation && !Directory.Exists(freshTarget),"missing verified origin cannot create or alter a package");
            missing.Service.AcquirePackage=(r,l,done)=>complete=done;
            Ok(missing.Api.RetryPackageJob(unverified.Id));freshLink.Join(4);freshLink.Drain();
            complete!(new PackageSource(hostOffer,freshTarget,false,"previous membership"));
            Check(!Directory.Exists(freshTarget) && Ok(missing.Api.GetPackageJob(unverified.Id)).State==PackageSyncState.RoomChanged,"delayed workshop callback from old room is ignored");
            missing.Service.AcquirePackage=(r,l,done)=>done(new PackageSource(hostOffer,freshTarget,false,"available"));
            var fresh=Ok(missing.Api.RequestPackageSync(Ok(missing.Api.CompareSessionConfiguration(missing.Lobby)),new[]{"Terrias"},true));
            Check(fresh.Items.Single().State==PackageItemState.EnableLocally && File.Exists(Path.Combine(freshTarget,"CorePackage.json")) &&
                (bool?)JObject.Parse(File.ReadAllText(Path.Combine(freshTarget,"ModConfig.json")))["Enabled"]==false,"fresh exact verified install leaves enablement to the local player");
        }
        private static void CopyRelease(string source,string target)
        {
            var pkg=ReleaseEvidence.ReadCandidate(source);
            foreach(var rel in pkg.Files.Keys.Concat(new[]{"ModConfig.json","CorePackage.json"}).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var path=Path.Combine(target,rel);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Copy(Path.Combine(source,rel),path);
            }
        }
        private static void CheckConflicts(Peer receiver,string source,JObject envelope,PublishedResourceRef origin)
        {
            var changed=(JObject)envelope.DeepClone();var body=(JObject)changed["body"]!;
            body["revision"]=20;
            var records=(JArray)body["resources"]!;
            var existing=(JObject)records.Single(t=>(string?)t["id"]==origin.Id.LocalId);
            var fork=(JObject)existing.DeepClone();fork["sha256"]=new string('a',64);records.Add(fork);
            var missing=(JObject)existing.DeepClone();missing["id"]="DependencyMissing";
            ((JObject)((JArray)missing["dependencies"]!)[0])["id"]="Absent";records.Add(missing);
            receiver.Service.Receive(source,changed.ToString(Formatting.None));
            var report=Ok(receiver.Api.CompareSessionConfiguration(receiver.Lobby));
            Check(report.Resources.Any(r=>r.Release.Identity.Equals(origin) && r.State==ResourceTransferState.Conflict && r.Reason.Contains(source)) &&
                report.Resources.Any(r=>r.Release.Identity.Id.LocalId=="DependencyMissing" && r.State==ResourceTransferState.MissingDependency),
                "same author/version different SHA and missing fixed-version dependency are identified");
            var invalid=(JObject)changed.DeepClone();invalid["body"]!["revision"]=21;
            invalid["body"]!["resources"]![0]!["path"]="ModData/Players/draft";
            receiver.Service.Receive(source,invalid.ToString(Formatting.None));
            Check(Ok(receiver.Api.GetSessionConfiguration(receiver.Lobby)).Received.Single(x=>x.Member==source).Revision==20,"private paths reject the entire unchecked manifest");
        }
        private static T Ok<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Code+" "+result.Error.Message);
        private static void Check(bool pass,string detail){if(!pass)throw new InvalidOperationException(detail);}
    }
}
