using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Hosting.Bootstrap
{
    // The journal is beside the game's Mods directory. Package updates can be resumed before loading an entry.
    internal static class VerifiedPackageUpdate
    {
        internal static void Apply(string installedRoot,string sourceRoot,string expectedProvider,Action<string> log)
        {
            string target=Path.GetFullPath(installedRoot);
            string jobs=JobDirectory(target);
            using var gate=new FileStream(Path.Combine(jobs,"install.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            Resume(target,jobs,log);
            var installed=File.Exists(Path.Combine(target,BootstrapPackage.ManifestName))?new BootstrapPackage(target):null;
            var release=new BootstrapPackage(sourceRoot);
            if((installed!=null && installed.Product!=expectedProvider) || release.Product!=expectedProvider)
                throw new InvalidDataException("The workshop release belongs to another provider.");
            if(installed==null && Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
                throw new InvalidDataException("An unrecognized installation already occupies the target directory.");
            var old=(installed?.Files??Array.Empty<PackageFile>()).ToDictionary(f=>f.Relative,StringComparer.OrdinalIgnoreCase);
            var next=release.Files.ToDictionary(f=>f.Relative,StringComparer.OrdinalIgnoreCase);
            foreach(var file in old.Values.Concat(next.Values))
            {
                SafePath(target,file.Relative);
                if(file.Relative.Equals("ModConfig.json",StringComparison.OrdinalIgnoreCase) ||
                    file.Relative.Equals("CorePackage.json",StringComparison.OrdinalIgnoreCase) ||
                    !new[]{"entry","api","core","foundation","product","resource","dependency"}.Contains(file.Role,StringComparer.Ordinal))
                    throw new InvalidDataException("Invalid file role or reserved release path: "+file.Relative);
            }
            var native=ReadNative(release);
            release.VerifyInstallLayout();
            if(installed!=null)
            {
                var local=ReadNative(installed);
                if(local["Enabled"]!=null)native["Enabled"]=local["Enabled"]!.DeepClone();
            }
            else native["Enabled"]=false;
            var epoch=Guid.NewGuid().ToString("N");
            var staged=Directory.CreateDirectory(Path.Combine(jobs,epoch)).FullName;
            var steps=new JArray();
            void Prepare(string relative,byte[]? bytes)
            {
                string path=SafePath(target,relative);
                string? before=Digest(path);
                if(!old.ContainsKey(relative) && before!=null && relative!="ModConfig.json" && relative!="CorePackage.json")
                    throw new InvalidDataException("A local file occupies an incoming release path: "+relative);
                if(old.TryGetValue(relative,out var prior) && before!=null && !string.Equals(before,prior.Sha256,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("An installed release file changed locally: "+relative);
                string? after=null;
                if(bytes!=null)
                {
                    string name=steps.Count.ToString("D6");
                    using(var output=new FileStream(Path.Combine(staged,name),FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    {output.Write(bytes,0,bytes.Length);output.Flush(true);}
                    after=Digest(Path.Combine(staged,name));
                }
                steps.Add(new JObject{["path"]=relative,["before"]=before,["after"]=after});
            }
            foreach(var relative in old.Keys.Union(next.Keys,StringComparer.OrdinalIgnoreCase).OrderBy(s=>s,StringComparer.Ordinal))
            {
                if(next.TryGetValue(relative,out var addition))
                {
                    using var input=addition.OpenVerified();
                    using var buffer=new MemoryStream();input.CopyTo(buffer);Prepare(relative,buffer.ToArray());
                }
                else Prepare(relative,null);
            }
            Prepare("ModConfig.json",Encoding.UTF8.GetBytes(native.ToString(Formatting.Indented)));
            Prepare("CorePackage.json",File.ReadAllBytes(PackageFile.ResolveExisting(sourceRoot,"CorePackage.json")));
            if(!release.IsCurrent())throw new IOException("Workshop release changed while preparing the update.");
            var journal=new JObject{["epoch"]=epoch,["provider"]=expectedProvider,["target"]=target,["steps"]=steps};
            string pending=Path.Combine(jobs,"pending.json");
            using(var stream=new FileStream(pending+".new-"+epoch,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {byte[] bytes=Encoding.UTF8.GetBytes(journal.ToString(Formatting.None));stream.Write(bytes,0,bytes.Length);stream.Flush(true);}
            File.Move(pending+".new-"+epoch,pending);
            Resume(target,jobs,log);
        }
        internal static BootstrapPackage? FindRelease(string folder,string provider)
        {
            if(string.IsNullOrWhiteSpace(folder)||!Directory.Exists(folder))return null;
            var pending=new Queue<string>();pending.Enqueue(Path.GetFullPath(folder));
            BootstrapPackage? result=null;
            while(pending.Count>0)
            {
                string root=pending.Dequeue();
                if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)continue;
                if(File.Exists(Path.Combine(root,BootstrapPackage.ManifestName)))
                {
                    var candidate=new BootstrapPackage(root);
                    if(candidate.Product==provider)
                    {
                        if(result!=null)throw new InvalidDataException("工坊条目含有多个相同身份的包。");
                        result=candidate;
                    }
                    continue;
                }
                foreach(var child in Directory.EnumerateDirectories(root))
                    if(!Path.GetFileName(child).Equals("ModData",StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(child).Equals("ModsData",StringComparison.OrdinalIgnoreCase))pending.Enqueue(child);
            }
            return result;
        }
        private static JObject ReadNative(BootstrapPackage package)
        {
            var native=JObject.Parse(File.ReadAllText(PackageFile.ResolveExisting(package.Root,"ModConfig.json")));
            if((string?)native["ModName"]!=package.Product || !Version.TryParse((string?)native["ModVersion"],out _) ||
                BootstrapPackage.VersionOf((string)native["ModVersion"]!)!=package.ProductVersion)
                throw new InvalidDataException("The native identity or version differs from the release manifest.");
            return native;
        }
        internal static bool Recover(string installedRoot,Action<string> log)
        {
            string target=Path.GetFullPath(installedRoot);
            string jobs=JobDirectory(target,false);
            if(!File.Exists(Path.Combine(jobs,"pending.json")))return false;
            using var gate=new FileStream(Path.Combine(jobs,"install.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            Resume(target,jobs,log);
            return true;
        }
        internal static HashSet<string> RecoverPending(string modsRoot,Action<string> log)
        {
            modsRoot=Path.GetFullPath(modsRoot).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            var recovered=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string? parent=Directory.GetParent(modsRoot)?.FullName;
            if(parent==null)return recovered;
            string store=Path.Combine(parent,"AuraPackageJobs");
            if(!Directory.Exists(store)||(File.GetAttributes(store)&FileAttributes.ReparsePoint)!=0)return recovered;
            foreach(var directory in Directory.GetDirectories(store))
            {
                string key=Path.GetFileName(directory),pending=Path.Combine(directory,"pending.json");
                if(key.Length!=32||!key.All(Uri.IsHexDigit)||(File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0||!File.Exists(pending))continue;
                try
                {
                    if((File.GetAttributes(pending)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Linked package journal.");
                    string target=Path.GetFullPath((string?)JObject.Parse(File.ReadAllText(pending))["target"]??"");
                    if(!string.Equals(Directory.GetParent(target)?.FullName,modsRoot,StringComparison.OrdinalIgnoreCase)||
                        !string.Equals(JobDirectory(target,false),directory,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Journal target does not match its installation root.");
                    if(Recover(target,log))recovered.Add(target);
                }
                catch(Exception ex){log("event=workshop.recovery-failed job="+key+" reason="+ex.GetBaseException().Message);}
            }
            return recovered;
        }
        private static void Resume(string target,string jobs,Action<string> log)
        {
            string pending=Path.Combine(jobs,"pending.json");
            if(!File.Exists(pending))return;
            var journal=JObject.Parse(File.ReadAllText(pending));
            if(!string.Equals((string?)journal["target"],target,StringComparison.OrdinalIgnoreCase) ||
                !Guid.TryParseExact((string?)journal["epoch"],"N",out var epoch) || !(journal["steps"] is JArray steps))
                throw new InvalidDataException("Invalid update journal.");
            string staged=Path.Combine(jobs,epoch.ToString("N"));
            int index=0;
            foreach(var row in steps)
            {
                string relative=(string)row["path"]!;
                string output=SafePath(target,relative);
                string? before=(string?)row["before"],after=(string?)row["after"],now=Digest(output);
                string input=Path.Combine(staged,(index++).ToString("D6"));
                if(now==after)continue;
                if(now!=before)throw new IOException("A package path needs reconciliation: "+relative);
                if(after==null)File.Delete(output);
                else
                {
                    if(Digest(input)!=after)throw new InvalidDataException("Invalid staged release file: "+relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                    string temporary=Path.Combine(staged,"write.tmp");
                    using(var source=File.OpenRead(input))
                    using(var dest=new FileStream(temporary,FileMode.Create,FileAccess.Write,FileShare.None)){source.CopyTo(dest);dest.Flush(true);}
                    if(File.Exists(output))File.Replace(temporary,output,null);else File.Move(temporary,output);
                }
                if(Digest(output)!=after)throw new IOException("Installation verification failed: "+relative);
                log("event=workshop.file-applied provider="+journal["provider"]+" path="+relative+" operation="+epoch.ToString("N"));
            }
            var actual=new BootstrapPackage(target);
            actual.VerifyInstallLayout();
            ReadNative(actual);
            foreach(var member in actual.Files){using var verified=member.OpenVerified();}
            if(actual.Product!=(string?)journal["provider"])throw new InvalidDataException("Installed package identity changed.");
            File.Move(pending,Path.Combine(staged,"receipt.json"));
            log("event=workshop.installed provider="+actual.Product+" core="+actual.CoreVersion+" operation="+epoch.ToString("N"));
        }
        private static string JobDirectory(string target,bool create=true)
        {
            var parent=Directory.GetParent(target)??throw new InvalidDataException("Invalid package location.");
            string store=Path.Combine(parent.Parent?.FullName??parent.FullName,"AuraPackageJobs");
            using var sha=SHA256.Create();
            string hash=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(target.ToUpperInvariant()))).Replace("-","");
            string result=Path.Combine(store,hash.Substring(0,32));
            if(create)Directory.CreateDirectory(result);
            return result;
        }
        private static string SafePath(string target,string relative)
        {
            var parts=relative.Split('/');
            if(parts.Any(s=>string.IsNullOrWhiteSpace(s)||s=="."||s==".."||s.EndsWith(".",StringComparison.Ordinal)||s!=s.Trim()||
                s.IndexOfAny(Path.GetInvalidFileNameChars())>=0||(s.Equals("ModData",StringComparison.OrdinalIgnoreCase) || s.Equals("ModsData",StringComparison.OrdinalIgnoreCase))||
                s.Equals("Drafts",StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("Invalid release path.");
            string current=target;
            foreach(var component in parts)
            {
                if(Directory.Exists(current)&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked package path.");
                current=Path.Combine(current,component);
            }
            if((File.Exists(current)||Directory.Exists(current))&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked package file.");
            return current;
        }
        private static string? Digest(string path)
        {
            try{using var stream=File.OpenRead(path);return PackageFile.Digest(stream).ToLowerInvariant();}
            catch(FileNotFoundException){return null;}catch(DirectoryNotFoundException){return null;}
        }
    }
}
