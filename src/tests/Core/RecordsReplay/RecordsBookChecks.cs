#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Content;
using Aura.Core.Content.Catalog;
using Aura.Tests;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Core.Records;
using Aura.Core.Replay;
using Aura.Core.Replay.Contract;
using Newtonsoft.Json.Linq;

namespace Aura.Services.Tests;

internal static partial class RecordsReplayChecks
{
    internal static void CheckBook(string folder,string repository,Assembly runtime)
    {
        var store=new RecordStore(folder,Console.WriteLine);
        store.BeginRecording();
        try
        {
            var header=Header(Adventure);header.Mode="普通冒险";header.Role="阿米莉娅";
            var book=store.Open(header,true);
            void Put(RecordFact fact,string battle=Battle)
            {
                fact.BattleId=battle;
                if(fact.Kind==RecordEventKind.RoundOpened)fact.Party=new[]{Ally,Player};
                book.Put(new ArchivedFact{Fact=fact,Audience=new[]{Player,Ally}});
            }
            Put(Fact(1,RecordEventKind.BattleOpened,"first"));
            book.PutCheckpoint(new ArchivedCheckpoint{Adventure=Adventure,Battle=Battle,Sequence=1,Milliseconds=100,
                Perspective=Player,Units=new[]{Enemy(18,4)}});
            Put(Fact(2,RecordEventKind.RoundOpened,"round","r1"));
            var hit=Hit(3,"r1",Enemy(18,4),Enemy(12,0));hit.OwnerId=Ally;hit.Source="secret-card";Put(hit);
            var next=Hit(4,"r1",Enemy(12,0),Enemy(9,0));next.Source="strike";Put(next);
            Put(Fact(5,RecordEventKind.RoundOpened,"zero","r2"));
            Put(Fact(6,RecordEventKind.BattleClosed,"end"));
            Put(Fact(7,RecordEventKind.BattleOpened,"next"),"two");
            Put(Fact(8,RecordEventKind.RoundOpened,"second-round","r1"),"two");
            Put(Hit(9,"r1",Enemy(18,0),Enemy(16,0)),"two");
            Put(Fact(10,RecordEventKind.BattleClosed,"closed"),"two");
            void Note(RecordObservationKind kind,string key,string value,string target="",string name="",string battle=Battle,
                AdventureJournalEntry? entry=null,SceneCommit? scene=null)
            {
                string operation=kind==RecordObservationKind.RecordingPolicy?"recording":"sample";
                book.PutObservation(new RecordObservation{BattleId=battle,Kind=kind,AfterSequence=battle==Battle?1:10,
                    Target=target,Source=value,Player=Player,AdventureId=Adventure,OperationId=operation,StepId=key,
                    ObservedUtc=RecordJson.Stamp(),PresentationMilliseconds=100,Detail=name,Journey=entry,
                    Id=RecordJson.Key(Player,battle,operation,key,kind.ToString())},scene);
            }
            Note(RecordObservationKind.RecordingPolicy,"detail","Complete");
            Note(RecordObservationKind.BattlePresentation,"scene","",scene:new SceneCommit{Build="fixture",
                Catalog=new ReplayPresentationCapsule(),State=new ReplayVisibleState{PerspectivePlayerId=Player},
                Layout=new ReplayPresentationCheckpoint{EventSequence=1}});
            foreach(string battle in new[]{Battle,"two"})
            {
                Note(RecordObservationKind.BattleMember,Ally,"shared",Ally,"月见",battle);
                Note(RecordObservationKind.BattleMember,Player,battle==Battle?"shared":"different",Player,"青禾",battle);
                Note(RecordObservationKind.BattleEnemy,"enemy","foe",battle:battle);
            }
            Note(RecordObservationKind.AdventureJournal,"journal","",battle:"",entry:new AdventureJournalEntry{
                Order=1,Event="Assets",Session="mine",TimeUtc=RecordJson.Stamp(),DeckSize=16,EquippedRelics=3,
                Changes=new[]{new AdventureAssetChange{Definition="ring",Container="Relic",After=1},
                    new AdventureAssetChange{Definition="strike",Container="Deck",After=1}}});
            book.Fence();store.Seal(book,6);
        }
        finally{store.Close();}
        var world=new RoundServices("records-book",1,folder,Console.WriteLine);
        var client=world.Bind("AuraTools","Runtime");
        var module=(ICoreModule)Activator.CreateInstance(runtime.GetType("AuraTools.AuraToolsModule",true)!)!;
        try
        {
            var native=new ContentTableFixture();
            void Define(ContentKind kind,string id,string name,string icon="")
            {
                var fields=ContentTableFixture.Fields("Id",id,"Name",name,"Icon",icon,"Avatar","Images/Avatar/"+name,"CareerImage","Images/CareerImage/"+name);
                native.AdditionalRows.Add(new NativeDefinition(kind,id,ContentSource.Game,"Game",fields));
                if(kind==ContentKind.Card)native.Live[id]=fields;
            }
            Define(ContentKind.Career,"shared","阿米莉娅");
            Define(ContentKind.Career,"different","阿黛拉");
            Define(ContentKind.Enemy,"foe","红心女仆");
            Define(ContentKind.Relic,"ring","飞鸟衔来的花冠","Icon/Relic/飞鸟衔来的花冠");
            Define(ContentKind.Card,"strike","雷枪","Icon/Card/雷枪");
            Define(ContentKind.Card,"secret-card","元素爆发","Icon/Card/元素爆发");
            world.Content.AttachNative(native);
            Ok(module.Activate(client));
            var frames=new JArray();
            ViewHost.Instance Mount(ViewSurface surface,string id)=>Ok(world.Views.Mount(
                world.Views.Visible(surface).Single(v=>v.Id.LocalId==id),world.Scopes.Root));
            ViewHost.Instance Book()=>Mount(ViewSurface.Overlay,"AdventureRecords");
            ViewHost.Instance Settings()=>Mount(ViewSurface.SettingsPage,"SettingsPanel");
            void Press(string key,string? value=null)=>Ok(world.Views.Input(Book(),key,value));
            void Launch(string entry)=>Ok(world.Views.Input(Settings(),"Open/tool:AuraTools/"+entry));
            PanelSheet Sheet()=>Book().Root.Panel??throw new InvalidDataException("Expected mounted records panel.");
            string Text(string path)=>Sheet().Parts.Last(p=>p.Type==PanelSheet.Kind.Text&&p.Path==path).Value;
            void Capture(string name)
            {
                var root=Book().Root;
                frames.Add(new JObject{["name"]=name,["parts"]=JArray.FromObject(root.Panel!.Parts),
                    ["poses"]=JArray.FromObject(root.PanelPortraits!.Select(p=>new{key=p.Key,subject=p.Value.Subject,use=p.Value.Use.ToString()}))});
            }
            Ok(world.Views.Navigation!.Settings());
            Ok(world.Views.Input(Settings(),"Category/records"));
            foreach(var key in Settings().Components.Keys.Where(k=>k.StartsWith("Fold/records/")).ToArray())
                if(!Settings().Components[key].Selected)Ok(world.Views.Input(Settings(),key));
            Launch("DamageHistory");
            const string d="Journal/Dpt/",a="Journal/Adventure/";
            Require(Text(d+"Summary/Value0")==5d.ToString("F1")&&Text(d+"Summary/Value1")=="15"&&
                Text(d+"Standings/Row0/Name")=="月见"&&Text(d+"Detail/Hero/Name")=="青禾","single adventure, zero turn, teammate peak and local focus");
            Capture("Dpt");Press("Adventure");
            Require(!Book().Components.ContainsKey("Option1"),"one adventure and its seal were duplicated");
            Press("Close");Press("Roles");
            Require(Book().Components.ContainsKey("Rank2")&&Text(d+"Standings/Row0/Total")=="10"&&
                Text(d+"Standings/Row1/Total")=="3"&&Text(d+"Standings/Row2/Total")=="2","player × career, independent seats and career switch");
            Capture("Roles");Press("Battle0");
            Require(Text(d+"Summary/Value0")==6.5.ToString("F1"),"battle restriction");
            Press("Sort");Capture("Sort");Press("Option2");Press("Rank0");Press("Peak");
            Require(Book().Root.PanelPlayback?.Perspective==Player,"teammate peak switched perspective");
            Press("Review");Capture("Review");
            Require(Text("Replay/Review/Move0/Name")=="伤害与破盾"&&!Book().Components.ContainsKey("Move1")&&
                !Sheet().Parts.Any(p=>p.Value.Contains("secret-card")||p.Value.Contains("元素爆发")),"peer card or future move in round review");
            Press("Collapse");Press("Seek1","10000");Capture("Replay");
            Press("SelectBattle");Press("Option1");Press("Close");
            Require(Book().Root.PanelPlayback?.Perspective==Player,"cancel adventure picker lost playback");
            Press("SelectBattle");Press("Option2");
            Require(Book().Components.ContainsKey("Back"),"export workspace did not open");
            Press("Back");Require(Book().Root.PanelPlayback?.Perspective==Player,"lost new replay after export workspace");
            Press("Close");Press("Tab1");Capture("History");Press("Filter3");
            Require(!Book().Components.Keys.Any(k=>k.StartsWith("Watch")||k.StartsWith("Stats"))&&
                Text(a+"Events/Viewport/Content/Entry0/Summary")=="遗物　2 → 3 件","relic entry must be inline with the inventory total");
            Capture("Relic");Press("Filter4");Capture("Growth");Press("Adventure");Press("Filter1");
            Press("Stats0");Press("Back");Require(Book().Components.ContainsKey("Stats0"),"lost source battle row");
            Press("Tools");Press("Close");Require(Book().Root.Panel!=null,"return from management");
            Press("Close");Launch("History");Require(Book().Components.ContainsKey("Filter3"),"history entry");
            Press("Close");Launch("ReplayLibrary");Require(Book().Root.PanelPlayback?.Perspective==Player,"replay entry");
            Press("Close");Press("Close");
            SeedOtherRuns(folder);
            Launch("DamageHistory");
            void Pick(string mode)
            {
                Press("Adventure");
                var options=Book().Components.Values.Where(c=>c.Key.StartsWith("Option")).ToArray();
                Press(options.Single(c=>c.Text.Contains(mode)).Key);
            }
            Pick("独行冒险");
            Require(Text(d+"Summary/Value1")=="8"&&Text(d+"Summary/Value0")==8d.ToString("F1")&&
                !Book().Components.ContainsKey("Rank0"),"adventures must have separate totals and solo layout");
            Capture("Solo");Press("Peak");Press("Close");
            Press("Tab1");Press("Filter2");
            Require(Book().Components.ContainsKey("Later"),"log entries beyond the authored slots were clipped");
            Capture("LongHistory");Press("Later");Press("Earlier");
            Press("Tab0");Pick("缺段冒险");
            Require(Text(d+"Summary/Value1")=="8"&&Text(d+"Standings/Row0/Rank")=="—"&&
                Text(d+"Standings/Row0/Metric")=="—"&&Text(d+"Standings/Row0/Share")=="—"&&
                Text(d+"Detail/Maximum")=="单回合最高 —"&&!Book().Components.ContainsKey("Rank2"),
                "unknown contribution ranked or missing denominator was scored");
            Capture("Gap");Press("Tab2");Capture("Unavailable");Press("Close");
            var output=Directory.CreateDirectory(Path.Combine(repository,"build","gui","RecordsLive")).FullName;
            File.WriteAllText(Path.Combine(output,"views.json"),new JObject{["frames"]=frames}.ToString());
        }
        finally{module.Deactivate(ModuleStopReason.Reload);client.Close();world.Close();}
    }

