using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Companions;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Companions.Tests;

internal static partial class InitialRosterChecks
{
    private static void CheckBag(RoundServices world,ICoreSession session,string repository,ICompanionCollectionApi collection,WarehouseDraw? warehouse)
    {
        const string deployment="Terrias/SpiritForm";
        // Both panels use the externally built Core assembly here, not editor script serialization.
        var placement=PanelSurface.ReadBounds("{\"entries\":[{\"folder\":\"AnimationLib/失心魔女/Idle\",\"name\":\"失心魔女1\","+
            "\"width\":512,\"height\":512,\"still\":{\"x\":0.25,\"y\":0.125,\"width\":0.375,\"height\":0.5},"+
            "\"visible\":{\"x\":0.25,\"y\":0.125,\"width\":0.375,\"height\":0.625}}]}").entries.Single();
        Check(placement.folder=="AnimationLib/失心魔女/Idle"&&placement.still.x==.25f&&placement.still.height==.5f&&
            placement.visible.height==.625f,"the released reader preserves separate still and animated rectangles");
        Read(Read(session.GetService<ICompanionRosterBootstrapApi>()).GetStatus(Collection));
        var dev=Read(session.GetService<ICompanionDevelopmentApi>());
        var training=Read(session.GetService<ICompanionTrainingApi>());
        var carry=Read(session.GetService<ICompanionCarryApi>());
        var index=Read(session.GetService<ICompanionIndexApi>());
        var people=Read(collection.GetCollection(Collection)).Individuals.ToDictionary(c=>c.Definition,c=>c.Id);
        string slime=people["enemy_10001"],cat=people["enemy_10054"],crystal=people["enemy_10043"];
        var file=Read(world.Collections.RosterFile(world.Scopes.LocalPlayer));
        var data=Path.Combine(repository,"src","resource","Terrias","Resources","Companions","spirit-artifacts.json");
        var archive=JObject.Parse(File.ReadAllText(data));
        var sets=archive["sets"]!;
        var digest=AtomicFileStore.Digest(File.ReadAllBytes(data));
        string Issue(int set,int slot,int serial)
        {
            var piece=sets[set]!["pieces"]![slot]!;
            return Read(dev.GrantEquipment(Collection,"Terrias/"+(string)piece["id"]!,"bag-art/"+serial)).Item;
        }
        var flowers=Enumerable.Range(0,14).Select(i=>Issue(i%sets.Count(),0,i)).ToArray();
        var feather=Issue(0,1,14);
        var slimeView=Read(training.GetTraining(Collection,slime));
        Read(training.EquipIntent(Collection,slime,slimeView.Revision,0,slimeView.EquippedIntents[1],"prior-skill"));
        Read(file.ChangeDevelopment(Collection,"Fixture","Bag","fixture","seed",new JArray(),doc=>{
            var row=(JObject)doc.Individuals[slime]!;
            row["school"]!["element"]="pyro";row["school"]!["elementAssignment"]="explicit-override";
            foreach(var (id,level) in new[]{(slime,12),(crystal,28),(cat,10)})
            {
                var person=(JObject)doc.Individuals[id]!;
                person["growth"]=new JObject{[deployment]=new JObject{["level"]=level,["experience"]=12,["aptitude"]=89,
                    ["profile"]="base-game."+((string)person["species"]!).Substring("enemy_".Length)}};
            }
            foreach(string id in flowers.Append(feather))
            {
                var item=(JObject)doc.Items[id]!;
                item["grade"]=3;item["level"]=5;item["catalog"]="Terrias/ArtifactWishes";item["table"]=digest;
                JObject Roll(string key,int amount)=>new(){["stat"]=key,["value"]=amount};
                item["affixes"]=new JArray(id==feather?Roll("magic",4):Roll("life",18),
                    Roll("magic",2),Roll("speed",1),Roll("life",5),Roll("magic",3));
            }
            return Result<(string,long,long)>.Success((slime,doc.Revision,doc.Revision+1));
        }));
        var view=Read(training.GetTraining(Collection,slime));
        Check(view.Element=="hydro"&&Read(index.ReadIndex(Collection)).Single(i=>i.Id==slime).Element=="hydro"&&
            Read(dev.PreviewLoadout(Collection,slime,deployment)).Abilities!.Element=="hydro",
            "old school overrides cannot change the individual, collection index or deployment");
        Check(Read(file.ReadDevelopment(Collection,d=>Result<bool>.Success((string?)d.Individuals[slime]!["school"]!["element"]=="pyro"))),
            "looking at an older profile does not write it");
        void Equip(string item)=>Read(dev.Equip(Collection,slime,Read(collection.GetIndividual(Collection,slime)).Revision,item,"wear-"+item));
        Equip(flowers[0]);Equip(feather);
        CheckAdmission(world,Read(dev.PreviewLoadout(Collection,slime,deployment)));
        if(warehouse!=null){CheckWarehouse(world,session,repository,collection,slime,cat,flowers,warehouse);return;}

        // Provide the peer's received save identity, leaving all actual personal reads, revisions and writes intact.
        world.Scopes.Authority=()=>false;
        var adventure=world.Scopes.Open(ScopeKind.Adventure,world.Scopes.Root,OwnerRef.System,"bag-run");
        var saves=(Dictionary<ScopeRef,string>)world.Projections.GetType().GetField("saves",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(world.Projections)!;
        saves[adventure]=AtomicFileStore.Key("bag-run");
        world.Views.MapInteractive=_=>true;
        var button=world.Views.Gui.Routes(GuiArea.MapTopBar).Single();
        void Open()=>Read(world.Views.Gui.Invoke(button));
        ViewHost.Instance Screen()=>Read(world.Views.Mount(world.Views.Visible(ViewSurface.Overlay).Single(v=>v.Id.LocalId=="SpiritSchool"),adventure));
        void Press(string key)
        {
            var screen=Screen();
            if(!screen.Components.TryGetValue(key,out var cell)||!cell.Enabled)
                throw new InvalidOperationException("Missing "+key+" in "+string.Join(",",screen.Components.Keys)+" "+Text("Footer/Hint"));
            Read(world.Views.Input(screen,key));
        }
        string Text(string path)=>Screen().Root.Panel!.Parts.Last(p=>p.Type==PanelSheet.Kind.Text&&p.Path==path).Value;
        var frames=new JArray();
        void Capture(string name)
        {
            var screen=Screen();
            var sheet=screen.Root.Panel??throw new InvalidDataException("Panel missing at "+name);
            Check(!screen.Components.Keys.Intersect(new[]{"Browse","Artifacts","Search","Warehouse","Place","Assign","Element"}).Any()&&
                !sheet.Parts.Any(p=>p.Type==PanelSheet.Kind.Button&&p.Path.Contains("Element")),
                name+" uses only the map bag actions");
            frames.Add(new JObject{["name"]=name,["parts"]=JArray.FromObject(sheet.Parts),
                ["poses"]=JArray.FromObject(screen.Root.PanelPortraits!
                    .Select(p=>new{key=p.Key,subject=p.Value.Subject,animated=p.Value.Motion==AppearanceMotion.Frames}))});
        }
        long Revision()=>Read(carry.GetRoster(Collection,adventure)).Revision.Value;
        Check(world.Views.Uses(ViewSurface.Map),"the Terrias-only map window acquires the native map host");
        Open();Capture("Empty");
        Check(!Screen().Components["Slot0"].Enabled&&Text("Team/Heading/Note")=="0 / 6","empty slots have no storage action");
        Press("Back");
        var team=new string?[]{slime,cat,crystal,people["enemy_10041"],null,people["enemy_10042"]};
        Read(carry.SetRoster(Collection,adventure,new Revision(Revision()),team,"test-team"));
        long start=Revision();
        Open();Capture("Attributes");
        Check(Text("Team/Heading/Note")=="5 / 6"&&!Screen().Components["Slot4"].Enabled&&Screen().Components["Slot5"].Enabled,
            "noncontiguous six-slot party and empty slot retained");
        var stale=Screen();
        Press("Stat1");Capture("Sources");Press("Back");Press("PrevMember");Press("NextMember");
        Check(!world.Views.Input(stale,"Select").IsSuccess&&Revision()==start&&Read(dev.GetSelected(adventure,Collection))==null,
            "browsing and a retired input never select a deployment");
        Press("Slot1");Press("Select");Press("Slot0");
        Check(Read(dev.GetSelected(adventure,Collection))==cat,"switching focus preserves the selected individual");
        long beforeChoice=Revision();
        Press("Abilities");Press("Intent0");Press("Pick0");Capture("Intent");Press("Cancel");
        Check(Revision()==beforeChoice&&beforeChoice>start,"deployment recorded and cancelling replacement leaves the collection untouched");
        var before=Read(training.GetTraining(Collection,slime));
        Press("Intent0");Press("Pick0");Press("Apply");
        var changed=Read(training.GetTraining(Collection,slime));
        Check(changed.EquippedIntents[0]!=before.EquippedIntents[0]&&changed.Element=="hydro"&&
            Read(file.ReadDevelopment(Collection,d=>Result<bool>.Success(d.Individuals[slime]!["school"]!["element"]==null))),
            "confirmed learned skill keeps the original element and no longer stores an override");
        Press("Slot1");Capture("CatAbilities");Press("Passive");
        Check(!Screen().Components.ContainsKey("Apply"),"single passive opens only its effect");
        var oldPassive=Read(training.GetTraining(Collection,crystal)).Passive;
        Press("Slot2");Press("Passive");Press("Pick0");Capture("Passive");Press("Apply");
        var revised=Read(training.GetTraining(Collection,crystal));
        Check(revised.Passive!=oldPassive&&revised.Element=="electro","changing a learned passive keeps the original element");
        Press("Slot0");Press("Equipment");Capture("Equipment");
        Press("Next");Capture("LastPage");Press("Previous");
        long beforePreview=Revision();
        Press("Item0");Capture("Compare");Press("Cancel");
        Check(Revision()==beforePreview&&Read(collection.GetIndividual(Collection,slime)).Equipment["flower"]==flowers[0],
            "substats and a cancelled equipment preview never modify the original");
        Press("Item0");Press("Apply");
        Check(Read(collection.GetIndividual(Collection,slime)).Equipment["flower"]!=flowers[0],"confirmation replaces only the selected piece");
        Press("Remove");Capture("Removal");Press("Apply");
        var personAfter=Read(collection.GetIndividual(Collection,slime));
        Check(!personAfter.Equipment.ContainsKey("flower")&&personAfter.Equipment["plume"]==feather,"removal leaves other slots alone");
        Press("Item0");
        var pending=Screen();
        Check(pending.Components["Apply"].Enabled,"a new equipment preview is ready before the party changes");
        team[0]=null;
        Read(carry.SetRoster(Collection,adventure,new Revision(Revision()),team,"other-view-change"));
        var delayed=world.Views.Input(pending,"Apply");
        Check(!delayed.IsSuccess||Text("Footer/Hint").Contains("变化"),"stale command is rejected or reports the underlying roster change");
        Check(!Read(collection.GetIndividual(Collection,slime)).Equipment.ContainsKey("flower")&&
            !Screen().Components.ContainsKey("Apply"),"a removed member cannot commit an outstanding quote");
        Press("Scheduled");Press("Deselect");Press("Close");
        Check(Read(dev.GetSelected(adventure,Collection))==null&&Screen().Root.Kind==ComponentKind.Hidden&&
            Read(carry.GetRoster(Collection,null)).Slots.All(id=>id==null),"close returns to map and does not edit the default party");
        Open();Press("Equipment");Press("Item0");
        var lost=Screen();
        Check(lost.Components["Apply"].Enabled&&!lost.Components["Select"].Enabled,"an open preview cannot also change deployment");
        world.Views.Unmount(lost,sourceLost:true);
        Check(Screen().Root.Kind==ComponentKind.Hidden&&!world.Views.Input(lost,"Apply").IsSuccess&&
            !Read(collection.GetIndividual(Collection,cat)).Equipment.ContainsKey("flower"),"losing the map discards its draft");
        Open();
        Check(!Screen().Components.ContainsKey("Apply"),"reopening discards a previous equipment preview");
        Press("Slot1");Press("Select");Press("Close");

        Read(file.ChangeDevelopment(Collection,"Fixture","Bag","fixture-inventory","missing-item",new JArray(),doc=>{
            doc.Presets["expired"]=new JArray("missing-item");
            return Result<(string,long,long)>.Success((cat,doc.Revision,doc.Revision+1));
        }));
        Open();Press("Equipment");
        Check(Text("Footer/Hint").Contains("装备暂不可用")&&Screen().Components.ContainsKey("Stat1"),
            "a broken equipment preset does not block member attributes");
        Press("Abilities");Press("Close");
        Read(file.ChangeDevelopment(Collection,"Fixture","Bag","fixture-member","missing-member",new JArray(),doc=>{
            doc.Presets.Remove("expired");
            doc.Individuals[cat]!["birth"]!["element"]="hydro";
            doc.Individuals[team[5]!]!["birth"]!["passive"]=doc.Individuals[slime]!["birth"]!["passive"]!.DeepClone();
            doc.Individuals[crystal]!["school"]!["learned"]!.Last!.Replace("not-learned");
            return Result<(string,long,long)>.Success((cat,doc.Revision,doc.Revision+1));
        }));
        Open();
        Check(!Screen().Components["Slot1"].Enabled&&!Screen().Components["Slot2"].Enabled&&
            Screen().Components["Slot3"].Enabled&&!Screen().Components["Slot5"].Enabled&&
            !training.GetTraining(Collection,crystal).IsSuccess&&!training.GetTraining(Collection,team[5]!).IsSuccess,
            "unavailable training or inconsistent birth data isolates only the affected members");
        Press("ClearUnavailable");
        Check(Read(dev.GetSelected(adventure,Collection))==null,"an invalid deployment remains cancellable");
        Press("Close");
        world.Scopes.Close(adventure);
        Check(!world.Views.Gui.Invoke(button).IsSuccess,"closed map entry is stale");
        string folder=Directory.CreateDirectory(Path.Combine(repository,"build","gui","SpiritBagLive")).FullName;
        File.WriteAllText(Path.Combine(folder,"views.json"),new JObject{["frames"]=frames}.ToString(Formatting.None));
    }

    private static void CheckAdmission(RoundServices world,CompanionLoadout model)
    {
        var type=world.Projections.GetType();
        object New(string name)=>Activator.CreateInstance(type.GetNestedType(name,BindingFlags.NonPublic)!,true)!;
        void Set(object o,string key,object value)=>o.GetType().GetField(key)!.SetValue(o,value);
        var offer=New("DeployRequest");
        var traits=type.GetMethod("OfferTraining",BindingFlags.Static|BindingFlags.NonPublic,null,new[]{typeof(CompanionLoadout)},null)!.Invoke(null,new object[]{model})!;
        Set(offer,"School",traits);Set(offer,"Collection",model.Collection);Set(offer,"Species",model.Species);
        Set(offer,"Individual",model.Individual);Set(offer,"Revision",model.IndividualRevision.Value);Set(offer,"GrowthLevel",model.Growth!.Level);
        Result<Unit> Admit()
        {
            var unit=New("WireUnit");Set(unit,"Owner",model.Owner.Id);
            return (Result<Unit>)type.GetMethod("AdmitTraining",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(world.Projections,new[]{offer,unit})!;
        }
        Read(Admit());
        Set(traits,"Element","pyro");
        Check(!Admit().IsSuccess,"the host rejects a different registered element even when every other field is valid");
    }
}
