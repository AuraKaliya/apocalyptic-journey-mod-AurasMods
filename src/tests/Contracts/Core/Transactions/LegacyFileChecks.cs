using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Stage02.Tests
{
    public static partial class TransactionContractChecks
    {
        private static string ProjectRoot()
        {
            foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
                for (var path = new DirectoryInfo(start); path != null; path = path.Parent)
                    if (File.Exists(Path.Combine(path.FullName,"AuraMods.sln"))) return path.FullName;
            throw new DirectoryNotFoundException("Cannot locate the repository's versioned migration fixtures.");
        }

        private static void RegisterProduct(Fixture f,string product,string type)
        {
            string package = Path.Combine(ProjectRoot(),"dist",product,"Runtime",product+".Runtime.dll");
            var assembly=Assembly.LoadFrom(package);
            var register=assembly.GetType(type,true)!.GetMethod("Register",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)!;
            Ok((Result<Unit>)register.Invoke(null,new object[]{f.Files})!);
        }

        private static JObject Import(Fixture f,string kind,string identity,byte[] input,long prior=0)
        {
            var id=new SystemFileId(kind,identity,f.Access.LocalPlayer);
            var file=Ok(f.Files.ImportLegacySystemFile(id,input));
            var first=Ok(f.Files.ReadSystemFile(file)); Check(first.IsDirty && first.Revision.Value==prior,"Import lost its source revision or unexpectedly rewrote the original.");
            var expected=new Dictionary<string,long>{{OperationTargets.File(f.Access.Provider,id),prior}};
            var tx=f.Start("import/"+kind+"/"+identity,expected); f.Save(tx,file,prior); Ok(f.Operations.Commit(tx));
            Ok(f.Files.CloseSystemFile(file,DirtyFilePolicy.RequireClean));
            var reopened=Ok(f.Files.OpenSystemFile(id,true));
            var snapshot=Ok(f.Files.ReadSystemFile(reopened));
            Check(!snapshot.IsDirty && snapshot.Revision.Value==prior+1 && snapshot.SchemaVersion==first.SchemaVersion,"Current envelope did not round-trip.");
            var envelope=JObject.Parse(File.ReadAllText(f.PathFor(id)));
            Check((string?)envelope["format"]=="Aura.SystemFile" && (string?)envelope["owner"]==f.Access.LocalPlayer.Id &&
                (string?)envelope["document"]==identity && (string?)envelope["provider"]==f.Access.Provider.Value,"Envelope lost identity or owner.");
            Ok(f.Files.CloseSystemFile(reopened,DirtyFilePolicy.RequireClean));
            return JObject.Parse(snapshot.Json);
        }

        private static void CheckLegacy(string root)
        {
            using(var f=new Fixture(Path.Combine(root,"generic")))
            {
                var id=f.Id("legacy");
                var ok=Import(f,"Ledger","legacy",System.Text.Encoding.UTF8.GetBytes("{\"version\":1,\"oldValue\":7,\"unknown\":\"source-unavailable\"}"));
                Check((int)ok["value"]! == 7 && (bool)ok["enabled"]! && (string?)ok["unknown"]=="source-unavailable" && ok["info"]==null,
                    "Named migration or schema-declared defaults lost data.");
                var bad=f.Id("bad");
                string path=f.PathFor(bad);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                foreach(var (json,error) in new[]{
                    ("{\"version\":6,\"value\":3}",CoreErrorCode.UnsupportedVersion),
                    ("{\"version\":1,\"other\":3}",CoreErrorCode.UnsupportedVersion),
                    ("{\"version\":1,\"value\":0}",CoreErrorCode.InvalidInput),
                    ("{\"version\":2,\"value\":null}",CoreErrorCode.InvalidInput),
                    ("{broken",CoreErrorCode.InvalidInput)})
                {
                    File.WriteAllText(path,json); var bytes=File.ReadAllBytes(path);
                    Error(f.Files.OpenSystemFile(bad),error);
                    Check(bytes.SequenceEqual(File.ReadAllBytes(path)),"Failed interpretation changed original bytes.");
                    Error(f.Files.CreateSystemFile(bad,"{\"value\":2}"),CoreErrorCode.Conflict);
                }
                var envelope=File.ReadAllText(f.PathFor(id));
                File.WriteAllText(path,envelope);
                Error(f.Files.OpenSystemFile(bad),CoreErrorCode.Conflict);
            }
            var fixtures=Path.Combine(ProjectRoot(),"src","tests","Fixtures","SaveFiles","Legacy");
            using(var f=new Fixture(Path.Combine(root,"aura"),provider:"AuraTools"))
            {
                RegisterProduct(f,"AuraTools","AuraTools.Storage.LegacySettings");
                CheckOwnerEnvelopes(f,fixtures);
                var all=Directory.GetFiles(fixtures,"*.json");
                Check(all.Length>=32,"Shipping format fixtures are missing.");
                foreach(string filename in all)
                {
                    var stem=Path.GetFileNameWithoutExtension(filename);
                    int split=stem.LastIndexOf("-v",StringComparison.Ordinal);
                    string kind=stem.Substring(0,split); if(kind=="AuraTools")kind="AuraToolsSettings";
                    int version=int.Parse(stem.Substring(split+2));
                    var original=File.ReadAllBytes(filename); var old=JObject.Parse(File.ReadAllText(filename));
                    var body=Import(f,kind,stem,original);
                    Check(original.SequenceEqual(File.ReadAllBytes(filename)),"Old release bytes were changed.");
                    if(kind=="LoggingSettings")
                    {
                        Check(!((bool)body["mirrorUnityLog"]!) && !((bool)body["mirrorCommandsLog"]!) &&
                            (string?)body["minimumLevel"]=="Info" && body["enabledSources"]==null,"Historical logging defaults or source gates differ.");
                    }
                    if(kind=="MatchExperienceSettings")
                    {
                        Check((int)body["schemaVersion"]! == 33 && body["damageMeter"]==null && body["matchRecords"]!["statistics"]!=null,
                            "Historical match settings did not produce the records schema.");
                        if(version==1) Check((bool)body["feast"]!["enabled"]!,"Early match settings lost the enabled feast default.");
                        if(version==29) Check((bool)body["matchRecords"]!["enabled"]! == (bool)old["damageMeter"]!["enabled"]! &&
                            (bool)body["matchRecords"]!["statistics"]!["enabled"]! && old["autoBattle"] is JObject && JToken.DeepEquals(old["autoBattle"],body["autoBattle"]),
                            "Legacy meter or unrelated extension was lost.");
                    }
                }
                var tuned=Import(f,"LoggingSettings","custom-log",System.Text.Encoding.UTF8.GetBytes(
                    "{\"schemaVersion\":4,\"fileNamePattern\":\"custom\",\"mirrorUnityLog\":true,\"mirrorCommandsLog\":true,\"enabledSources\":[\"Unity\"],\"minimumLevel\":\"Debug\",\"extra\":9}"));
                Check((bool)tuned["mirrorUnityLog"]! && !(bool)tuned["mirrorCommandsLog"]! && (string?)tuned["minimumLevel"]=="Debug" &&
                    (int)tuned["extra"]! == 9,"Migration collapsed explicit logging preferences.");
                var palette=Import(f,"CardVisualSettings","old-theme",System.Text.Encoding.UTF8.GetBytes(
                    "{\"schemaVersion\":1,\"dynamicEffects\":{\"mod:1\":{\"x\":1},\"mine\":{\"x\":2}},\"dynamicEffectOverrides\":{\"mine\":{\"x\":3}}}"));
                Check(palette["dynamicEffects"]==null && (int)palette["dynamicEffectOverrides"]!["mod:1"]!["x"]! == 1 &&
                    (int)palette["dynamicEffectOverrides"]!["mine"]!["x"]! == 3,"V1 visual map overwrote explicit selection or lost a qualified key.");
                byte[] preset=System.Text.Encoding.UTF8.GetBytes("{\"format\":\"AuraTools.Preset\",\"schemaVersion\":1,\"presetId\":\"preset\",\"modules\":[{\"moduleId\":\"missing-provider\",\"payload\":{\"x\":3}}]}");
                Error(f.Files.ImportLegacySystemFile(new SystemFileId("Preset","other-id",f.Access.LocalPlayer),preset),CoreErrorCode.Conflict);
                var p=Import(f,"Preset","preset",preset);Check((int)p["modules"]![0]!["payload"]!["x"]! == 3,"Unknown preset source was discarded.");
            }
            using(var f=new Fixture(Path.Combine(root,"terrias"),provider:"Terrias"))
            {
                RegisterProduct(f,"Terrias","Terrias.Storage.LegacyCollections");
                const string flat="{\"Version\":11,\"Revision\":9,\"Instances\":[{\"SpiritUid\":\"S1\",\"SpeciesId\":\"addon\",\"Snapshot\":{\"EnemyId\":\"absent-enemy\"},\"Locked\":true,\"Extension\":{\"untouched\":1}}],\"DefaultPartySlots\":[\"S1\"],\"ProcessedCaptureTokens\":{\"op\":\"S1\"}}";
                var result=Import(f,"SpiritCollection","party",System.Text.Encoding.UTF8.GetBytes(flat));
                var spirit=result["Instances"]![0]!;
                Check((string?)spirit["Identity"]!["SpiritUid"]=="S1" && (string?)spirit["Source"]!["Capture"]!["EnemyId"]=="absent-enemy" &&
                    (int)spirit["Growth"]!["Level"]! == 1 && (int)spirit["Growth"]!["Aptitude"]! == 60 && (bool)spirit["Metadata"]!["Locked"]! &&
                    (int)spirit["Extension"]!["untouched"]! == 1 && (string?)result["ProcessedCaptureTokens"]!["op"]=="S1",
                    "Component migration lost identity, references, provenance or known defaults.");
                string bad=flat.Replace("\"Version\":11","\"Version\":12");
                Error(f.Files.ImportLegacySystemFile(new SystemFileId("SpiritCollection","incomplete-v12",f.Access.LocalPlayer),
                    System.Text.Encoding.UTF8.GetBytes(bad)),CoreErrorCode.InvalidInput);
            }
        }

        private static void CheckOwnerEnvelopes(Fixture f,string fixtures)
        {
            // The fields, casing and nesting below are the output of AuraSharedStorageCoordinator.WriteNoLock
            // around WriteOwner, with an optional AuraToolModuleConfigDocument<T> from the original module writer.
            static JObject Wrapped(JObject data) => new JObject { ["schemaVersion"]=1, ["revision"]=17,
                ["updatedUtc"]="2026-10-24T12:04:13.1230000Z", ["updatedBy"]="AuraToolsExp", ["authorityId"]="AuraToolsExp", ["data"]=data };
            static JObject Module(string id,JObject settings) => new JObject { ["schemaVersion"]=1,["moduleId"]=id,
                ["migratedFrom"]="legacy-aggregate",["settings"]=settings };
            static byte[] Bytes(JObject value) => System.Text.Encoding.UTF8.GetBytes(value.ToString(Formatting.Indented));
            JObject Fixture(string name) => JObject.Parse(File.ReadAllText(Path.Combine(fixtures,name)));

            var aggregate=Wrapped(Fixture("AuraTools-v2.json"));
            var original=Bytes(aggregate);
            var imported=Import(f,"AuraToolsSettings","machine-settings",original,17);
            Check(imported["audio"] is JObject && imported["logging"] is JObject,"Real root settings wrapper was interpreted as an empty profile.");
            var rootId=new SystemFileId("AuraToolsSettings","machine-settings",f.Access.LocalPlayer);
            var header=JObject.Parse(File.ReadAllText(f.PathFor(rootId)));
            Check((long)header["revision"]! ==18 && (long)header["legacySource"]!["revision"]! ==17 &&
                (string?)header["legacySource"]!["authorityId"]=="AuraToolsExp" &&
                (string?)header["legacySource"]!["sha256"]==Aura.Foundation.Storage.AtomicFileStore.Digest(original),
                "The old writer, revision or preserved source digest was lost.");
            var log=Wrapped(Module("system.file-logging",Fixture("LoggingSettings-v4.json")));
            log["data"]!["settings"]!["minimumLevel"]="Debug";
            var parsed=Import(f,"LoggingSettings","writer-module",Bytes(log),17);
            Check((string?)parsed["minimumLevel"]=="Debug" && (int)parsed["schemaVersion"]! ==5,"Module payload version or user choice was lost.");
            var split=Wrapped(Module("presentation.battle-bgm",(JObject)Fixture("AudioSettings-v7.json")["battleBgm"]!));
            var partial=Import(f,"ModuleSettings","presentation.battle-bgm",Bytes(split),17);
            Check((string?)partial["moduleId"]=="presentation.battle-bgm" && partial["settings"]!["common"] is JObject,
                "The split module was not kept under its original identity.");
            Error(f.Files.ImportLegacySystemFile(new SystemFileId("AudioSettings","wrong-aggregate",f.Access.LocalPlayer),Bytes(split)),CoreErrorCode.Conflict);
            Error(f.Files.ImportLegacySystemFile(new SystemFileId("ModuleSettings","presentation.character-voice",f.Access.LocalPlayer),Bytes(split)),CoreErrorCode.Conflict);
            Error(f.Files.ImportLegacySystemFile(new SystemFileId("SkinSettings","wrong-module",f.Access.LocalPlayer),Bytes(log)),CoreErrorCode.Conflict);
            Error(f.Files.ImportLegacySystemFile(new SystemFileId("LoggingSettings","foreign-player",new OwnerRef(OwnerKind.Player,"B")),Bytes(log)),CoreErrorCode.NotAuthorized);
            Error(f.Files.ImportLegacySystemFile(new SystemFileId("LoggingSettings","host-owned",new OwnerRef(OwnerKind.Team,"party")),Bytes(log)),CoreErrorCode.NotAuthorized);
            var stray=new SystemFileId("AuraToolsSettings","no-implicit-claim",f.Access.LocalPlayer);
            string path=f.PathFor(stray);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path,original);
            Error(f.Files.OpenSystemFile(stray),CoreErrorCode.NotAuthorized);
            Check(File.ReadAllBytes(path).SequenceEqual(original),"An automatically located machine document changed.");
            foreach (var entry in new (Action<JObject> Corrupt,CoreErrorCode Error)[] {
                (j=>j["schemaVersion"]=2,CoreErrorCode.UnsupportedVersion),(j=>j["data"]!["schemaVersion"]=2,CoreErrorCode.UnsupportedVersion),
                (j=>j["data"]!["settings"]!["schemaVersion"]=65,CoreErrorCode.UnsupportedVersion),(j=>j["revision"]="17",CoreErrorCode.InvalidInput),
                (j=>j["data"]!["settings"]=new JArray(),CoreErrorCode.InvalidInput),(j=>j["updatedUtc"]="yesterday",CoreErrorCode.InvalidInput),
                (j=>j["updatedBy"]="A",CoreErrorCode.Conflict),(j=>j["authorityId"]="another-mod",CoreErrorCode.Conflict) })
            {
                var invalid=(JObject)log.DeepClone();entry.Corrupt(invalid);
                byte[] bytes=Bytes(invalid), before=(byte[])bytes.Clone();
                var id=new SystemFileId("LoggingSettings","invalid-wrapper",f.Access.LocalPlayer);
                Error(f.Files.ImportLegacySystemFile(id,bytes),entry.Error);
                Check(before.SequenceEqual(bytes) && !File.Exists(f.PathFor(id)),"A rejected legacy envelope changed source or destination.");
            }
        }
    }
}