    private static void SeedOtherRuns(string folder)
    {
        var store=new RecordStore(folder,Console.WriteLine);
        store.BeginRecording();
        try
        {
            foreach(bool gap in new[]{false,true})
            {
                var header=Header(gap?"unknown":"solo");header.Mode=gap?"缺段冒险":"独行冒险";header.Role="阿黛拉";
                var book=store.Open(header,true);
                void Put(RecordFact f)
                {
                    f.AdventureId=header.Adventure;
                    book.Put(new ArchivedFact{Fact=f,Audience=new[]{Player}});
                }
                Put(Fact(1,RecordEventKind.BattleOpened,"start"));
                var round=Fact(2,RecordEventKind.RoundOpened,"r1","r1");
                round.Party=gap?new[]{Player,Ally}:new[]{Player};
                if(gap)round.Gap=RecordGapKind.RoundStart;
                Put(round);
                var hit=Hit(3,"r1",Enemy(18,0),Enemy(10,0));
                hit.Source="strike";if(gap)hit.OwnerId=null;
                Put(hit);
                Put(Fact(4,RecordEventKind.BattleClosed,"end"));
                if(!gap)for(int i=0;i<14;i++)
                {
                    var time=DateTimeOffset.Parse("2026-09-22T08:00:00Z").AddMinutes(i).ToString("o");
                    var kind=RecordObservationKind.AdventureJournal;
                    book.PutObservation(new RecordObservation{Player=Player,AdventureId=header.Adventure,OperationId="log",StepId=i.ToString(),
                        Kind=kind,AfterSequence=1,ObservedUtc=time,Id=RecordJson.Key(Player,"","log",i.ToString(),kind.ToString()),
                        Journey=new AdventureJournalEntry{Order=i+1,Event="Assets",Session="solo",TimeUtc=time,DeckSize=13+i,
                            Changes=new[]{new AdventureAssetChange{Definition="strike",Container="Deck",After=1}}}});
                }
                book.Fence();
            }
        }
        finally{store.Close();}
    }
}
