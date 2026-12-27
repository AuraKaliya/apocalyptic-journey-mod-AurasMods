using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Content;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json.Linq;
using Aura.Tests;

namespace Aura.Content.Tests
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try
            {
                string root=Directory.CreateDirectory(args[1]).FullName;
                switch(args[0])
                {
                    case "views-and-input":PresentationContractChecks.Run(root);break;
                    case "card-studio":CardStudioChecks.Run(root,Assembly.LoadFrom(args[2]));break;
                    case "settings":Assembly.LoadFrom(args[2]);SettingsContractChecks.Run(root);break;
                    case "difficulties":DifficultyChecks.Run(root,Assembly.LoadFrom(args[2]));break;
                    case "content":HostCatalogChecks.Run(root);ContentContractChecks.Run(root);ProviderContentChecks.Lifecycle(Path.Combine(root,"ExampleTests"));break;
                    case "Terrias":case "AuraTools":Standalone(root,args[0]);break;
                    case "automation":MorningFlowChecks.Automation();break;
                    case "morning":Assembly.LoadFrom(args[2]);CheckMorningRules();break;
                    case "custom-start":Assembly.LoadFrom(args[2]);CheckPresetModules(root);break;
                    case "dimensions":case "portrait":Packages(root,false,args[0]);break;
                    case "gui":GuiContractChecks.Run(root);break;
                    case "packages":Packages(root,false);break;
                    case "packages-reverse":Packages(root,true);break;
                    default:throw new ArgumentException("Unknown case: "+args[0]);
                }
                Console.WriteLine("PASS "+args[0]);return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
        private static void Standalone(string root,string product)
        {
            var paths=new[]{Path.Combine(root,product)};
            var round=new ModuleRound("standalone",1,new ModuleAssemblyStore());
            var log=new System.Collections.Generic.List<string>();
            void Write(string line){Console.WriteLine(line);log.Add(line);}
            try
            {
                round.Start(paths,Write,new ContentTableFixture(readPublishedTables:true));
                ContentTableFixture.RequireModules(paths,log);
                ProviderContentChecks.Packages(round,product=="Terrias",product=="AuraTools");
                HouseArchiveChecks.Verify(round,product);
                if(product=="Terrias")CareerPortraitChecks.Standalone(round);
            }
            finally{round.Stop(Write);}
        }
        private static void Packages(string root,bool reverse,string? feature=null)
        {
            var paths=new[]{"Terrias","AuraTools","AtlasA","AtlasB"}.Select(p=>Path.Combine(root,p)).ToArray();
            if(reverse)Array.Reverse(paths);
            var round=new ModuleRound("publication",1,new ModuleAssemblyStore());
            var log=new System.Collections.Generic.List<string>();
            void Write(string line){Console.WriteLine(line);log.Add(line);}
            var tables=new ContentTableFixture(readPublishedTables:true);
            round.Start(paths,Write,tables);
            try
            {
                ContentTableFixture.RequireModules(paths, log);
                var session=(ICoreSession)AppDomain.CurrentDomain.GetData("Aura.Content.AtlasA.Session")!;
                var scope=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System).Value;
                if(feature=="portrait"){CareerPortraitChecks.Run(round);return;}
                if(feature=="dimensions"){MoreDimensionsChecks.Run(session,scope,tables);return;}
                var resources=session.GetService<IResourceApi>().Value;
                var manifest=resources.GetPublishedManifest(scope).Value;
                foreach(string id in new[]{"Terrias/WunaSelection","Terrias/Battle.MoonCrystal","AtlasA/SampleSkin","AtlasB/SampleSkin"})
                    if(!manifest.Entries.Any(e=>e.Identity.Id.ToString()==id))throw new Exception("Missing published resource "+id);
                ProviderContentChecks.Packages(round,true,true);
                CheckTerriasMedia(root,session,scope,resources,manifest);
                MediaRestorationChecks.CheckPublishedFields(round,scope);
                string[] art={"adventure-archive","damage-statistics","extensions","file-logging","gameplay","mod-sync","presentation","records","starter-deck"};
                var shared=typeof(ModuleRound).Assembly.GetManifestResourceNames();
                if(!shared.Contains("Aura.Core.GUI.Icons.toolbox.png"))throw new Exception("Missing shared toolbox icon.");
                foreach(string name in art)
                {
                    string key="AuraTools/Gui."+name,relative=Path.Combine("Resources","GUI","Icons",name+".png");
                    var published=manifest.Entries.Single(e=>e.Identity.Id.ToString()==key);
                    var bytes=File.ReadAllBytes(Path.Combine(root,"AuraTools",relative));
                    if(published.Descriptor.Kind!=ResourceKind.Image||published.Identity.Sha256!=Aura.Foundation.Storage.AtomicFileStore.Digest(bytes)||
                        File.Exists(Path.Combine(root,"Terrias",relative))||shared.Contains("Aura.Core.GUI.Icons."+name+".png"))
                        throw new Exception("Provider artwork escaped the product boundary: "+key);
                }
            }
            finally{round.Stop(Write);}
        }
        private static void CheckTerriasMedia(string root,ICoreSession session,ScopeRef scope,IResourceApi resources,PublishedResourceManifest manifest)
        {
            var settings=session.GetService<ISettingsApi>().Value.ListSettings(scope).Value;
            if(settings.Any(s=>s.DeclarationAvailable && (s.Key is "Terrias/Portrait" or "Terrias/ShowPortrait" or "Terrias/Voice")) ||
                manifest.Entries.Any(e=>e.Identity.Id.ToString()=="Terrias/WunaPortrait") ||
                File.Exists(Path.Combine(root,"Terrias","Resources","Images","WunaPortrait.png")))
                throw new Exception("The retired avatar HUD or its personal media settings are still published.");
            foreach(var (key,value) in new[]{("Terrias/Battle.OpeningDirector","true"),("Terrias/Visual.SolarOrbit","false")})
            {
                var setting=settings.Single(s=>s.Key==key);
                if(!setting.DeclarationAvailable||setting.Source!=SettingSource.ProviderDefault||setting.EffectiveJson!=value)
                    throw new Exception("Incorrect default for battle presentation "+key);
            }

            const string selection="Terrias/WunaSelection";
            string subject=PresentationSubjects.Selection("Terrias_wuna_wuna");
            var voice=new ResourceTarget(ResourceUse.Voice,subject);
            var clips=resources.GetCreativeResources(ResourceKind.Audio,scope).Value.Entries;
            var selected=clips.Single(r=>r.Identity.Id.ToString()==selection).Descriptor;
            if(!selected.Usages.Any(u=>u.Target.Equals(voice)&&u.Visibility==ResourceVisibility.Creator)||
                selected.HasUsage(ResourceUse.BattleMusic,subject)||
                resources.GetCandidates(voice,scope).Value.Entries.Any(r=>r.Identity.Id.ToString()==selection))
                throw new Exception("The selection recording must belong to the event without duplicating its player choice.");
            var presentation=session.GetService<IPresentationApi>().Value;
            var options=presentation.GetPresentationChoices(scope,PresentationSlot.Voice,subject).Value.Options;
            if(options.Count(o=>o.Resource==selection)!=1||
                !options.Any(o=>o.Id=="Terrias/Performance.Wuna.CareerSelected"&&o.Resource==selection&&o.Available))
                throw new Exception("Missing or duplicated WuNa selection performance.");

            foreach(var (actor,option,baseId) in new[]{
                (PresentationSubjects.CareerSkill("career_1","careercard_1",OriginalSkillCompletion.SelectedDeckCardEnteredHand),
                    "Terrias/Bundled.Skill.official.career_1.careercard_1.0","Terrias/Bundled.Skill.official.career_1.careercard_1"),
                ("Terrias_loneer_loneer_morning_star_prayer","Terrias/Scene.Loneer.morningstarprayer","Terrias/Media.Scene.Loneer.morningstarprayer")})
            {
                var skills=presentation.GetPresentationChoices(scope,PresentationSlot.SkillScene,actor).Value;
                var choice=skills.Options.Single(o=>o.Id==option);
                if(!choice.Available||choice.Resource!=baseId+".Film"||choice.PreviewStill?.Id.ToString()!=baseId||
                    skills.Options.Any(o=>o.Resource==baseId||o.Resource==baseId+".Soft")||
                    !manifest.Entries.Any(r=>r.Identity.Id.ToString()==baseId+".Soft"&&r.Descriptor.Kind==ResourceKind.Video))
                    throw new Exception("Skill option, video or protected fallback is missing for "+actor);
            }

            const string collapse="Terrias_terrias_blazing_crown_collapse";
            var scenes=presentation.GetPresentationChoices(scope,PresentationSlot.CardScene,collapse).Value.Options;
            const string film="Terrias/Media.BlazingCrown";
            var crown=scenes.Single(o=>o.Id=="Terrias/Scene.BlazingCrown");
            var movie=manifest.Entries.Single(r=>r.Identity.Id.ToString().StartsWith(film,StringComparison.Ordinal));
            if(movie.Identity.Id.ToString()!=film||movie.Descriptor.Kind!=ResourceKind.Video||
                !crown.Available||crown.Resource!=film||crown.Title!="炽冕崩落"||crown.SyncPolicy!=PresentationSyncPolicy.Shareable||
                crown.Version!="1.1.0"||crown.Sha256!="3f947320eb6cc8f6ea3715adcb3457483614325ea369550def21e992487f2742"||
                crown.PreviewStill!=null||crown.FilmRevision!=null||scenes.Count(o=>o.Resource==film)!=1||
                presentation.GetPresentationChoices(scope,PresentationSlot.CardScene,"other_card").Value.Options.Any(o=>o.Id==crown.Id))
                throw new Exception("The collapse must resolve only its approved, shareable, single film for the matching card.");
            var images=resources.GetCreativeResources(ResourceKind.Image,scope).Value.Entries;
            const string field="Terrias_terrias_scorching_canopy";
            var fieldOptions=presentation.GetPresentationChoices(scope,PresentationSlot.BattlefieldBackdrop,field).Value.Options;
            var canopy=manifest.Entries.Single(r=>r.Identity.Id.ToString()=="Terrias/World.scorching_canopy");
            var atlas=manifest.Entries.Single(r=>r.Identity.Id.ToString()=="Terrias/World.CanopyLayers");
            var badge=manifest.Entries.Single(r=>r.Identity.Id.ToString()=="Terrias/World.CanopyEmblem");
            foreach(var pair in new[]{("samsara_garden","GardenLayers"),("moon_domain","MoonLayers")})
            {
                var sheet=manifest.Entries.Single(r=>r.Identity.Id.ToString()=="Terrias/World."+pair.Item2);
                var sky=manifest.Entries.Single(r=>r.Identity.Id.ToString()=="Terrias/World."+pair.Item1);
                var editions=presentation.GetPresentationChoices(scope,PresentationSlot.BattlefieldBackdrop,"Terrias_terrias_"+pair.Item1).Value.Options;
                if(!sky.Descriptor.Dependencies.SequenceEqual(new[]{sheet.Identity})||sheet.Descriptor.Creative||
                    editions.Count(o=>o.Available&&o.Resource==sky.Identity.Id.ToString())!=1||
                    editions.Any(o=>o.Resource==sheet.Identity.Id.ToString())||images.Any(i=>i.Identity.Id.Equals(sheet.Identity.Id)))
                    throw new Exception("Water fields require one matching private atlas "+pair.Item1);
            }
            foreach(var name in new[]{"CanopyEmblem","GardenEmblem","MoonEmblem"})
            {
                var key="Terrias/World."+name;
                var icon=manifest.Entries.Single(r=>r.Identity.Id.ToString()==key);
                if(icon.Descriptor.Creative||images.Any(i=>i.Identity.Id.ToString()==key))
                    throw new Exception("Battlefield status became selectable: "+key);
            }
            if(!canopy.Descriptor.Dependencies.SequenceEqual(new[]{atlas.Identity})||
                atlas.Descriptor.Creative||badge.Descriptor.Creative||
                fieldOptions.Count(o=>o.Available&&o.Resource==canopy.Identity.Id.ToString())!=1||
                fieldOptions.Any(o=>o.Resource==atlas.Identity.Id.ToString()||o.Resource==badge.Identity.Id.ToString()))
                throw new Exception("Canopy layers must be private and the status glyph independent of the backdrop.");
            if(!images.Any(r=>r.Identity.Id.ToString()=="Terrias/World.DimensionMarket"&&
                r.Descriptor.HasUsage(ResourceUse.MapNodeArtwork,"Terrias_terrias_dimension_shop")))
                throw new Exception("Dimension Market artwork lost its map node binding.");
            foreach(var (name,entry) in new[]{("spirit","Terrias/OpenSpiritSchool"),("familiar","Terrias/RunFamiliar"),("evacuate","Core/ExpeditionExit")})
            {
                var icon=manifest.Entries.Single(r=>r.Identity.Id.ToString()=="Terrias/Map."+name).Descriptor;
                if(!icon.HasUsage(ResourceUse.GuiEntryIcon,entry)||icon.Creative)
                    throw new Exception("Map icon must be private to its toolbar entry "+entry);
            }
            foreach(string id in new[]{"Terrias/Voice.Columbina.CareerSelected.2",
                "Terrias/Orbit.Noise","Terrias/Frames.Dusk.0"})
                if(!manifest.Entries.Any(r=>r.Identity.Id.ToString()==id)||clips.Concat(images).Any(r=>r.Identity.Id.ToString()==id))
                    throw new Exception("Missing or exposed internal performance asset "+id);
        }
        private static void CheckMorningRules()
        {
            var type=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Terrias.Presentation.MorningNotation",false)).Single(t=>t!=null)!;
            var role=type.Assembly.GetType("Terrias.Roles.LoneerMorning",true)!;
            MorningFlowChecks.Run(role);
            var guide=(Func<CombatCardView,bool>)role.GetMethod("CanGuide",BindingFlags.Static|BindingFlags.NonPublic)!
                .CreateDelegate(typeof(Func<CombatCardView,bool>));
            var owner=new OwnerRef(OwnerKind.Player,"local");
            var membership=typeof(CombatCardView).GetProperty(nameof(CombatCardView.InBattleDeck))!;
            CombatCardView Card(CardZone zone,bool member,string id,string instance,params string[] tags)
            {
                var card=new CombatCardView(instance,id,owner,zone,null,tags);
                membership.SetValue(card,member);
                return card;
            }
            bool Allowed(CardZone zone,bool member=true,string id="ordinary",params string[] tags)=>guide(Card(zone,member,id,"physical",tags));
            void Check(bool condition,string observation)
            {
                if(!condition)throw new Exception("Published guidance eligibility does not match the two live card piles and career exclusions: "+observation);
            }
            Check(Allowed(CardZone.DrawPile,true,"Terrias_terrias_star_map"),"draw pile real card");
            Check(Allowed(CardZone.Discard,true,"Terrias_terrias_rest_mark"),"discard pile real card");
            Check(Allowed(CardZone.DrawPile,false,"Terrias_terrias_meter_rewrite"),"draw pile card outside the initial roster");
            Check(Allowed(CardZone.Discard,false,"Terrias_terrias_prewritten_measure"),"discard pile card outside the initial roster");
            Check(!Allowed(CardZone.Hand,true,"Terrias_terrias_star_map"),"hand card");
            Check(!Allowed(CardZone.Hand,false,"Terrias_terrias_star_map"),"hand card outside the initial roster");
            Check(!Allowed(CardZone.Resolving,true,"Terrias_terrias_star_map"),"card being resolved");
            Check(!Allowed(CardZone.BetweenZones,true,"Terrias_terrias_star_map"),"card held between zones");
            Check(!Allowed(CardZone.Preemptive,true,"Terrias_terrias_star_map"),"preemptive card");
            Check(!Allowed(CardZone.QueuedHand,true,"Terrias_terrias_star_map"),"card queued for the hand");
            Check(!Allowed(CardZone.Generated,true,"Terrias_terrias_star_map"),"generated card");
            Check(!Allowed(CardZone.Removed,true,"Terrias_terrias_star_map"),"removed card");
            Check(Allowed(CardZone.DrawPile,true,"Terrias_terrias_stellar_overture_start"),"overture in the draw pile");
            Check(Allowed(CardZone.Discard,true,"Terrias_terrias_witch_star_score"),"witch star score in the discard pile");
            Check(Allowed(CardZone.DrawPile,true,"Terrias_loneer_loneer_morning_star_prayer"),"morning star prayer in the draw pile");
            Check(Allowed(CardZone.Discard,true,"ordinary","指引牌"),"guidance tag in the discard pile");
            Check(Allowed(CardZone.DrawPile,true,"ordinary","衍生牌"),"derived tag in the draw pile");
            Check(Allowed(CardZone.DrawPile,true,"Terrias_terrias_star_map","Burnout"),"unrelated tag in the draw pile");
            var duplicateA=Card(CardZone.DrawPile,true,"Terrias_terrias_star_map","copy-a");
            var duplicateB=Card(CardZone.DrawPile,false,"Terrias_terrias_star_map","copy-b");
            Check(duplicateA.NativeId==duplicateB.NativeId&&duplicateA.InstanceId!=duplicateB.InstanceId,"same-name case keeps one NativeId and two entity identities");
            Check(guide(duplicateA)&&guide(duplicateB),"two same-name cards with different identities are both guidance candidates");
            var layout=(Aura.Core.Api.Presentation.NotationLayout)type.GetField("Layout",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
            var hints=layout.Hints;
            const string notes="SUTC";
            if(hints.Count!=84||hints["SU"].Rows[2][1]!="调律")throw new Exception("Incorrect score lookup or note order.");
            foreach(char first in notes)
            {
                var start=hints[first.ToString()].Rows;
                if(start.Last()[1]!="三声和弦")throw new Exception("Missing ordinary phrase.");
                foreach(char second in notes)
                {
                    string pair=first.ToString()+second;
                    var next=hints[pair].Rows;
                    if(next.Count!=4)throw new Exception("A two-note state must show all four continuations.");
                    for(int i=0;i<notes.Length;i++)
                    {
                        var end=hints[pair+notes[i]].Rows.Single();
                        if(!end.SequenceEqual(next[i])||end.Any(string.IsNullOrWhiteSpace)||
                            (end[1]=="三声和弦" ? end[2]!=start.Last()[2] : !start.Any(row=>row.SequenceEqual(end))))
                            throw new Exception("Inconsistent preview and completed phrase for "+pair+notes[i]);
                    }
                }
            }
        }
        private static void CheckPresetModules(string root)
        {
            var runtime=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="AuraTools.Runtime");
            PresetReaderChecks.Run(runtime);
            StartDraftChecks.Run(runtime);
            StartFileChecks.Run(runtime,Path.Combine(root,"personal-start"));
            var merge=runtime.GetType("AuraTools.Presentation.PresetFiles",true)!.GetMethod("MergeSettings",BindingFlags.Static|BindingFlags.NonPublic)!;
            var original=JObject.Parse("{'presetId':'sample','other':null,'modules':[{'moduleId':'Elsewhere','payload':{'future':null,'empty':[]}},"
                +"{'moduleId':'AuraTools.Settings','payload':{'extension':{},'settings':[]}}]}");
            var replacement=JObject.Parse("{'modules':[{'moduleId':'AuraTools.Settings','payload':{'settings':[{'key':'Artist/Art','valueJson':null}]}}]}");
            var merged=JObject.Parse((string)merge.Invoke(null,new object[]{original.ToString(),replacement.ToString()})!);
            var updated=merged["modules"]![1]!["payload"]!;
            if(!JToken.DeepEquals(original["modules"]![0],merged["modules"]![0])||!JToken.DeepEquals(original["other"],merged["other"])||
                !JToken.DeepEquals(updated["extension"],new JObject())||!JToken.DeepEquals(updated["settings"],replacement["modules"]![0]!["payload"]!["settings"]))
                throw new Exception("Editing the settings module lost another provider's fields or changed the reset value.");
        }
    }
}
