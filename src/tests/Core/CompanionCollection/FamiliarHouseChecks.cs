using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Companions;
using Aura.Core.Content.Catalog;
using Aura.Tests;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch.Mod;

namespace Aura.Companions.Tests;

internal static partial class InitialRosterChecks
{
    internal static void RunHouse(string root,string repository,string runtime)
    {
        const string plan="Terrias/Familiars",player="house-owner",crow="Partner_10001",cat="Partner_10004",dusk="Terrias_terrias_dusk";
        var package=Path.GetFullPath(Path.Combine(repository,"src/resource/Terrias"));
        var files=new[]{"Partner/Terrias/dusk","Partner/Terrias/dusk_choice","Partner/Terrias/RenKui","Partner/Terrias/RenKui_choice",
            "Partner/Terrias/桑多涅喵","Partner/Terrias/桑多涅喵_choice","Buff/Terrias/huanghun_1","Buff/Loneer/renkui_1","Buff/GenshinImpact/哥！伦！比！娅！"}
            .Select(f=>"ModResource/Images/"+f+".png").ToDictionary(f=>f,f=>{
                string path=Path.Combine(package,f);
                return new PublishedFile(path,"resource",new FileInfo(path).Length,AtomicFileStore.Digest(File.ReadAllBytes(path)));
            },StringComparer.OrdinalIgnoreCase);
        var assembly=Assembly.LoadFrom(runtime);
        var register=(Func<ICoreSession,ScopeRef,IFamiliarTrainingApi,IResourceApi,Result<Unit>>)assembly
            .GetType("Terrias.Companions.FamiliarArchive",true)!.GetMethod("Register",BindingFlags.NonPublic|BindingFlags.Static)!
            .CreateDelegate(typeof(Func<ICoreSession,ScopeRef,IFamiliarTrainingApi,IResourceApi,Result<Unit>>));
        var rules=new FamiliarTrainingPlan("Familiars","1",File.ReadAllText(Path.Combine(package,"Resources/Familiars/Growth.json")));
        var catalog=new TrainingCatalog("Terrias",rules);
        var extended=JObject.Parse(rules.RegistryJson);
        var profiles=(JArray)extended["speciesProfiles"]!;
        profiles.Add(new JObject{["fullSpeciesId"]="Other_10001",["speciesId"]="10001",["displayName"]="报丧偈羽"});
        TrainingCatalog Variants()=>new("Terrias",new FamiliarTrainingPlan("Familiars","1",extended.ToString()));
        var both=Variants();
        var exclusive=both.Traits[both.SpeciesById[crow].FinalBlessingIds.First()];
        Check(both.Allows(exclusive,crow)&&!both.Allows(exclusive,"Other_10001"),"a matching provider-local number cannot claim a native blessing");
        profiles.Single(p=>(string?)p["fullSpeciesId"]=="10001").Remove();
        Check(Variants().Definition("10001")==null,"a removed native profile does not resolve to a different provider");
        // Only the host content rows are fixtures. All personal records, offers, commits and commands use the runtime.
        var native=new ContentTableFixture();
        // Give the host the actual Partner.csv spellings. The UI samples must match its output.
        using var csv=new System.Data.DataTable();
        const string folderPath="Icon/UI_Icons/Native/战备/战备3.0/战备3.0/";
        csv.Columns.Add();csv.Columns.Add();csv.Columns.Add();
        csv.Rows.Add("Id","ChoiceIcon","CareerImage");csv.Rows.Add("编号","玩偶图标","战备原画");
        foreach(var (row,image) in new[]{("10001","乌鸦"),("*10002","黑猫"),("10003","噩梦原型"),("*10004","使魔猫猫"),("*10005","小克莉斯娜")})
            csv.Rows.Add(row,folderPath+"散件1/"+image,folderPath+image);
        var partners=new GameConfigData(csv,"Partner");
        Check(partners.LockedIds.SetEquals(new[]{"Partner_10002",cat,"Partner_10005"})&&partners.dataDic.Count==5,
            "host separates partner unlock flags from the prefixed row id");
        var samples=JObject.Parse(File.ReadAllText(Path.Combine(repository,"src/resource/UnityProject/Assets/Preview/FamiliarHouse/Samples.json")));
        foreach(var member in samples["members"]!)
        {
            string id=(string)member["id"]!,source=(string)member["portrait"]!;
            var row=source.StartsWith("Host/",StringComparison.Ordinal)?partners.dataDic[id]:null;
            native.AdditionalRows.Add(new NativeDefinition(ContentKind.Partner,id,ContentSource.Game,"Game",new Dictionary<string,string>{
                ["Id"]=row?["Id"]??id,["Name"]=(string)member["species"]!,["Description"]=(string)member["story"]!,
                ["Passive1"]="<name>"+member["trait"]+"</name><des>"+member["description"]+"</des>",
                ["Model"]="Icon/Pattern/黑猫",["ChoiceIcon"]=row?["ChoiceIcon"]??"",
                ["CareerImage"]=row?["CareerImage"]??"Mods/"+source.Substring(0,source.Length-4)
            }));
        }
        foreach(var (id,name) in new[]{("buff_evergreen","自愈"),("buff_resilient","强韧"),("buff_keenedge","锋锐"),
            ("buff_vulnerability","易伤"),("buff_fast","敏锐"),("buff_cycle","循环"),("buff_bleeding","流血"),
            ("buff_burn","灼烧"),("buff_elements","元素"),("buff_impregnable","坚毅"),("buff_contagion","连斩"),
            ("buff_chrysalis","庇护"),("buff_rebirth","重生"),("buff_extraordinary","超凡"),("SpecialBuff_Crow","报丧偈羽"),
            ("buff_Soul","灵魂"),("SpecialBuff_meow","冥界追魂"),("buff_DoomPower","厄运魔能"),("blessing_40","复合厄运"),
            ("Terrias_terrias_gathered_flame","聚焰"),("Terrias_terrias_dusk_afterheat_recovery_trait","余热回收"),
            ("Terrias_terrias_starlight","星辉"),("Terrias_terrias_solar_radiance","日耀"),
            ("Terrias_terrias_moonlight","月华"),("Terrias_terrias_star_clay_body","星泥傀身")})
            native.AdditionalRows.Add(new NativeDefinition(ContentKind.Buff,id,ContentSource.Game,"Game",new Dictionary<string,string>{{"Id",id},{"Name",name}}));
        var world=new RoundServices("familiar-house",1,root,Console.WriteLine);
        var profile=GameRuntimeData.Instance;string? original=profile.PlayerId;
        try
        {
            profile.PlayerId=player;
            var owner=world.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,player);
            world.Content.AddPackage("Terrias",assembly.GetName().Version!,package,files);
            world.Content.AttachNative(native);
            var session=world.Bind("Terrias","Runtime");var scope=world.Scopes.Root;
            var training=Read(session.GetService<IFamiliarTrainingApi>());
            var selection=Read(session.GetService<IFamiliarSelectionApi>());
            Read(selection.Register(new FamiliarSpecies("SandroneCat","Terrias_terrias_sandrone_cat",
                "Terrias_terrias_sandrone_cat_placeholder",true).WithArchive("Familiars","桑多涅喵")));
            Read(training.Register(rules));
            Read(register(session,scope,training,Read(session.GetService<IResourceApi>())));
            var media=(ICharacterAppearanceApi)Read(session.GetService<IPresentationApi>());
            var archive=world.Views.Archives.Pages["Terrias/Familiars"];
            var book=archive.Book!;
            var store=(FamiliarTrainingStore)typeof(FamiliarSelectionService).GetField("trainingStore",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(world.Familiars)!;
            FamiliarRosterSnapshot Roster()=>Read(training.GetOwnRoster(scope,plan));
            TrainedFamiliar Current(string id)=>Roster().Members.Single(x=>x.Partner==id);
            void Seed(string operation,Action<JObject> write)=>Read(store.Write(owner,player,plan,operation,FamiliarTrainingStore.Key(operation),Roster().Revision.Value,write));
            Check(Roster().Members.Count==8,"house includes seven profiles and the declared extra species");
            var history=(IFamiliarHistoryApi)training;
            foreach(string key in partners.dataDic.Keys)
            {
                var spec=catalog.SpeciesById[key];
                var finals=Read(history.Guide(scope,plan,key)).Where(t=>t.Category=="final-species"&&t.SpeciesAllowed).Select(t=>t.Blessing.Id);
                Check(Current(key).Name==spec.DisplayName&&spec.FinalBlessingIds.Length==3&&finals.ToHashSet().SetEquals(spec.FinalBlessingIds),
                    "native profile and species-specific blessings "+key);
            }
            Seed("played",doc=>{
                var first=new FamiliarBody{Partner=crow,Name=crow,Experience=9,Aptitude=99};
                FamiliarTrainingStore.Put(doc,first);
                var extra=FamiliarBody.Fresh(dusk,catalog);extra.Experience=15;FamiliarTrainingStore.Put(doc,extra);
            });
            var frames=new JArray();
            var played=Roster();
            Read(book.OpenPanel!());Press("Switch");Capture("Restored");
            Check(played.Members.Count==8&&Current(crow).Name=="报丧偈羽"&&Current(crow).Aptitude==99&&Current(crow).Experience==9&&
                Current(dusk).Experience==15&&Text("Detail/Scroll/Viewport/Content/Overview/TraitName")=="报丧偈羽"&&
                Text("Detail/Scroll/Viewport/Content/Profile/Points")=="9 / 20"&&Roster().Revision.Value==played.Revision.Value,
                "played native partner appears once, with its earned progress, art and passive, without writing on open");
            var lines=Read(archive.Open())("",0,0);
            foreach(var pair in partners.dataDic)
            {
                var line=lines.Single(l=>l.Key==pair.Key);
                var sample=samples["members"]!.Single(m=>(string?)m["id"]==pair.Key);
                Press("Member"+played.Members.ToList().FindIndex(m=>m.Partner==pair.Key));
                Check(Read(media.ResolveAppearance(scope,line.Avatar!)).Image=="game:sprite/"+pair.Value["ChoiceIcon"]&&
                    Read(media.ResolveAppearance(scope,line.Portrait!)).Image=="game:sprite/"+pair.Value["CareerImage"]&&
                    Text("Detail/Scroll/Viewport/Content/Overview/TraitName")==(string?)sample["trait"]&&
                    Screen().Root.Panel!.Parts.Any(p=>p.Type==PanelSheet.Kind.Resource&&p.Path.EndsWith("/Overview/TraitIcon",StringComparison.Ordinal)&&
                        "Host/GameResources/"+p.Value+".png"==(string?)sample["icon"]),
                    "native archive avatar, illustration, passive and icon "+pair.Key);
                if(pair.Key!=crow)Capture(pair.Key);
            }
            book.DismissPanel!();
            Seed("levels",doc=>{
                doc["rules"]![catalog.Signature]=JObject.FromObject(rules);
                var c=FamiliarBody.Fresh(crow,catalog);c.Aptitude=82;c.Level=2;catalog.Offer(c);FamiliarTrainingStore.Put(doc,c);
                var b=FamiliarBody.Fresh(dusk,catalog);b.Aptitude=58;b.Level=10;
                b.Growth.AddRange(new[]{"*familiar_guard_paw","*familiar_first_aid","*familiar_coin_nose"});
                catalog.Offer(b);FamiliarTrainingStore.Put(doc,b);
            });
            ViewHost.Instance Screen()=>Read(world.Views.Mount(world.Views.Visible(ViewSurface.Overlay)
                .Single(x=>x.Id.LocalId=="FamiliarHouse"),scope));
            string Text(string path)=>Screen().Root.Panel!.Parts.LastOrDefault(x=>x.Path==path&&x.Type==PanelSheet.Kind.Text).Value??"";
            void Press(string key,string? value=null)
            {
                var screen=Screen();
                if(!screen.Components.TryGetValue(key,out var component)||!component.Enabled)
                    throw new InvalidOperationException("Missing "+key+" "+Text("Hint")+" "+Text("Footer/Hint")+" "+string.Join(",",screen.Components.Keys));
                Read(world.Views.Input(screen,key,value));
            }
            void Capture(string name)
            {
                var view=Screen().Root;var panel=view.Panel!;
                Check(panel.Bundle==book.Bundle&&panel.Prefab==book.Prefab&&panel.Parts.Count<1024&&
                    !panel.Parts.Any(x=>(x.Type is PanelSheet.Kind.Text or PanelSheet.Kind.Effect or PanelSheet.Kind.Button)&&
                        (x.Value.Contains("*familiar_")||x.Value.Contains("{buff_"))),
                    "familiar house "+name+" ("+panel.Parts.Count+")");
                if(panel.Parts.Any(p=>p.Path=="Overlay"&&p.Type==PanelSheet.Kind.Visible&&p.Enabled)&&
                    panel.Parts.Any(p=>p.Type==PanelSheet.Kind.Shortcut&&p.Key!="Back"||p.Type==PanelSheet.Kind.Viewport&&p.Path=="Detail/Scroll"))
                    throw new InvalidOperationException("Modal retained a background shortcut: "+name);
                if(name=="Guide"&&!panel.Parts.Any(p=>p.Type==PanelSheet.Kind.Resource&&p.Value=="Terrias/Archive.DuskTrait"))
                    throw new InvalidOperationException("Missing published house icon");
                var poses=new JArray();
                foreach(var (key,request) in view.PanelPortraits!)
                {
                    CheckPose(key,request);
                    var resolved=media.ResolveAppearance(scope,request);
                    if(key.StartsWith("Other_",StringComparison.Ordinal)&&!resolved.IsSuccess)
                    {
                        poses.Add(new JObject{["key"]=key,["subject"]=""});
                        continue;
                    }
                    if(!resolved.IsSuccess)throw new InvalidOperationException("Failed portrait "+key+": "+resolved.Error.Message);
                    var image=resolved.Value.Image;
                    if(partners.dataDic.TryGetValue(key,out var row)&&image!="game:sprite/"+row["CareerImage"])
                        throw new InvalidOperationException("Expected native preparation artwork for "+key+" got "+image);
                    poses.Add(new JObject{["key"]=key,["subject"]=image});
                }
                frames.Add(new JObject{["name"]=name,["prefab"]=panel.Prefab,["parts"]=JArray.FromObject(panel.Parts),["poses"]=poses});
            }
            void CheckPose(string key,CharacterAppearance request)
            {
                if(request.Use!=ResourceUse.FamiliarPortrait||request.Motion!=AppearanceMotion.Still||request.Subject!=key)
                    throw new InvalidOperationException("Unexpected familiar appearance "+key);
                if(key==dusk&&(request.Published==null||media.ResolveAppearance(scope,
                    new CharacterAppearance(crow,ResourceUse.FamiliarPortrait,published:request.Published)).IsSuccess))
                    throw new InvalidOperationException("Wrong subject accepted for published portrait");
            }
            Read(book.OpenPanel!());Capture("Home");
            Check(Screen().Root.PanelPortraits!.Count==8&&book.PanelVisible!(),"house portal shows all eight originals");
            var stale=Screen();Press("Switch");Capture("Roster");
            Press("Search","无匹配");Capture("Empty");
            Check(!world.Views.Input(stale,"Member0").IsSuccess,"prior bindings retire on refresh");
            Press("ClearFilters");Press("Switch");Press("Search","猫猫");Capture("Search");Press("Portrait");Capture("Portrait");Press("Back");
            Press("Rename");Press("Nickname"," ");Check(!Screen().Components["Apply"].Enabled,"blank nickname blocked");
            Press("Nickname","月影");Capture("Rename");Press("Cancel");
            Check(Current(cat).Name=="使魔猫猫","cancel leaves nickname untouched");
            Press("Rename");Press("Nickname","月影");Press("Apply");
            Check(Current(cat).Name=="月影"&&Current(crow).Name!="月影","only the selected species is renamed");
            Press("ClearSearch");Press("Filter");Capture("Filters");Press("Option1");
            Press("Search","报丧");Press("Tab1");Capture("Growth");Press("Primary");Capture("Blessings");
            Check(!Screen().Components["Primary"].Enabled&&Current(crow).Pending!.Options.Count==3,"no implicit blessing");
            Press("Choice1");Press("Primary");Capture("Confirmation");Press("Cancel");
            var originalChoice=Current(crow).Pending!;
            Press("Primary");var old=Screen();
            Read(training.Rename(scope,plan,cat,"星月",Roster().Revision,"external-edit"));Press("Apply");
            Check(Current(crow).Pending!.Id==originalChoice.Id&&Current(crow).Blessings.Count==0&&!world.Views.Input(old,"Apply").IsSuccess,
                "stale revision rejects the shown choice without a reroll or replay");
            Press("Choice1");Press("Primary");Press("Apply");
            Check(Current(crow).Blessings.Single().Id==originalChoice.Options[1].Id&&Current(crow).Pending==null,
                "selecting a frozen blessing refreshes the selected member after filter exit");
            Press("Owned0");Capture("Blessing");Press("Apply");Capture("Guide");
            Press("Kind2");Press("Species");Press("Lookup","无匹配");Capture("GuideEmpty");Press("ClearLookup");Capture("FinalGuide");Press("Back");
            Press("Search","黄昏");Capture("FinalChoice");Press("Choice0");Press("Primary");Press("Apply");
            Press("Tab3");Capture("Rebirth");Press("Primary");Capture("Restart");Press("Back");
            var before=Current(dusk);
            Check(before.Level==10&&before.Blessings.Count==4&&before.Pending==null,"cancelling protects the completed cycle");
            Press("Primary");Press("Apply");var after=Current(dusk);
            Check(after.Rebirths==before.Rebirths+1&&after.Level==1&&after.Name==before.Name&&after.Blessings.Count==0,
                "rebirth archives exactly one completed cycle");
            Press("History");Capture("History");
            Check(Text("Overlay/History/Record/Entry3/Name")==before.Blessings[3].Name,"history contains the recorded final blessing");
            Press("Dismiss");Press("ClearSearch");Press("Tab0");Press("NextMember");Press("PrevMember");Press("Back");
            Check(!book.PanelVisible!(),"back closes the house");
            Seed("missing",doc=>{
                var b=FamiliarTrainingStore.Body(doc,cat,catalog);b.Level=2;catalog.Offer(b);
                b.OfferSource=new string('f',64);FamiliarTrainingStore.Put(doc,b);
                var oldBody=FamiliarBody.Fresh("10003",catalog);oldBody.Level=10; // Saved under the original short row id.
                oldBody.Growth.AddRange(new[]{"*familiar_discontinued","*familiar_first_aid","*familiar_coin_nose"});
                oldBody.Final="*familiar_nightmare_energy";
                for(int cycle=0;cycle<3;cycle++){oldBody.Rebirth=cycle;FamiliarTrainingStore.Remember(doc,oldBody,catalog);}
                oldBody.Rebirth=3;FamiliarTrainingStore.Put(doc,oldBody);
            });
            Read(book.OpenPanel!());Press("Search","星月");Press("Tab2");Capture("Unavailable");
            Check(!Screen().Components["Primary"].Enabled&&!Screen().Components.ContainsKey("Choice0")&&Current(cat).PendingUnavailable!=null,
                "unavailable frozen candidate stays locked");
            Press("Search","噩梦");Press("Owned0");Capture("Retired");Press("Dismiss");
            Press("History");Press("Round2");Capture("PastCycle");
            Check(Text("Overlay/History/Record/Heading/Title")=="第 1 轮"&&Text("Overlay/History/Record/Entry0/Name")=="祝福资料暂缺",
                "older cycles remain accessible without leaking a retired identifier");
            book.DismissPanel!();
            var activeCrow=Current(crow);
            Seed("aliases",doc=>{
                doc["bodies"]![crow]!["Name"]=crow;
                FamiliarTrainingStore.Put(doc,new FamiliarBody{Partner="Partner_10005",Name="Partner_10005",Aptitude=79,Experience=3});
                FamiliarTrainingStore.Put(doc,new FamiliarBody{Partner="*10005",Name="小雪",Aptitude=86});
                FamiliarTrainingStore.Put(doc,new FamiliarBody{Partner="10001",Name="报丧偈羽",Aptitude=59});
                FamiliarTrainingStore.Put(doc,new FamiliarBody{Partner="*10002",Name="小墨",Experience=8,Aptitude=61});
                FamiliarTrainingStore.Remember(doc,new FamiliarBody{Partner="10001",Name="报丧偈羽",Level=10,Aptitude=77},catalog);
            });
            Check(Roster().Members.Count==8&&Current(crow).Aptitude==activeCrow.Aptitude&&Current(crow).Blessings.Count==1&&
                Current("Partner_10002").Name=="小墨"&&Current("Partner_10002").Experience==8&&Current("Partner_10003").Rebirths==3,
                "prefer the adventure record when both exist, keep old starred or plain edits otherwise");
            Check(Current("Partner_10005").Name=="小雪"&&Current("Partner_10005").Experience==3&&Current("Partner_10005").Aptitude==79,
                "recover the only custom nickname without copying old placeholder stats");
            Read(training.Rename(scope,plan,"Partner_10005","小克莉斯娜",Roster().Revision,"restore-name"));
            Check(Current("Partner_10005").Name=="小克莉斯娜","an explicit rename overrides the old nickname");
            Read(training.Rename(scope,plan,"Partner_10002","墨影",Roster().Revision,"old-rename"));
            Check(Read(store.Read(owner,player,plan,(doc,_)=>doc["bodies"]!["Partner_10002"]==null&&
                (string?)doc["bodies"]!["*10002"]!["Name"]=="墨影"&&(int)doc["bodies"]!["10001"]!["Aptitude"]! ==59)),
                "renaming preserves the old body without splitting its progress or erasing a collision");
            Check(Read(history.History(scope,plan,crow)).Single().Aptitude==77,"preserve an older journal when the native body has no history");
            CheckHouseWins(world.Familiars,store,owner,player,plan,catalog);
            Check(Current(crow).Experience==activeCrow.Experience&&Current("Partner_10002").Experience==8+rules.VictoryExperience,
                "two victory deliveries credit the original short body once and resume the old nickname on new departures");
            Seed("additional",doc=>{
                for(int i=0;i<4;i++)FamiliarTrainingStore.Put(doc,new FamiliarBody{Partner="Other_"+i,Name="新使魔"+i});
                FamiliarTrainingStore.Put(doc,new FamiliarBody{Partner="Other_10001",Name="报丧偈羽"});
            });
            Check(Roster().Members.Count==13&&Current("Other_10001").Name==Current(crow).Name,"different providers with the same suffix and name stay separate");
            Read(book.OpenPanel!());Capture("PagedRoom");Press("Next");Check(Text("Selection/Room/Resident0/Name")=="新使魔0","extra species page");
            Press("Switch");Press("Next");Check(Text("Selection/Roster/Member0/Name")=="新使魔1","roster has independent page size");
            Press("Rename");Press("Nickname","不能写到其他档");var pending=Screen();
            world.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"other-owner");
            Check(!world.Views.Input(pending,"Apply").IsSuccess,"changed owner cannot accept an earlier dialog");
            world.Scopes.LocalPlayer=owner;
            Check(Current("Other_1").Name=="新使魔1","previous owner's roster unchanged");
            book.DismissPanel!();Read(book.OpenPanel!());
            world.Scopes.Open(ScopeKind.Adventure,scope,OwnerRef.System,"house-run");
            Check(!book.PanelVisible!(),"adventure closes house");
            string folder=Directory.CreateDirectory(Path.Combine(repository,"build/gui/FamiliarHouseLive")).FullName;
            File.WriteAllText(Path.Combine(folder,"views.json"),new JObject{["frames"]=frames}.ToString(Formatting.None));
        }
        finally{profile.PlayerId=original;world.Close();}
    }

    private static void CheckHouseWins(FamiliarSelectionService service,FamiliarTrainingStore store,OwnerRef owner,string player,string plan,TrainingCatalog catalog)
    {
        // Exercise the same private entry points as host admission and delivery, without a live room.
        var type=typeof(FamiliarSelectionService);
        object? Call(string method,params object[] args)=>type.GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(service,args);
        object Record(string kind,object value)=>JObject.FromObject(value).ToObject(type.GetNestedType(kind,BindingFlags.NonPublic)!)!;
        string Hash(string name)=>FamiliarTrainingStore.Key("house",name);
        var previous=Hash("old");
        Read(store.Write(owner,player,plan,"adventure/"+previous,catalog.Signature,null,doc=>{
            doc["runs"]![previous]=new JObject{["raw"]="10001",["partner"]="10001",["signature"]=catalog.Signature,
                ["original"]=doc["bodies"]!["10001"]!.DeepClone()};
        }));
        var next=Hash("new");var token=Guid.NewGuid().ToString("N");
        var key=FamiliarTrainingStore.Key("FamiliarDeparture.v1","preparation",token,player,player,plan);
        Read(store.SaveDeparture(owner,player,plan,key,Read(store.SampleDeparture(owner,player,plan,key,"preparation",token))));
        var selection=Record("Selection",new{Player=player,Partner="Partner_10002",Operation=next,Token=token});
        Read((Result<Unit>)Call("EnsureRun",plan,catalog.Signature,selection,player)!);
        foreach(var (partner,choice) in new[]{("10001",previous),("Partner_10002",next)})
            Call("PutWin","owner",player,Record("FamiliarWin",new{Host=player,Player=player,Partner=partner,Choice=choice,
                Run=Hash(choice),Encounter=Hash(partner),Plan=plan,Source=catalog.Signature}));
        for(int i=0;i<2;i++)Call("CreditWins",player,new HashSet<string>());
        Check(Read(store.Read(owner,player,plan,(doc,_)=>{
            var run=FamiliarTrainingStore.ReadRun(doc,next)!;
            return (int)doc["bodies"]!["10001"]!["Experience"]! ==catalog.Plan.VictoryExperience&&doc["bodies"]!["Partner_10002"]==null&&
                (string?)run["partner"]=="*10002"&&(string?)run["original"]!["Name"]=="墨影"&&(int)run["original"]!["Experience"]! ==8;
        })),"native preparation honors the old body and frozen experience while waiting victories use their exact signed key");
    }
}
