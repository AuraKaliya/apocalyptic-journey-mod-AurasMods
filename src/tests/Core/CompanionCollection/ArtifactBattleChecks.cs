#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Companions;
using Aura.Core.Companions.Collection;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Companions.Tests;

// Mono has no Unity battle objects. Supply the equipped originals and observed action
// inputs at the same boundaries used by CompanionDeployment and IntentEquipmentBridge.
// Keep registration, validation, threshold selection, rounding and counters in production.
internal static class ArtifactBattleChecks
{
    private const BindingFlags Members=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    private const string Table="Resources/Companions/spirit-artifacts.json",Runtime="Runtime/Terrias.Runtime.dll";
    private const string Damage="damage.single",Heal="heal.single",Block="block.single",Buff="buff.apply";
    private static readonly Type Service=typeof(CompanionProjectionService);
    private static Type Nested(string name)=>Service.GetNestedType(name,BindingFlags.NonPublic)??throw new MissingMemberException(name);
    private static object New(string name)=>Activator.CreateInstance(Nested(name),true)!;
    private static object Call(object? receiver,string name,params object[] args)
    {
        var type=receiver?.GetType()??Service;
        var method=type.GetMethod(name,Members)??throw new MissingMethodException(type.Name,name);
        try{return method.Invoke(receiver,args)!;}
        catch(TargetInvocationException e){throw new InvalidOperationException(name+" failed",e.GetBaseException());}
    }
    private static FieldInfo Field(object item,string name)=>item.GetType().GetField(name,Members)??throw new MissingFieldException(item.GetType().Name,name);
    private static void Put(object item,string name,object value)=>Field(item,name).SetValue(item,value);
    private static T Get<T>(object item,string name)=>(T)Field(item,name).GetValue(item)!;
    private static T Read<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Message);
    private static void Check(bool ok,string example)
    {
        if(!ok)throw new InvalidOperationException("artifact: "+example);
        Console.WriteLine("pass artifact "+example);
    }

    internal static void Run(string root)
    {
        var directory=Directory.CreateDirectory(root);
        while(directory!=null&&!File.Exists(Path.Combine(directory.FullName,"dist","Terrias","CorePackage.json")))directory=directory.Parent;
        if(directory==null)throw new FileNotFoundException("Build the Terrias distribution before the equipment contract.");
        string package=Path.Combine(directory.FullName,"dist","Terrias");
        var manifest=JObject.Parse(File.ReadAllText(Path.Combine(package,"CorePackage.json")));
        var files=new Dictionary<string,PublishedFile>(StringComparer.OrdinalIgnoreCase);
        byte[] Original(string relative)
        {
            var row=manifest["files"]!.Single(t=>(string?)t["path"]==relative);
            string full=Path.Combine(package,relative);
            byte[] bytes=File.ReadAllBytes(full);
            string digest=AtomicFileStore.Digest(bytes);
            Check(bytes.Length==(long)row["size"]!&&digest==(string?)row["sha256"],"published bytes match "+relative);
            files.Add(relative,new PublishedFile(full,(string)row["role"]!,bytes.Length,digest));
            return bytes;
        }
        var implementation=Assembly.Load(Original(Runtime)).GetType("Terrias.Companions.SpiritArtifactWishes",true)!;
        var plan=(EquipmentBattlePlan)implementation.GetMethod("Attributes",Members)!.Invoke(null,null)!;
        var hash=AtomicFileStore.Digest(Original(Table));
        Check(hash==(string?)implementation.GetField("Sha",Members)!.GetRawConstantValue()&&plan.ReadIntentEffects,
            "the shipping product selects this table and its intent rules");
        var catalog=new ContentCatalog(root,Console.WriteLine);
        catalog.AddPackage("Terrias",Version.Parse((string)manifest["productVersion"]!),package,files);
        var scopes=new ScopeCatalog("artifact",1,Console.WriteLine);
        var actor=new SessionAccess(scopes,"Terrias","Runtime",Console.WriteLine);
        var world=new CompanionProjectionService(scopes,new OperationCoordinator(root,Console.WriteLine),
            _=>throw new InvalidOperationException("A single intent calculation must not obtain a new combat snapshot."));
        try
        {
            world.EquipmentResources=catalog.BindResources;
            var version=new Version(1,0,0);
            var source=new PublishedResourceRef(new ResourceId(actor.Provider,"Companion.Artifacts"),version,hash);
            Read(catalog.BindResources(actor).RegisterResource(new ResourceDescriptor(source.Id.LocalId,ResourceKind.Text,version,Table,hash,ResourceSyncPolicy.SyncFromHost)));
            var spec=new EquipmentDrawDefinition("ArtifactWishes","Terrias/Spirits","Terrias/Essence",source).WithBattle(plan);
            var api=world.BindDraws(actor);
            var registered=Read(api.Register(spec));
            Check(ReferenceEquals(registered,Read(api.Register(spec)))&&registered.Pools.Count==3&&registered.Pieces.Count==60&&
                registered.Pieces.GroupBy(p=>p.Set).Count(g=>g.Count()==5)==12,"three original pools, twelve five-slot sets, idempotent registration");
            ReservationRecovery();
            new Cases(world,registered).Run();
        }
        finally{actor.Close();world.Close();catalog.Close();}
    }

    private static void ReservationRecovery()
    {
        const string collection="Terrias/Spirits",catalog="Terrias/ArtifactWishes";
        var initial=new JObject{["individuals"]=new JObject()};
        var d=new CompanionCollectionFile.Development(initial,4);
        string before=(string)Call(null,"DrawBefore",d,catalog);
        var order=New("DrawOrder");
        string id=(string)Call(null,"DrawOrderId",collection,"Terrias","Runtime","A","draw");
        string source=new string('a',64);
        foreach(var pair in new Dictionary<string,object>{
            ["Id"]=id,["Collection"]=collection,["Catalog"]=catalog,["Provider"]="Terrias",["Module"]="Runtime",["Player"]="A",
            ["Person"]="profile",["Intent"]="draw",["Pool"]="pool",["Target"]="set",["Source"]=source,["Material"]="dust",
            ["Revision"]=4L,["Capacity"]=8,["BeforeInventory"]=before
        })Put(order,pair.Key,pair.Value);
        Get<SortedDictionary<string,JObject>>(order,"Items").Add(new string('b',64),new JObject{
            ["affixes"]=new JArray(new JObject()),["catalog"]=catalog,["table"]=source,["material"]="dust",["grade"]=1,["rule"]="flower"
        });
        Put(order,"Proof",Call(order,"Terms"));
        var altered=(JObject)initial.DeepClone();altered["initialRoster"]=new JObject{["version"]=1};
        bool rejected=false;
        try{Call(null,"RestoreReservation",altered,4L,order);}catch(InvalidOperationException e)when(e.InnerException is InvalidDataException){rejected=true;}
        Check(rejected,"orphan cannot be inserted into a different pre-image");
        Call(null,"RestoreReservation",initial,4L,order);
        CompanionRosters.Roster(initial,6,CaptureLedger.Key("adventure","run"));
        var reloaded=new CompanionCollectionFile.Development(JObject.Parse(initial.ToString()),5);
        var stored=Call(null,"ReadOrder",((JObject)Call(null,"WishOrders",reloaded))[id]!);
        Check(Get<string>(stored,"State")=="Prepared"&&Get<string>(stored,"Proof")==Get<string>(order,"Proof")&&reloaded.Items.Count==0,
            "pinning a party preserves the signed pending order without crediting items");
    }

    private sealed class Cases
    {
        private readonly CompanionProjectionService world;
        private readonly EquipmentDrawRegistration registered;
        internal Cases(CompanionProjectionService world,EquipmentDrawRegistration registered)
        {this.world=world;this.registered=registered;}

        // One valid grade-one main roll per physical item. Keep these rolls constant
        // across sets so any change belongs to the set under test.
        private object Gear(IEnumerable<EquipmentDrawPiece> selected, bool reuseIdentity=false)
        {
            var rows=selected.Select(p=>new
            {
                Rule="Terrias/"+p.LocalId,Catalog=registered.Id,Table=registered.Definition.Table.Sha256,
                p.Slot,Item=AtomicFileStore.Key(reuseIdentity?"shared":("original/"+p.LocalId)),Grade=1,Level=1,
                Values=new[]{new {Stat=p.Slot=="flower"?"life":"magic",Amount=p.Slot=="flower"?8:2}}
            });
            object array=JsonConvert.DeserializeObject(JsonConvert.SerializeObject(rows),Nested("GearPiece").MakeArrayType())!;
            return Call(world,"BuildGear",array);
        }
        private EquipmentDrawPiece[] Pieces(string set,int count)=>new[]{"flower","plume","sands","goblet","circlet"}
            .Take(count).Select(slot=>registered.Pieces.Single(p=>p.Slot==slot&&p.Set=="terrias.artifact.set."+set)).ToArray();
        private (object Unit,EquippedBattleStats Stats) Equip(string set,int count)
        {
            object result=Gear(Pieces(set,count));
            var kit=result.GetType().GetProperty("Value")!.GetValue(result)!;
            var body=New("WireUnit");
            Put(body,"SetActions",Call(Get<object>(kit,"Actions"),"ToArray"));
            return (body,(EquippedBattleStats)Call(kit,"View"));
        }
        private static object Plan(object unit,string type="Attack",string kind=Damage,int cost=1,int energy=5,int cd=0,
            int hp=100,int maximum=100,int shield=0,bool confirmed=true,bool debuffed=false,int types=1)
        {
            var x=New("SetIntentContext");
            Put(x,"Type",type);Put(x,"Cost",cost);Put(x,"Energy",energy);Put(x,"Cooldown",cd);
            Put(x,"Health",hp);Put(x,"MaximumHealth",maximum);Put(x,"Shield",shield);Put(x,"HolderConfirmed",confirmed);
            Put(x,"EquippedTypes",types);Put(x,"DebuffedTarget",debuffed);
            Put(x,"Damage",kind==Damage);Put(x,"Heal",kind==Heal);Put(x,"Block",kind==Block);
            return Call(null,"PlanSetEffects",unit,x);
        }
        private static int Value(object plan,string kind=Damage,int raw=100,bool negative=false,bool first=false)=>
            (int)Call(plan,"EffectValue",kind,raw,negative,first);
        private static int Execute(object unit,string action,object plan)=>
            (int)Call(null,"SetExecuted",unit,action,Get<object>(plan,"Consume"));
        private static int Wait(object unit)=>(int)Call(null,"SetWait",unit);
        private static void Hit(object unit,bool self,bool owner)=>Call(null,"SetHit",unit,self,owner);
        private static int Strike(object unit)=>Value(Plan(unit));

        internal void Run()
        {
            var all=new HashSet<string>(StringComparer.Ordinal);
            foreach(string id in registered.Pieces.Select(p=>p.Set).Distinct())
            {
                string set=id.Substring("terrias.artifact.set.".Length);
                var one=Equip(set,1).Stats.AppliedSets;
                var two=Equip(set,2).Stats.AppliedSets;
                var three=Equip(set,3).Stats.AppliedSets;
                var four=Equip(set,4).Stats.AppliedSets;
                var five=Equip(set,5).Stats.AppliedSets;
                Check(one.Count==0&&two.Count==1&&two.SequenceEqual(three)&&four.Count==2&&four.Contains(two[0])&&four.SequenceEqual(five),
                    set+" activates once at two and four physical slots, no extra tier at five");
                all.UnionWith(four);
            }
            Check(all.Count==24,"twenty-four distinct set effects");
            const string glad="gladiators-finale";
            object duplicate=Gear(Pieces(glad,2),reuseIdentity:true);
            Check(!(bool)duplicate.GetType().GetProperty("IsSuccess")!.GetValue(duplicate)!,"the same physical item cannot occupy two slots");
            object occupied=Gear(Pieces(glad,1).Concat(Pieces("golden-troupe",1)));
            Check(!(bool)occupied.GetType().GetProperty("IsSuccess")!.GetValue(occupied)!,"two different flowers cannot occupy the same slot");
            var fighter=Equip(glad,2).Unit;
            Check(Strike(fighter)==108&&Value(Plan(fighter),Damage,7)==8,"Gladiator two pieces: 100 -> 108 and 7 -> 8 on the wearer's attack");
            Check(Strike(Equip(glad,1).Unit)==100&&Strike(Equip(glad,0).Unit)==100&&Value(Plan(fighter,"Interference"))==100&&
                Value(Plan(fighter,"Recovery",Heal),Heal)==100&&Value(Plan(fighter,"Defense",Block),Block)==100,
                "one item, a separate unarmed actor, non-attacks and non-damage have no Gladiator bonus");
            var chain=Equip(glad,4).Unit;
            Check(Strike(chain)==108&&Strike(chain)==108,"planning twice does not consume a consecutive-attack step");
            foreach(int expected in new[]{112,116,120,120})
            {Execute(chain,"Attack",Plan(chain));Check(Strike(chain)==expected,"Gladiator next attack "+expected);}
            Execute(chain,"Defense",Plan(chain,"Defense",Block));
            Check(Strike(chain)==108&&Strike(fighter)==108,"defense breaks the original chain without transferring it");
            OtherSets();
        }

        private void OtherSets()
        {
            var shrine=Equip("shimenawas-reminiscence",4);
            var exact=Plan(shrine.Unit,cost:2,energy:2);var extra=Plan(shrine.Unit,cost:2,energy:3);
            Check(shrine.Stats.AdditionalOrigins.Magic==8&&Get<int>(exact,"Cost")==2&&Value(exact)==100&&
                Get<int>(extra,"Cost")==3&&Value(extra)==118,"Shimenawa +2 magic, spends one extra energy only when available");
            var gold=Equip("golden-troupe",4).Unit;
            Check(Value(Plan(gold,cd:1))==100&&Value(Plan(gold,"Defense",Block,cd:2),Block)==108&&
                Execute(gold,"Attack",Plan(gold))==0&&Execute(gold,"Defense",Plan(gold,"Defense",Block))==0&&
                Execute(gold,"Support",Plan(gold,"Support",Buff))==1,"Golden Troupe cooldown boundary and two actual type changes");
            var hunt=Equip("marechaussee-hunter",4).Unit;
            Check(Value(Plan(hunt,hp:71))==100&&Value(Plan(hunt,hp:70))==108&&Value(Plan(hunt,hp:0,maximum:0))==100,
                "Hunter health threshold requires an observed maximum");
            Hit(hunt,false,true);Check(Strike(hunt)==100,"an owner hit is not a hit on the hunter");
            for(int n=0;n<4;n++)Hit(hunt,true,false);
            Check(Value(Plan(hunt,confirmed:false))==100&&Strike(hunt)==112,"hunter needs the original holder and caps at three");
            Execute(hunt,"Attack",Plan(hunt));Check(Strike(hunt)==100,"hunter stacks consumed once on execution");
            var emblem=Equip("emblem-of-severed-fate",4);
            Check(emblem.Stats.IntentEnergy==1&&Value(Plan(emblem.Unit,cost:0))==100&&Value(Plan(emblem.Unit,cost:2))==108&&
                Value(Plan(emblem.Unit,cost:4))==112,"Emblem energy and actual spend cap");
            var dream=Equip("gilded-dreams",4);
            var o=dream.Stats.AdditionalOrigins;
            Check(o.Magic==7&&o.Spirit==1&&o.Perception==1&&o.Luck==1&&Value(Plan(dream.Unit,types:2))==108&&
                Value(Plan(dream.Unit,types:4))==112,"Gilded Dreams four origins and diversity cap");
            var ocean=Equip("ocean-hued-clam",4).Unit;
            var cure=Plan(ocean,"Recovery",Heal);
            Check(Value(cure,Heal)==110&&Strike(ocean)==100,"Clam recovery bonus without speculative foam");
            Execute(ocean,"Recovery",cure);Check(Strike(ocean)==115,"Clam next attack carries foam");
            Execute(ocean,"Attack",Plan(ocean));Check(Strike(ocean)==100,"foam consumed once");
            var night=Equip("long-nights-oath",4).Unit;
            Check(Wait(night)==1&&Value(Plan(night,"Defense",Block),Block)==115,"Night wait restores one energy and arms the next numeric effect");
            Execute(night,"Defense",Plan(night,"Defense",Block));Check(Strike(night)==100,"night bonus consumed once");
            var guard=Equip("tenacity-of-the-millelith",4);
            Hit(guard.Unit,false,true);Hit(guard.Unit,true,false);Hit(guard.Unit,true,false);
            var protect=Plan(guard.Unit,"Defense",Block);
            Check(guard.Stats.Health==18&&Value(protect,Block)==116&&Strike(guard.Unit)==100,"Tenacity +10 health, owner and wearer hits capped at two");
            Execute(guard.Unit,"Defense",protect);Check(Value(Plan(guard.Unit,"Recovery",Heal),Heal)==100,"guard spent by the original defense");
            var husk=Equip("husk-of-opulent-dreams",4);
            Check(husk.Stats.Armor==3&&Value(Plan(husk.Unit,"Defense",Block),Block)==100&&
                Value(Plan(husk.Unit,"Defense",Block,shield:1),Block)==112,"Husk armor and observed shield boundary");
            var wood=Equip("deepwood-memories",4).Unit;
            var bad=Plan(wood,"Interference",Buff);
            Check(Value(bad,Buff,2,true)==3&&Value(bad,Buff,2,false)==2&&Strike(wood)==100&&Value(Plan(wood,debuffed:true))==112,
                "Deepwood only increases negative layers and damage against a debuffed target");
            var wind=Equip("viridescent-venerer",4);
            Execute(wind.Unit,"Attack",Plan(wind.Unit));var support=Plan(wind.Unit,"Support",Buff);
            Check(wind.Stats.Initiative==5&&Value(support,Buff,1,first:true)==2&&Value(support,Buff,1)==1,"Viridescent speed, first status only");
            Execute(wind.Unit,"Support",support);Check(Strike(wind.Unit)==112,"support arms one attack");
            Execute(wind.Unit,"Attack",Plan(wind.Unit));Check(Strike(wind.Unit)==100,"alternation consumed only on the original execution");
        }
    }
}
