using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Aura.Core.Api.Settings;

namespace Aura.Companions.Tests;

internal static partial class InitialRosterChecks
{
    private const string Collection="Terrias/Spirits",Setting="GrantAllSpiritsOnFirstLoad";
    private static T Read<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Message);
    private static void Check(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException("initial-roster: "+message);
        Console.WriteLine("pass initial-roster "+message);
    }

    internal static void Run(string root,string repository,string runtime,bool bag=false,bool warehouse=false)
    {
        string package=Path.GetFullPath(Path.Combine(repository,"src","resource","Terrias"));
        if(warehouse)
        {
            string original=package;
            package=Directory.CreateDirectory(Path.Combine(root,"WarehousePackage")).FullName;
            void Include(string from,string to)
            {
                var path=Path.Combine(package,to);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Copy(Path.Combine(original,from),path,true);
            }
            Include("GUI/Sources/SpiritWarehouse/WishOpening.mp4","Resources/GUI/WishOpening.mp4");
            foreach(string file in Directory.EnumerateFiles(Path.Combine(original,"Resources","Companions"),"*",SearchOption.AllDirectories))
            {
                string path=Path.GetRelativePath(original,file);Include(path,path);
            }
        }
        string directory=Path.Combine(package,"Resources","Companions");
        var files=Directory.EnumerateFiles(warehouse?Path.Combine(package,"Resources"):directory,"*",SearchOption.AllDirectories).ToDictionary(
            file=>Path.GetRelativePath(package,file).Replace('\\','/'),
            file=>new PublishedFile(file,"resource",new FileInfo(file).Length,AtomicFileStore.Digest(File.ReadAllBytes(file))),
            StringComparer.OrdinalIgnoreCase);
        var assembly=Assembly.LoadFrom(runtime);
        var method=assembly.GetType("Terrias.Companions.SpiritProgression",true)!
            .GetMethod("Register",BindingFlags.NonPublic|BindingFlags.Static)!;
        var register=(Func<ICoreSession,Result<Unit>>)method.CreateDelegate(typeof(Func<ICoreSession,Result<Unit>>));
        Action<bool>? setGrant=null;

        Dictionary<string,JToken> Rows(string path,string section)=>
            JObject.Parse(File.ReadAllText(Path.Combine(directory,path)))[section]!.ToDictionary(row=>(string)row["nativeEnemyId"]!,StringComparer.Ordinal);
        var profiles=Rows("spirit-training.json","speciesProfiles");
        var elements=Rows("spirit-elements.json","profiles");
        Check(profiles.Count==58&&profiles.Keys.All(elements.ContainsKey),"58 distinct species with starting elements");
        // Supply the two tables normally populated by the game loader, leaving native lookups intact.
        var enemies=(GameConfigData)Activator.CreateInstance(typeof(GameConfigData),true)!;
        foreach(string id in profiles.Keys)enemies.dataDic.Add(id,new Dictionary<string,string>
            {["Id"]=id,["Name"]=id,["Animation"]="Enemy/"+id,["Hp"]="100",["Attack"]="8",["Defend"]="3"});
        var tables=NativeMap<DataType,GameConfigData>("_tables");
        {
            tables.Add(DataType.Enemy,enemies);
            try
            {
                if(bag||warehouse)
                {
                    if(warehouse)
                    {
                        var preview=Path.Combine(repository,"src/resource/UnityProject/Assets/Preview/SpiritWarehouse/Samples.json");
                        foreach(var hero in JObject.Parse(File.ReadAllText(preview))["spirits"]!)
                            if(enemies.dataDic.TryGetValue((string)hero["nativeEnemyId"]!,out var sample))sample["Name"]=(string)hero["name"]!;
                    }
                    foreach(var (species,name) in new[]{("enemy_10001","普拉提黏黏"),("enemy_10054","使魔猫猫"),("enemy_10043","活性晶簇"),
                        ("enemy_10041","天眷者"),("enemy_10042","吞金兽")})enemies.dataDic[species]["Name"]=name;
                    Open(1,warehouse?"warehouse-owner":"bag-owner",(_,_,_,_)=>{});
                    return;
                }
                CompanionCollectionSnapshot? prior=null;
                Open(1,"owner",(collection,startup,training,carry)=>
                {
                    const string last="Terrias_terrias_boss_second_sun_last_day";
                    var delayed=enemies.dataDic[last];
                    enemies.dataDic.Remove(last);
                    var waiting=startup.GetStatus(Collection);
                    Check(!waiting.IsSuccess&&waiting.Error.Code==CoreErrorCode.SourceUnavailable&&
                        Read(collection.GetCollection(Collection)).Individuals.Count==0,"an incomplete enemy table grants no partial roster");
                    enemies.dataDic.Add(last,delayed);
                    Read(startup.GetStatus(Collection));
                    var granted=Read(collection.GetCollection(Collection));
                    Check(granted.Owner.Id=="owner"&&granted.Individuals.Count==58&&
                        granted.Individuals.Select(x=>x.Id).Distinct().Count()==58&&
                        granted.Individuals.Select(x=>x.OriginalCapture).Distinct().Count()==58&&
                        profiles.Keys.ToHashSet().SetEquals(granted.Individuals.Select(x=>x.Definition)),
                        "one physical individual and one receipt per species on retry");
                    Check(granted.ReservedSlots==0&&granted.Individuals.All(x=>x.IsSettled&&x.OriginalCarrySlot==null&&
                            x.OriginalForm?.Definition==x.Definition&&x.OriginalForm.Animation=="Enemy/"+x.Definition)&&
                        Read(carry.GetRoster(Collection,null)).Slots.SequenceEqual(new string?[6]),
                        "all forms are settled in storage without filling the default team");
                    foreach(string id in new[]{"enemy_10001",last})
                    {
                        var original=granted.Individuals.Single(x=>x.Definition==id);
                        var before=Read(training.GetTraining(Collection,original.Id));
                        Check(before.Element==(string?)elements[id]["element"]&&before.EquippedIntents.Count>=2,
                            "birth element and starting intents match the registered original: "+id);
                        var changed=Read(training.EquipIntent(Collection,original.Id,before.Revision,0,before.EquippedIntents[1],"change/"+id));
                        var after=Read(training.GetTraining(Collection,original.Id));
                        Check(changed.Item==original.Id&&changed.After==original.Revision.Value+1&&after.Element==before.Element&&
                            after.EquippedIntents[0]==before.EquippedIntents[1]&&after.EquippedIntents[1]==before.EquippedIntents[0],
                            "native and Terrias starters can change learned intents without changing their element: "+id);
                    }
                    prior=Read(collection.GetCollection(Collection));
                });
                // A new service graph means CompleteFor cannot conceal a missing on-disk receipt.
                Open(2,"owner",(collection,startup,training,_)=>
                {
                    Read(startup.GetStatus(Collection));
                    setGrant!(false);
                    Read(startup.GetStatus(Collection));
                    var reopened=Read(collection.GetCollection(Collection));
                    Check(reopened.Revision.Equals(prior!.Revision)&&reopened.Individuals.Count==58&&
                        prior.Individuals.Select(x=>x.Id).ToHashSet().SetEquals(reopened.Individuals.Select(x=>x.Id)),
                        "reopening the same profile preserves all IDs and the collection revision");
                    var native=reopened.Individuals.Single(x=>x.Definition=="enemy_10001");
                    var restored=Read(training.GetTraining(Collection,native.Id));
                    Check(restored.Element==(string?)elements[native.Definition]["element"]&&
                        restored.EquippedIntents[0]==(string?)profiles[native.Definition]["defaultIntentIds"]![1]&&
                        typeof(ICompanionTrainingApi).GetMethod("SetElement")==null&&typeof(CompanionTrainingView).GetProperty("AvailableElements")==null,
                        "reopening preserves the learned loadout and the immutable birth element");
                });
                Open(3,"second",(collection,startup,_,_)=>
                {
                    Read(startup.GetStatus(Collection));
                    var disabled=Read(collection.GetCollection(Collection));
                    Check(disabled.Owner.Id=="second"&&disabled.Individuals.Count==0&&disabled.ReservedSlots==0,
                        "a new player who disabled the grant has an empty collection");
                    setGrant!(true);
                    Read(startup.GetStatus(Collection));
                    var enabled=Read(collection.GetCollection(Collection));
                    Check(enabled.Individuals.Count==58&&!enabled.Individuals.Select(x=>x.Id).Intersect(prior!.Individuals.Select(x=>x.Id)).Any(),
                        "disabling did not consume eligibility or share the first player's individuals");
                });
            }
            finally{tables.Remove(DataType.Enemy);}
        }

        void Open(int generation,string owner,Action<ICompanionCollectionApi,ICompanionRosterBootstrapApi,ICompanionTrainingApi,ICompanionCarryApi> verify)
        {
            var world=new RoundServices("initial-roster",generation,root,Console.WriteLine);
            var profile=GameRuntimeData.Instance;
            string? original=profile.PlayerId;
            try
            {
                // Any collection mutation first reconciles outstanding artifact orders for this native profile.
                profile.PlayerId=owner;
                world.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,owner);
                world.Settings.RefreshProfile();
                world.Content.AddPackage("Terrias",assembly.GetName().Version!,package,files);
                var session=world.Bind("Terrias","Runtime");
                var collection=Read(session.GetService<ICompanionCollectionApi>());
                Read(collection.RegisterCollection(new CompanionCollectionDefinition("Spirits",int.MaxValue,6)));
                var draw=warehouse?new WarehouseDraw(Read(session.GetService<ICompanionEquipmentDrawApi>())):null;
                Read(register(new BirthFixture(session,profiles,elements){Draw=draw}));
                var preferences=Read(session.GetService<ISettingsApi>());
                var operations=Read(session.GetService<IOperationApi>());
                var scope=world.Scopes.Root;
                SettingSnapshot Grant()=>Read(preferences.GetEffectiveSetting("Terrias/"+Setting,scope));
                Check(Grant().EffectiveJson=="true","the provider setting is enabled by default");
                setGrant=enabled=>
                {
                    var shown=Grant();
                    var tx=Read(operations.BeginOperation(new OperationRequest(scope,Guid.NewGuid().ToString("N"),
                        world.Scopes.LocalPlayer,"Fixture.Grant"))).Transaction!;
                    Read(preferences.SetPlayerOverride(tx,shown.Key,shown.Revision,enabled?"true":"false"));
                    Check(Read(operations.Commit(tx)).Status==OperationStatus.Committed &&
                        Grant().EffectiveJson==(enabled?"true":"false"),"stored and reread personal grant setting");
                };
                if(owner=="second")setGrant(false);
                if(bag||warehouse)CheckBag(world,session,repository,collection,draw);
                else verify(collection,Read(session.GetService<ICompanionRosterBootstrapApi>()),
                    Read(session.GetService<ICompanionTrainingApi>()),Read(session.GetService<ICompanionCarryApi>()));
            }
            finally{profile.PlayerId=original;world.Close();}
        }
    }

    private static Dictionary<TKey,TValue> NativeMap<TKey,TValue>(string name) where TKey:notnull=>
        (Dictionary<TKey,TValue>)typeof(GameConfigManager).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!
            .GetValue(GameConfigManager.Instance)!;

    // Headless Mono has no compiled Lua action cache. Substitute only the result of the
    // birth check; the real entry point, configuration, published catalogs and writes run.
    private sealed class BirthFixture : ICoreSession,ICompanionTrainingApi
    {
        private readonly ICoreSession session;
        private readonly Dictionary<string,JToken> profiles,elements;
        private CompanionTrainingCatalog catalog=null!;
        public BirthFixture(ICoreSession session,Dictionary<string,JToken> profiles,Dictionary<string,JToken> elements)
            =>(this.session,this.profiles,this.elements)=(session,profiles,elements);
        public ProviderId Provider=>session.Provider;
        public ModuleId Module=>session.Module;
        internal WarehouseDraw? Draw;
        private bool reentryChecked;
        public Result<T> GetService<T>() where T:class=>Draw!=null&&typeof(T)==typeof(ICompanionEquipmentDrawApi)?
            Result<T>.Success((T)(object)Draw):typeof(T)==typeof(ICompanionTrainingApi)
            ?Result<T>.Success((T)(object)this):session.GetService<T>();
        public Result<ScopeRef> GetScope(ScopeKind kind,ScopeRef? parent,OwnerRef owner)=>session.GetScope(kind,parent,owner);
        public Result<CompanionTrainingRegistration> RegisterTraining(CompanionTrainingCatalog declaration)
        {
            var registration=Read(session.GetService<ICompanionTrainingApi>()).RegisterTraining(declaration);
            if(registration.IsSuccess)catalog=registration.Value.Definition;
            return registration;
        }
        public Result<CompanionBirthProfile> GetBirthProfile(string collection,string species,string variant)
        {
            if(!reentryChecked)
            {
                reentryChecked=true;
                var status=Read(session.GetService<ICompanionRosterBootstrapApi>()).GetStatus(collection);
                Check(!status.IsSuccess&&status.Error.Code==CoreErrorCode.Conflict,"recursive bootstrap was not blocked");
                var entries=Read(session.GetService<ICompanionCollectionApi>());
                Read(entries.GetCollection(collection));
                var rejected=entries.RegisterCollection(new CompanionCollectionDefinition("ShouldNotExist",1));
                Check(!rejected.IsSuccess&&rejected.Error.Code==CoreErrorCode.NotAuthorized,"birth callback can register a collection");
            }
            var profile=profiles[species];
            var intent=Read(Read(session.GetService<ICompanionIntentApi>()).GetProfile(collection,species,variant));
            if(intent.Id!=(string?)profile["profileId"])throw new InvalidDataException("No intent profile for "+species);
            return Result<CompanionBirthProfile>.Success(new CompanionBirthProfile((string)profile["speciesId"]!,species,variant,
                profile["defaultIntentIds"]!.Select(x=>(string)x!), (string)profile["initialPassiveId"]!,
                (string)elements[species]["element"]!,intent.Source,catalog));
        }
        public Result<CompanionTrainingRegistration> UpdateTraining(CompanionTrainingRegistration original,CompanionTrainingCatalog next)=>throw new NotSupportedException();
        public Result<Unit> WithdrawTraining(CompanionTrainingRegistration original)=>throw new NotSupportedException();
        public Result<IReadOnlyList<string>> ListCollections()=>throw new NotSupportedException();
        private ICompanionTrainingApi Training=>Read(session.GetService<ICompanionTrainingApi>());
        public Result<CompanionTrainingView> GetTraining(string collection,string individual)=>Training.GetTraining(collection,individual);
        public Result<CompanionDevelopmentReceipt> EquipIntent(string c,string individual,Revision expected,int slot,string ability,string intent)
            =>Training.EquipIntent(c,individual,expected,slot,ability,intent);
        public Result<CompanionDevelopmentReceipt> EquipPassive(string c,string individual,Revision expected,string ability,string intent)
            =>Training.EquipPassive(c,individual,expected,ability,intent);
    }
}
