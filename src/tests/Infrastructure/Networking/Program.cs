using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Aura.Core.Hosting.Bootstrap;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Networking.Tests
{
    internal static class Program
    {
        static int Main(string[] args)
        {
            try
            {
                args[1]=Directory.CreateDirectory(args[1]).FullName;
                switch(args[0])
                {
                    case "workshop-install":TestInstall(args[1],args[2]);break;
                    case "workshop-before":TestInstall(args[1],args[2],true);break;
                    case "workshop-before-new":TestInstall(args[1],args[2],true,true);break;
                    case "workshop-reopen":Reopen(args[1],"Terrias");break;
                    case "workshop-reopen-new":Reopen(args[1],"NewTerrias");break;
                    case "actions":RunContract("NetworkActionContractChecks",args[1]);break;
                    case "consistency":RunContract("ConsistencyContractChecks",args[1]);break;
                    default:throw new ArgumentException("Unknown test group "+args[0]);
                }
                Console.WriteLine("PASS "+args[0]);
                return 0;
            }
            catch(Exception ex){Console.Error.WriteLine(ex.GetBaseException());return 1;}
        }
        private static void RunContract(string fixture,string root)
        {
            var type=typeof(Program).Assembly.GetTypes().Single(t=>t.Name==fixture);
            type.GetMethod("Run",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)!.Invoke(null,new object[]{root});
        }
        private static void Require(bool trueValue,string reason){if(!trueValue)throw new InvalidDataException(reason);}
        private static void CopyPackage(string source,string target)
        {
            Directory.CreateDirectory(target);
            foreach(var path in Directory.EnumerateFiles(source,"*",SearchOption.AllDirectories))
            {
                string output=Path.Combine(target,path.Substring(source.Length+1));
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);File.Copy(path,output);
            }
        }
        private static void Reopen(string root,string directory)
        {
            string live=Path.Combine(root,"Game","Mods",directory);
            Require(VerifiedPackageUpdate.RecoverPending(Path.GetDirectoryName(live)!,Console.WriteLine).Contains(live),"Startup did not discover the interrupted job for a disabled package.");
            Require(!VerifiedPackageUpdate.Recover(live,Console.WriteLine),"A completed update replayed twice.");
            RequireReceipts(root,1);
            var verified=new BootstrapPackage(live);
            foreach(var member in verified.Files){using var input=member.OpenVerified();}
            var native=JObject.Parse(File.ReadAllText(Path.Combine(live,"ModConfig.json")));
            Require((string?)native["ModVersion"]=="3.4.5" && verified.ProductVersion==new Version(3,4,5,0) && (bool?)native["Enabled"]==false &&
                File.ReadAllText(Path.Combine(root,"Game","ModsData","AuraCore","Player","draft.json"))=="personal draft","Fresh-process recovery damaged release or private state.");
        }
        private static void RequireReceipts(string root,int count)
        {
            var store=Path.Combine(root,"Game","AuraPackageJobs");
            var receipts=Directory.GetFiles(store,"receipt.json",SearchOption.AllDirectories);
            Require(receipts.Length==count&&!Directory.GetFiles(store,"pending.json",SearchOption.AllDirectories).Any(),"Update receipt or pending journal incorrect");
            foreach(var receipt in receipts)
            {
                string job=Path.GetDirectoryName(receipt)!;
                Require(!Directory.GetFiles(job).Any(f=>Path.GetFileName(f).All(char.IsDigit)),"Completed installation retained numbered inputs");
                Require((string?)JObject.Parse(File.ReadAllText(receipt))["epoch"]==Path.GetFileName(job),"Wrong receipt origin");
            }
        }
        private static void TestInstall(string root,string distribution,bool terminateProcess=false,bool missingTarget=false)
        {
            string live=Path.Combine(root,"Game","Mods","Terrias"),workshop=Path.Combine(root,"Workshop","Terrias");
            CopyPackage(distribution,live);CopyPackage(distribution,workshop);
            var stock=new BootstrapPackage(live);
            string name=Path.Combine(live,"ModConfig.json");
            var native=JObject.Parse(File.ReadAllText(name));native["Enabled"]=false;File.WriteAllText(name,native.ToString());
            string draft=Path.Combine(root,"Game","ModsData","AuraCore","Player","draft.json");Directory.CreateDirectory(Path.GetDirectoryName(draft)!);
            File.WriteAllText(draft,"personal draft");File.WriteAllText(Path.Combine(live,"notes.txt"),"keep local file");
            string newAsset="Resources/Media/example.txt";
            byte[] asset=Encoding.UTF8.GetBytes("verified new release");
            var incoming=JObject.Parse(File.ReadAllText(Path.Combine(workshop,"CorePackage.json")));
            var files=(JArray)incoming["files"]!;
            var removed=files.Children<JObject>().First(n=>(string?)n["role"]=="resource");string obsolete=(string)removed["path"]!;removed.Remove();
            using var sha=SHA256.Create();
            files.Add(new JObject{["path"]=newAsset,["role"]="resource",["sha256"]=BitConverter.ToString(sha.ComputeHash(asset)).Replace("-","").ToLowerInvariant(),["size"]=asset.Length});
            incoming["productVersion"]="3.4.5";
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(workshop,newAsset))!);File.WriteAllBytes(Path.Combine(workshop,newAsset),asset);
            File.WriteAllText(Path.Combine(workshop,"CorePackage.json"),incoming.ToString(Formatting.None));
            try{VerifiedPackageUpdate.Apply(live,workshop,"Terrias",Console.WriteLine);throw new Exception("Mismatched native release version was accepted.");}
            catch(InvalidDataException){}
            var metadata=JObject.Parse(File.ReadAllText(Path.Combine(workshop,"ModConfig.json")));
            metadata["ModVersion"]="3.4.5";File.WriteAllText(Path.Combine(workshop,"ModConfig.json"),metadata.ToString());
            foreach(string invalid in new[]{"missing-entry","nested-drafts"})
            {
                var broken=(JObject)incoming.DeepClone();
                var listed=(JArray)broken["files"]!;
                if(invalid=="missing-entry")listed.Children<JObject>().Single(i=>(string?)i["role"]=="entry").Remove();
                else listed.Add(new JObject{["path"]="Resources/Drafts/private.json",["role"]="resource",["sha256"]=new string('0',64),["size"]=1});
                File.WriteAllText(Path.Combine(workshop,"CorePackage.json"),broken.ToString(Formatting.None));
                try{VerifiedPackageUpdate.Apply(live,workshop,"Terrias",Console.WriteLine);throw new Exception("Invalid package accepted: "+invalid);}
                catch(InvalidDataException){}
                Require(new BootstrapPackage(live).ManifestDigest==stock.ManifestDigest,"Rejected release changed the installed package.");
            }
            File.WriteAllText(Path.Combine(workshop,"CorePackage.json"),incoming.ToString(Formatting.None));
            try{VerifiedPackageUpdate.Apply(live,workshop,"Other",Console.WriteLine);throw new Exception("Wrong package identity was accepted.");}
            catch(InvalidDataException){}
            int writes=0;
            try
            {
                string destination=missingTarget?Path.Combine(root,"Game","Mods","NewTerrias"):live;
                VerifiedPackageUpdate.Apply(destination,workshop,"Terrias",line=>{
                    Console.WriteLine(line);
                    if(!line.StartsWith("event=workshop.file-applied") || ++writes!=1)return;
                    if(terminateProcess)Environment.Exit(86);
                    throw new EndOfStreamException("Simulated interrupted installation");
                });
                throw new Exception("Expected a physical write before interruption.");
            }
            catch(EndOfStreamException){}
            string pending=Directory.GetFiles(Path.Combine(root,"Game","AuraPackageJobs"),"pending.json",SearchOption.AllDirectories).Single();
            var interrupted=JObject.Parse(File.ReadAllText(pending));
            var job=Path.Combine(Path.GetDirectoryName(pending)!,(string)interrupted["epoch"]!);
            var inputs=Directory.GetFiles(job).Where(f=>Path.GetFileName(f).All(char.IsDigit)).ToArray();
            Require(inputs.Length>0&&inputs.Length<stock.Files.Count(),"Recovery inputs missing or unchanged release copied wholesale.");
            string unknown=Path.Combine(job,"owner-note.txt");File.WriteAllText(unknown,"keep");
            Require(writes==1 && VerifiedPackageUpdate.Recover(live,Console.WriteLine),"Interrupted release did not resume.");
            Require(!VerifiedPackageUpdate.Recover(live,Console.WriteLine),"Reopening a finished job repeated the update.");
            RequireReceipts(root,1);
            Require(File.ReadAllText(unknown)=="keep","Removed unrelated job contents");
            var actual=new BootstrapPackage(live);
            foreach(var file in actual.Files){using var verified=file.OpenVerified();}
            Require(File.ReadAllBytes(Path.Combine(live,newAsset)).SequenceEqual(asset) && !File.Exists(Path.Combine(live,obsolete)) &&
                !((bool)JObject.Parse(File.ReadAllText(name))["Enabled"]!) && File.ReadAllText(draft)=="personal draft" &&
                File.ReadAllText(Path.Combine(live,"notes.txt"))=="keep local file","Package files, native Enabled or private files diverged.");
            VerifiedPackageUpdate.Apply(live,workshop,"Terrias",line=>Require(!line.StartsWith("event=workshop.file-applied"),"Unchanged reinstall rewrote a file"));
            RequireReceipts(root,2);
            incoming["productVersion"]="3.4.6";metadata["ModVersion"]="3.4.6";
            File.WriteAllText(Path.Combine(workshop,"CorePackage.json"),incoming.ToString(Formatting.None));
            File.WriteAllText(Path.Combine(workshop,"ModConfig.json"),metadata.ToString());
            VerifiedPackageUpdate.Apply(live,workshop,"Terrias",Console.WriteLine);
            RequireReceipts(root,3);
            actual=new BootstrapPackage(live);
            Require(actual.ProductVersion==new Version(3,4,6,0),"Second verified update did not install");
            File.WriteAllText(Path.Combine(live,newAsset),"local change");
            try{VerifiedPackageUpdate.Apply(live,workshop,"Terrias",Console.WriteLine);throw new Exception("Changed installed asset was overwritten.");}
            catch(InvalidDataException){}
            Require(File.ReadAllText(Path.Combine(live,newAsset))=="local change","Local changes were lost");
            File.WriteAllBytes(Path.Combine(live,newAsset),asset);
            File.WriteAllText(Path.Combine(workshop,newAsset),"changed after publication");
            try{VerifiedPackageUpdate.Apply(live,workshop,"Terrias",Console.WriteLine);throw new Exception("Damaged workshop source was installed.");}
            catch(InvalidDataException){}
            Require(new BootstrapPackage(live).ManifestDigest==actual.ManifestDigest,"Rejected source changed the installed release.");
        }
    }
}
