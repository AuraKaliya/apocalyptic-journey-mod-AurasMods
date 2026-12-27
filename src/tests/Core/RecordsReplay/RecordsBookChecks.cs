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
                Note(RecordObservationKind.BattleMember,Ally,"shared",Ally,battle==Battle?"月见":"月影",battle);
                Note(RecordObservationKind.BattleMember,Player,battle==Battle?"shared":"different",Player,battle==Battle?"":"青禾",battle);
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
            const string solo=d+"Solo/Battles",content=solo+"/Viewport/Content";
            PanelSheet.Part Viewport()=>Sheet().Parts.Single(p=>p.Type==PanelSheet.Kind.Viewport&&p.Path==solo);
            void PassiveStats()
            {
                Require(!Book().Components.Keys.Any(k=>k is "Peak" or "PersonalPeak"||k.StartsWith("Source")||k.StartsWith("Turn"))&&
                    !Sheet().Parts.Any(p=>p.Path==d+"Summary/Peak/Jump"||
                        (p.Path==d+"Detail/Metric2/Value"||p.Path==d+"Detail/Card0/Amount")&&p.Value.Contains("›")),
                    "statistics exposed a hit popup, replay jump or stale arrow");
            }
            Require(Text(d+"Summary/Value0")==5d.ToString("F1")&&Text(d+"Summary/Value1")=="15"&&
                Text(d+"Standings/Row0/Name")=="月影"&&Text(d+"Summary/Peak/Name").StartsWith("月见")&&
                Text(d+"Detail/Hero/Name")=="青禾","adventure aliases and the original nickname of the teammate's peak");
            PassiveStats();Capture("Dpt");Press("Adventure");Capture("OneChoice");
            Require(!Book().Components.ContainsKey("Option1"),"one adventure and its seal were duplicated");
            Press("Close");Press("Roles");
            Require(Book().Components.ContainsKey("Rank2")&&Text(d+"Standings/Row0/Total")=="10"&&
                Text(d+"Standings/Row1/Total")=="3"&&Text(d+"Standings/Row2/Total")=="2","player × career, independent seats and career switch");
            Capture("Roles");Press("Battle0");
            Require(Text(d+"Summary/Value0")==6.5.ToString("F1")&&Text(d+"Standings/Row0/Role")=="月见"&&
                Text(d+"Detail/Hero/Name")=="本人","battle nickname and fallback must not borrow later names");
            Press("Battle1");
            Require(Text(d+"Standings/Row1/Role")=="月影"&&Text(d+"Detail/Hero/Name")=="青禾","second battle roster");
            Press("Battle0");
            Press("Sort");Capture("Sort");Press("Option2");Press("Rank0");PassiveStats();
            Press("Tools");Press("Close");
            Require(Text(d+"Standings/Sort/Label").Contains("最强一击")&&Text(d+"Detail/Hero/Name")=="月见"&&
                Text(d+"Standings/Identity")=="角色 / 玩家"&&Text(d+"Summary/Value0")==6.5.ToString("F1"),
                "management return lost the battle, member or ranking options");
            Press("Tab2");Press("Peak");
            Require(Book().Root.PanelPlayback?.Perspective==Player,"teammate peak switched perspective");
            Press("Review");Capture("Review");
            Require(Text("Replay/Review/Move0/Name")=="伤害与破盾"&&Text("Replay/Review/Move0/Detail").StartsWith("月见")&&!Book().Components.ContainsKey("Move1")&&
                !Sheet().Parts.Any(p=>p.Value.Contains("secret-card")||p.Value.Contains("元素爆发")),"peer card or future move in round review");
            Press("Collapse");Press("Seek1","10000");Capture("Replay");
            Press("SelectBattle");Capture("ReplayChooser");Press("ReplayRuns");Press("Close");
            Require(Book().Root.PanelPlayback?.Perspective==Player,"cancel adventure picker lost playback");
            Press("SelectBattle");Press("ReplayTools");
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
            Press("Adventure");Press("RunFilter");Press("Option0");Press("Option1");
            Require(Book().Components["RunFilter"].Text.Contains("筛选"),"Filtering lost the adventure chooser.");
            Press("RunFilter");Press("Option3");Press("Close");
            Pick("独行冒险");
            Require(Text(d+"Summary/Value1")=="8"&&Text(d+"Summary/Value0")==8d.ToString("F1")&&
                !Book().Components.ContainsKey("Rank0"),"adventures must have separate totals and solo layout");
            PassiveStats();Require(!Book().Components.ContainsKey("Fights"),"short list needs no chooser");
            Capture("Solo");
            Press("Tab1");Press("Filter2");
            Require(Book().Components.ContainsKey("Later"),"log entries beyond the authored slots were clipped");
            Capture("LongHistory");Press("Later");
            Press(Book().Components.ContainsKey("NextRun")?"NextRun":"PreviousRun");
            var browsed=Text(a+"Pages/Label");Press("Tools");Press("Close");
            Require(Text(a+"Pages/Label")==browsed&&Book().Components.ContainsKey("Earlier"),
                "management changed adventure browsing page or history filter");
            Press("Earlier");Press("Favorites");Press("Tools");Press("Close");
            Require(Text(a+"Favorites/Label")=="查看全部","management cleared the favorites filter");
            Press("Favorites");
            Press("Tab0");Pick("三场冒险");
            Require(Book().Components.ContainsKey("Battle2")&&!Book().Components.ContainsKey("Fights")&&
                Sheet().Parts.Any(p=>p.Path==content&&p.Height==446),"three complete battles must fit");
            Capture("SoloThree");
            Pick("五场冒险");PassiveStats();
            Require(Book().Components.ContainsKey("Battle4")&&Text(content+"/Battle4/Value0")=="5"&&
                Text(d+"Summary/Value1")=="15","direct access to the last battle");
            var list=Viewport();Capture("SoloFive");
            Press("Battle4");
            Require(Text(d+"Summary/Value1")=="5"&&Viewport().Key==list.Key,"selecting a row must preserve scrolling");
            Capture("SoloLast");Press("Tools");Press("Close");
            Require(Text(d+"Summary/Value1")=="5"&&Viewport().Key==list.Key&&Text(d+"Solo/Count").Contains("第 5 战"),
                "management lost solo position");
            Capture("SoloReturn");Press("All");Press("Fights");Capture("ChooseFight");Press("Option3");
            Require(Text(d+"Summary/Value1")=="4"&&Viewport().Key!=list.Key&&Viewport().Y==462,"picker did not reveal the chosen battle");
            Press("Archive");Press("Back");
            Require(Text(d+"Summary/Value1")=="4","history lost the selected battle");
            Pick("多人冒险");Press("NextFights");
            Require(!Book().Components.ContainsKey("Battle0")&&Book().Components.ContainsKey("Battle4")&&
                Text(d+"Summary/Value1")=="15","paging changed the selected scope");
            Capture("TeamLast");Press("Battle4");Press("PrevFights");
            Require(Text(d+"Summary/Value1")=="5"&&Book().Components.ContainsKey("Battle0"),"team battle selection lost on paging");
            Pick("超长冒险");Press("Fights");Press("ChooserNext");Press("ChooserNext");Press("ChooserNext");Capture("ChooserLast");Press("Option0");
            Require(Text(d+"Summary/Value1")=="7"&&Book().Components.ContainsKey("Battle24"),
                "picker lost a battle on the last page");
            Press("PrevFights");Press("NextFights");Press("Battle24");
            Require(Text(d+"Summary/Value1")=="7"&&Book().Components.ContainsKey("PrevFights"),"long solo record truncated");
            Press("Tools");Press("Recordrun-25-False");Press("Scope");
            string Field(string path)=>Book().Components[path].Text;
            Require(Field("BattleRow/battle-0/Number")=="战斗 1"&&Field("BattleRow/battle-1/Number")=="战斗 2",
                "increasing damage reordered the battle picker");
            Press("Next");
            Require(Field("BattleRow/battle-18/Number")=="战斗 19"&&Field("BattleRow/battle-19/Number")=="战斗 20",
                "equal damage across pages changed battle numbers");
            Press("Battlebattle-19");
            const string totals="Stats/Team/Players/Totals";
            Require(Field(totals)=="2 / 0 / 1 轮"&&Field("Scope")=="范围 · 战斗 20","the selected battle ID and number diverged");
            Press("Group");Press("Group/Battle");
            Require(Field("Stat.Players|battle-19")=="战斗 20","a filtered battle was renumbered");
            Press("ScopeCurrent");
            Require(Field(totals)=="7 / 0 / 1 轮"&&Field("Stat.Players|battle-24")=="战斗 25","current battle scope");
            Press("ScopeRun");
            Require(Field("ScopeRun")=="本局累计"&&Field(totals)=="199 / 0 / 25 轮"&&!Book().Components.ContainsKey("ScopeRound"),
                "the adventure total was mislabeled as a round");
            Press("Close");
            Pick("缺段冒险");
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
            foreach(var (name,count,team) in new[]{("三场冒险",3,false),("五场冒险",5,false),("多人冒险",5,true),("超长冒险",25,false)})
            {
                var info=Header("run-"+count+"-"+team);info.Mode=name;info.Role="阿米莉娅";
                var run=store.Open(info,true);
                for(int i=0;i<count;i++)
                {
                    int first=4*i+1;
                    string battle="battle-"+i;
                    void Add(RecordFact fact)
                    {
                        fact.AdventureId=info.Adventure;fact.BattleId=battle;
                        run.Put(new ArchivedFact{Fact=fact,Audience=new[]{Player}});
                    }
                    Add(Fact(first,RecordEventKind.BattleOpened,"start"));
                    var round=Fact(first+1,RecordEventKind.RoundOpened,"round","r1");
                    round.Party=team?new[]{Player,Ally}:new[]{Player};Add(round);
                    var hit=Hit(first+2,"r1",Enemy(18,0),Enemy(17-i%18,0));hit.Source="strike";Add(hit);
                    Add(Fact(first+3,RecordEventKind.BattleClosed,"close"));
                    void Observe(RecordObservationKind kind,string source,string target="",string detail="")=>
                        run.PutObservation(new RecordObservation{AdventureId=info.Adventure,BattleId=battle,Player=Player,
                            Id=RecordJson.Key(Player,battle,"sample",kind.ToString(),kind.ToString()),OperationId="sample",StepId=kind.ToString(),
                            ObservedUtc=RecordJson.Stamp(),AfterSequence=first,Kind=kind,Source=source,Target=target,Detail=detail});
                    Observe(RecordObservationKind.BattleMember,"shared",Player,"AuraKaliye");
                    Observe(RecordObservationKind.BattleEnemy,"foe");
                }
                run.Fence();
            }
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
