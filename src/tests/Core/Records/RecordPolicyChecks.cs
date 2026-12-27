#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Aura.Core.Records;
using Aura.Core.Replay.Contract;

namespace Aura.Services.Tests;

internal static class RecordPolicyChecks
{
    private const string Player="local", Battle="battle-1";
    private static readonly OwnerRef Local=new(OwnerKind.Player,Player);
    private static void Require(bool pass,string detail) => Checks.Check(pass,"Records/policy "+detail);
    private static T Ok<T>(Result<T> result) => Checks.Take(result);

    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);
        CheckSettings(Path.Combine(root,"settings"));
        CheckReadOnly(Path.Combine(root,"readonly"));
        CheckSceneTotals(Path.Combine(root,"live"));
        CheckTemporaryRelay(Path.Combine(root,"relay"));
        CheckCaptureSwitch(Path.Combine(root,"toggle"));
        CheckFixtures(Path.Combine(root,"fixtures"));
    }

    private static void CheckSettings(string folder)
    {
        var world=new RoundServices("records-policy-settings",1,folder,_=>{});
        try
        {
            var session=world.Bind("AuraTools","RecordsSettings");
            var settings=Ok(session.GetService<ISettingsApi>());
            var scope=world.Scopes.Root;
            var enabled=Ok(settings.GetEffectiveSetting("Core/Records.Enabled",scope));
            var detail=Ok(settings.GetEffectiveSetting("Core/Records.Detail",scope));
            var adventures=Ok(settings.GetEffectiveSetting("Core/Records.MaxAdventures",scope));
            var replays=Ok(settings.GetEffectiveSetting("Core/Records.MaxReplays",scope));
            Require(enabled.EffectiveJson=="false"&&enabled.Kind==SettingValueKind.Boolean,"records are off by default");
            Require(detail.EffectiveJson=="\"详细\""&&detail.Choices.SequenceEqual(new[]{"基础","详细","完整"}),"detail defaults to 详细 with three choices and no 开发");
            Require(adventures.EffectiveJson=="200"&&adventures.Minimum==10m&&adventures.Maximum==2000m,"adventure retention is an adjustable integer defaulting to 200");
            Require(replays.EffectiveJson=="20"&&replays.Minimum==1m&&replays.Maximum==500m,"replay retention is an adjustable integer defaulting to 20");
            var retired=settings.GetEffectiveSetting("Core/Records.PersonalJournal",scope);
            Require(!Ok(settings.ListSettings(scope)).Any(row=>row.Key.Contains("PersonalJournal",StringComparison.Ordinal))&&
                (!retired.IsSuccess||!retired.Value.DeclarationAvailable),"the independent PersonalJournal switch is removed");
        }
        finally{world.Close();}
    }

    private static void CheckSceneTotals(string folder)
    {
        var world=new RoundServices("scene-totals",1,folder,_=>{});
        try
        {
            var session=world.Bind("AuraTools","LiveReader");
            var reader=Ok(session.GetService<IRecordApi>());
            var live=(IRecordActivityApi)reader;
            var adventure=world.Scopes.Open(ScopeKind.Adventure,world.Scopes.Root,OwnerRef.System,"run");
            var fight=world.Scopes.Open(ScopeKind.Battle,adventure,OwnerRef.System,Battle);
            var owner=world.Scopes.LocalPlayer;
            var book=new RecordStore(folder,_=>{}).OpenMemory(new ArchiveHeader{Adventure="run",Perspective=owner.Id,Name="Run",UpdatedUtc=RecordJson.Stamp()});
            var service=world.Records;
            Set(service,"active",book);Set(service,"battle",fight);Set(service,"adventure",adventure);Set(service,"battleId",Battle);
            Set(service,"captureEnabled",false);
            var open=Fact(1,"run",Battle,RecordEventKind.BattleOpened,"open","1");open.Gap=RecordGapKind.RoundStart;Put(book,open);
            void Hit(int seq,string round)
            {
                var hit=PlayerHit(seq,"run",Battle,round);hit.OperationId="hit"+seq;hit.HealthLost=80;hit.ShieldAbsorbed=8;
                Put(book,hit);
            }
            Round(book,"run",2,"2",2);Hit(3,"2");
            Set(service,"temporaryBook",book);Set(service,"temporaryShared",true);Set(service,"temporaryCapture",true);
            Set(service,"temporaryId","temp");Set(service,"temporaryScope",fight);Set(service,"temporaryAfter",book.Head);
            int paints=0;
            using var subscription=Ok(live.ObserveActivity(fight,owner,false,()=>paints++));
            var scope=new ContributionRange(Battle);
            Require(Ok(live.ReadScore("temp",scope)).Team.StartedRounds==0,"relay backfilled earlier rounds");
            Round(book,"run",4,"3",3);Hit(5,"3");Invoke(service,"PollActivity");
            Round(book,"run",6,"4",4);Hit(7,"4");Invoke(service,"PollActivity");
            var sum=Ok(live.ReadScore("temp",scope));
            Require(paints==2&&sum.Team.OutputDpt==88&&sum.Team.HighestHit==88&&sum.Rows.Any(r=>r.HighestHit==88)&&sum.Team.StartedRounds==2&&sum.Team.HealthLost+sum.Team.ShieldAbsorbed==176&&
                Ok(reader.QueryContributions("temp",scope,ContributionGroup.Round)).Rows.Count==2,"temporary DPT denominator, grouping or immediate round refresh");
            var before=book.ScoreRevision;
            Put(book,Fact(8,"run",Battle,RecordEventKind.MediaCue,"music","cue"));
            Require(before==book.ScoreRevision&&Ok(live.ReadScore("temp",scope)).Team.OutputDpt==88,"audio triggered a stats rebuild");
            var gap=Fact(9,"run",Battle,RecordEventKind.CoverageGap,"gap","disk");gap.Gap=RecordGapKind.Storage;Put(book,gap);
            Require(Ok(live.ReadScore("temp",scope)).Team.OutputDpt==null,"active gap was suppressed by the compact query");
            Set(service,"temporaryAfter",book.Head);
            Require(Ok(live.ReadScore("temp",scope)).Team.StartedRounds==0,"restart retained the previous temporary interval");
            Round(book,"run",10,"5",5);Hit(11,"5");
            Require(Ok(live.ReadScore("temp",scope)).Team.HealthLost==80,"new temporary interval failed to reset");
            Ok(reader.EndTemporaryDpt(fight,owner));
            Require(!reader.ReadCurrentRecord(adventure,owner).IsSuccess,"map exposed relay memory as a personal record");
            world.Scopes.Close(fight);world.Scopes.Close(adventure);
        }
        finally{world.Close();}
    }

    private static void CheckTemporaryRelay(string folder)
    {
        var world=new RoundServices("temporary-relay",1,folder,_=>{});
        try
        {
            var reader=Ok(world.Bind("AuraTools","TemporaryReader").GetService<IRecordApi>());
            var service=world.Records;
            var owner=world.Scopes.LocalPlayer;
            var run=world.Scopes.Open(ScopeKind.Adventure,world.Scopes.Root,OwnerRef.System,"relay");
            var fight=world.Scopes.Open(ScopeKind.Battle,run,OwnerRef.System,Battle);
            var book=new RecordBook(Header("relay"));book.BeginRelay();
            Set(service,"active",book);Set(service,"adventure",run);Set(service,"battle",fight);Set(service,"battleId",Battle);
            Set(service,"captureEnabled",false);Set(service,"relayActive",true);
            void Send(RecordFact fact)
            {
                book.Put(new ArchivedFact{Fact=fact,Audience=new[]{owner.Id,"Guest"}});
                Invoke(service,"Notify",book,fact);
            }
            void Start(int n,string id)=>Send(Fact(n,"relay",Battle,RecordEventKind.RoundOpened,"round",id,id));
            Send(Fact(1,"relay","previous",RecordEventKind.BattleOpened,"previous","open"));
            Send(Fact(2,"relay","previous",RecordEventKind.RoundOpened,"previous","round","1"));
            Send(Fact(3,"relay","previous",RecordEventKind.BattleClosed,"previous","close"));
            Send(Fact(4,"relay",Battle,RecordEventKind.BattleOpened,"battle","open"));
            Start(5,"1");
            book.PutCheckpoint(new ArchivedCheckpoint{Adventure="relay",Perspective=owner.Id,Battle=Battle,Sequence=5});
            Policy(book,"relay",Battle,"Detailed",5);
            var temp=Ok(reader.BeginTemporaryDpt(fight,owner));
            Require(temp.Temporary&&temp.LastSequence==0&&temp.CurrentRound==""&&temp.CurrentBattle==Battle&&
                Ok(reader.BeginTemporaryDpt(fight,owner)).Id==temp.Id,"reopening keeps the active temporary ID without earlier rounds");
            var live=new List<long>();using var watch=Ok(reader.SubscribeEvents(temp.Id,0,f=>live.Add(f.Sequence)));
            Send(Fact(6,"relay",Battle,RecordEventKind.MediaCue,"partial","cue","1"));
            Require(live.Count==0&&Ok(reader.QueryRecords(temp.Id,0)).Count==0,"partial round excluded before the new opening");
            Start(7,"2");Send(PlayerHit(8,"relay",Battle,"2"));
            var replay=new List<long>();using var next=Ok(reader.SubscribeEvents(temp.Id,0,f=>replay.Add(f.Sequence)));
            Require(live.SequenceEqual(new long[]{7,8})&&replay.SequenceEqual(live)&&
                Ok(reader.QueryRecords(temp.Id,0)).Select(f=>f.Sequence).SequenceEqual(live)&&
                Ok(reader.QueryRecords(temp.Id,7,1)).Single().Sequence==8,"temporary catch-up, live and cursor queries agree");
            Require(Ok(reader.QueryContributions(temp.Id,new ContributionRange())).Team.OutputDpt==6&&
                Ok(reader.QueryContributions(temp.Id,new ContributionRange(throughSequence:6))).Team.StartedRounds==0&&
                !reader.QueryContributions(temp.Id,new ContributionRange("previous")).IsSuccess,
                "temporary totals respect both the battle and the caller's sequence range");
            Require(!reader.GetCheckpoint(temp.Id,long.MaxValue).IsSuccess&&!reader.CaptureSnapshot(fight,owner).IsSuccess&&
                Ok(reader.GetCoverage(temp.Id)).Gaps.All(g=>g.FromSequence>=7)&&
                Ok(reader.GetLocalObservations(temp.Id,0,long.MaxValue)).Count==0&&
                !((IAdventureOverviewApi)reader).ReadGrowth(temp.Id).IsSuccess&&!((IAdventureJournalApi)reader).ReadJournal(temp.Id).IsSuccess&&
                !((IAdventureEvidenceApi)reader).ReadDamageEvidence(temp.Id).IsSuccess&&!reader.GetResources(temp.Id,5).IsSuccess,
                "alternate reads exclude relay-only evidence");
            Send(Fact(9,"relay","previous",RecordEventKind.BattleResult,"previous","late"));
            Require(Ok(reader.ReadCurrentRecord(fight,owner)).LastSequence==8&&live.Count==2&&
                Ok(reader.QueryRecords(temp.Id,8)).Count==0,"foreign battle leaves the current window intact");
            Ok(reader.EndTemporaryDpt(fight,owner));
            Start(10,"3");
            var again=Ok(reader.BeginTemporaryDpt(fight,owner));
            Require(again.Id!=temp.Id&&!reader.QueryRecords(temp.Id,0).IsSuccess&&!reader.SubscribeEvents(temp.Id,0,_=>{}).IsSuccess&&
                Ok(reader.QueryRecords(again.Id,0)).Count==0,"same-battle restart rejects the old handle");
            var current=new List<long>();using var last=Ok(reader.SubscribeEvents(again.Id,0,f=>current.Add(f.Sequence)));
            Start(11,"4");
            Invoke(service,"CloseBattle",fight);Start(12,"5");
            Require(live.Count==2&&replay.Count==2&&current.SequenceEqual(new long[]{11})&&!reader.QueryRecords(again.Id,0).IsSuccess&&
                book.Head==12&&book.Facts.Values.All(f=>f.Audience.Contains("Guest"))&&book.PersonalRead().Facts.Count==0&&
                book.Checkpoints.ContainsKey(5)&&Ok(reader.ListRecords()).Count==0,"stop and close preserve the relay without leaking facts or writing history");
            world.Scopes.Close(fight);world.Scopes.Close(run);
        }
        finally{world.Close();}
    }

    private static void CheckReadOnly(string folder)
    {
        var world=new RoundServices("records-policy-readonly",1,folder,_=>{});
        try
        {
            var session=world.Bind("AuraTools","RecordsReader");
            var records=Ok(session.GetService<IRecordApi>());
            var runtime=world.Scopes.Root;
            var adventure=world.Scopes.Open(ScopeKind.Adventure,runtime,OwnerRef.System,"the-adventure");
            var fight=world.Scopes.Open(ScopeKind.Battle,adventure,OwnerRef.System,"the-battle");
            Require(!records.ReadCurrentRecord(fight,world.Scopes.LocalPlayer).IsSuccess,"viewing a battle without a record leaves no current record");
            Require(!records.ReadCurrentRecord(adventure,world.Scopes.LocalPlayer).IsSuccess,"viewing an adventure without a record leaves no current record");
            Require(Ok(records.ListRecords()).Count==0,"viewing does not create an adventure archive");
            Require(!records.BeginTemporaryDpt(fight,world.Scopes.LocalPlayer).IsSuccess,"an on-demand DPT request without a native battle fails without creating history");
            string root=Path.Combine(folder,"Records");
            Require(!Directory.Exists(root)||!Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories).Any(),"view-only calls write no record files");
            world.Scopes.Close(fight);world.Scopes.Close(adventure);
        }
        finally{world.Close();}
    }

    private static void CheckCaptureSwitch(string folder)
    {
        var world=new RoundServices("records-policy-toggle",1,folder,_=>{});
        try
        {
            var service=world.Records;
            var runtime=world.Scopes.Root;
            var adventure=world.Scopes.Open(ScopeKind.Adventure,runtime,OwnerRef.System,"toggle-adventure");
            var fight=world.Scopes.Open(ScopeKind.Battle,adventure,OwnerRef.System,Battle);
            var header=new ArchiveHeader{Adventure="toggle-adventure",Perspective=Player,Name="Toggle",GameBuild="25641160",
                CoreVersion="0.1.162",RulesVersion="archive-fixture",UpdatedUtc=RecordJson.Stamp()};
            var cursor=AdventureRecordService.ReaderWindow("room",1,"toggle-adventure",Player,"");
            var preview=AdventureRecordService.ReaderWindow("room",1,"toggle-adventure",Player,"first");
            Require(cursor!=preview&&preview!=AdventureRecordService.ReaderWindow("room",1,"toggle-adventure",Player,"next"),
                "temporary DPT acknowledged the durable history cursor");
            var memory=new RecordStore(folder,_=>{}).OpenMemory(header);
            Set(service,"active",memory);Set(service,"battle",fight);Set(service,"battleId",Battle);Set(service,"nativeOrigin",true);
            Invoke(service,"ApplyCaptureSwitch",false);
            var gap=memory.Facts.Values.Single().Fact;
            Require(gap.Kind==RecordEventKind.CoverageGap&&gap.Gap==RecordGapKind.RoundStart&&gap.RoundId==null,
                "disabling marks the existing battle interval as a gap without inventing events");
            Set(service,"captureEnabled",true);Set(service,"detail",RecordDetailLevel.Basic);
            Invoke(service,"ApplyCaptureSwitch",true);
            memory.Fence();
            Require(memory.HasArchive&&memory.PersistWrites&&memory.Facts.Count==2,"enabling persists the on-demand gap stream and resumes real capture");
            var reopened=new RecordStore(folder,_=>{}).Resolve(Player,"toggle-adventure");
            var kinds=reopened.Book.Facts.Values.Select(row=>row.Fact).ToArray();
            Require(kinds.Length==2&&kinds[0].Kind==RecordEventKind.CoverageGap&&kinds[1].Kind==RecordEventKind.CoverageGap&&
                kinds[1].Gap==RecordGapKind.State,"the reopened record keeps both gap markers and no fabricated facts");
            Set(service,"adventure",adventure);
            Set(service,"captureEnabled",false);
            Invoke(service,"ApplyCaptureSwitch",false);
            memory.Put(new ArchivedFact{Fact=new RecordFact{Kind=RecordEventKind.BattleResult,AdventureId=header.Adventure,
                Sequence=memory.Head+1,OperationId="relay-only",StepId="result",RecordedUtc=RecordJson.Stamp()}});
            var personal=memory.PersonalRead();
            Require(!personal.Facts.Values.Any(f=>f.Fact.OperationId=="relay-only")&&memory.Facts.Values.Any(f=>f.Fact.OperationId=="relay-only"),
                "personal history must omit relay facts without changing the host stream");
            Invoke(service,"CloseAdventure",adventure);
            memory.Fence();
            var closed=new RecordStore(folder,_=>{}).Resolve(Player,header.Adventure).Book;
            Require(!closed.Facts.Values.Any(r=>r.Fact.OperationId=="relay-only")&&closed.Facts.Values.Last().Fact.Kind==RecordEventKind.AdventureClosed,
                "relay-only facts were persisted or the existing archive did not close");
            Set(service,"active",null);Set(service,"battle",null);Set(service,"battleId","");Set(service,"nativeOrigin",false);
            world.Scopes.Close(fight);world.Scopes.Close(adventure);
        }
        finally{world.Close();}
    }

    private static void CheckFixtures(string folder)
    {
        var seed=new RecordStore(folder,_=>{});
        seed.BeginRecording();
        string basic,detailed,complete,trimmed;
        try
        {
            basic=BuildBasic(seed);
            detailed=BuildDetailed(seed);
            complete=BuildComplete(seed,"policy-complete",true,false);
            trimmed=BuildComplete(seed,"policy-trimmed",false,true);
            BuildEnemy(seed);
            var marks=seed.Favorites(Player);
            marks.SetRecord("policy-basic",true);
            marks.SetBattle("policy-detailed",Battle,true);
            seed.SaveFavorites(Player,marks);
        }
        finally{seed.Close();}
        var world=new RoundServices("records-policy-fixtures",1,folder,_=>{});
        try
        {
            var session=world.Bind("AuraTools","RecordsFixtureReader");
            var records=Ok(session.GetService<IRecordApi>());
            var journal=(IAdventureJournalApi)records;
            var overview=(IAdventureOverviewApi)records;
            var evidence=(IAdventureEvidenceApi)records;

            // Basic captures duration, map, result, rounds, settlements and contributions; no journey or replay.
            var run=Ok(evidence.ReadRunSummary("policy-basic"));
            Require(run.DurationMilliseconds==8000&&!run.DurationPartial&&run.Result=="Win"&&run.Favorite&&run.HasFavorites,
                "basic summary keeps duration, result and favorites from facts alone");
            Require(run.Battles.Single().Result=="Win"&&run.Battles.Single().Detail=="Basic"&&run.Battles.Single().Rounds==1&&
                !run.Battles.Single().ReplayRetained,"basic battle records its result and tier without a replay");
            var basicStats=Ok(records.QueryContributions("policy-basic",new ContributionRange(Battle)));
            Require(basicStats.Team.OutputDpt==6&&basicStats.Team.StartedRounds==1&&basicStats.Rows.Single().Id==Player&&
                basicStats.Rows.Single().HealthLost==6,"basic DPT still uses the original contribution calculation");
            var basicCoverage=Ok(records.GetCoverage("policy-basic"));
            Require(basicCoverage.Checkpoints.Count==0&&basicCoverage.Gaps.Any(g=>g.Kind==RecordGapKind.Visual&&g.Reason==ContributionStatistics.BasicReason)&&
                basicCoverage.Gaps.Any(g=>g.Kind==RecordGapKind.Audio&&g.Reason.Contains("未采集声音"))&&
                !records.GetCheckpoint("policy-basic",long.MaxValue).IsSuccess,"basic coverage states its missing visual, audio and checkpoint evidence");
            var basicTimeline=Ok(overview.ReadTimeline("policy-basic",0,30));
            Require(basicTimeline.Entries.Any(e=>e.Title=="战斗结果"&&e.Choice=="胜利")&&
                basicTimeline.Entries.Any(e=>e.Title=="地图推进"&&e.Choice=="7")&&
                basicTimeline.Entries.Any(e=>e.Event=="AdventureClosed"),"basic timeline is built from battle, map and result facts");
            var basicJournal=Ok(journal.ReadJournal("policy-basic",0,10));
            Require(basicJournal.Entries.Count==0&&basicJournal.PlayedMilliseconds==8000&&!basicJournal.PartialDuration,
                "basic journal page falls back to the recorded fact duration");
            var basicGrowth=Ok(overview.ReadGrowth("policy-basic"));
            Require(basicGrowth.Changes.Count==0&&basicGrowth.Wallet==null&&basicGrowth.PlayedMilliseconds==8000,
                "basic growth has no invented assets");

            // Detailed adds journey, actions/checkpoints and gap markers, but not scene/sound.
            var detailedRun=Ok(evidence.ReadRunSummary("policy-detailed"));
            Require(detailedRun.DurationMilliseconds==7000&&detailedRun.Wallet==5&&detailedRun.Battles.Single().Detail=="Detailed"&&
                detailedRun.Battles.Single().Favorite&&!detailedRun.Battles.Single().ReplayRetained&&
                detailedRun.HasFavorites,"detailed summary reads journal duration/assets and battle favorite");
            Require(Ok(records.GetCheckpoint("policy-detailed",3)).Sequence==3,"detailed capture keeps public checkpoints");
            var detailedCoverage=Ok(records.GetCoverage("policy-detailed"));
            Require(detailedCoverage.Gaps.Any(g=>g.Kind==RecordGapKind.Visual&&g.Reason==ContributionStatistics.DetailedReason)&&
                detailedCoverage.Gaps.Any(g=>g.Kind==RecordGapKind.Recording),"detailed coverage names the missing scene and the disabled interval");
            var detailedGrowth=Ok(overview.ReadGrowth("policy-detailed"));
            Require(detailedGrowth.Changes.Count==1&&detailedGrowth.Changes[0].Container=="Deck"&&detailedGrowth.Changes[0].Before==0&&
                detailedGrowth.Changes[0].After==1&&detailedGrowth.Wallet==5,"detailed growth lists real asset changes and latest counts");
            var detailedTimeline=Ok(overview.ReadTimeline("policy-detailed",0,30));
            Require(detailedTimeline.Entries.Any(e=>e.Title=="购买商品"),"detailed timeline includes journey entries");

            // Complete adds a restorable scene and sound; retention markers downgrade the replay without deleting facts.
            var completeRun=Ok(evidence.ReadRunSummary("policy-complete"));
            Require(completeRun.Battles.Single().Detail=="Complete"&&completeRun.Battles.Single().ReplayRetained,"complete battle keeps its replay evidence");
            var completeCoverage=Ok(records.GetCoverage("policy-complete"));
            Require(!completeCoverage.Gaps.Any(g=>g.Kind==RecordGapKind.Visual),"complete presentation clears the sequence-wide visual gap");
            Require(completeCoverage.Gaps.Any(g=>g.Kind==RecordGapKind.Audio&&g.Reason.Contains("AudioManager")),"complete records use the original audio coverage statement");
            var trimmedRun=Ok(evidence.ReadRunSummary("policy-trimmed"));
            Require(trimmedRun.Battles.Single().Detail=="Complete"&&!trimmedRun.Battles.Single().ReplayRetained&&
                Ok(records.GetCoverage("policy-trimmed")).Gaps.Any(g=>g.Kind==RecordGapKind.Visual&&g.Reason==ContributionStatistics.RetentionReason),
                "a trimmed complete battle keeps its facts but reports the retention reason");

            // Faction filter: enemy outgoing damage is selectable without changing the player team's DPT.
            var friendly=Ok(records.QueryContributions("policy-enemy",new ContributionRange(Battle,team:CombatTeam.Players),ContributionGroup.Executor));
            var enemy=Ok(records.QueryContributions("policy-enemy",new ContributionRange(Battle,team:CombatTeam.Enemies),ContributionGroup.Executor));
            Require(friendly.Team.HealthLost==6&&friendly.Rows.Single().Id=="actor/1"&&friendly.Rows.All(r=>r.Id!="enemy-1/1")&&
                enemy.Team.HealthLost==6&&enemy.Team.OutputDpt==6&&enemy.Rows.Single().Id=="enemy-1/1",
                "friendly and enemy factions use the same DPT evidence separately");

            var catalog=Ok(records.ListRecords());
            Require(catalog.Single(r=>r.Id=="policy-basic").Favorite&&catalog.Single(r=>r.Id=="policy-detailed").HasFavorites&&
                !catalog.Single(r=>r.Id=="policy-detailed").Favorite,"list rows expose record and battle favorites");
            var retention=Ok(records.ReadRetention());
            Require(!retention.Enabled&&retention.Detail==RecordDetailLevel.Detailed&&retention.MaxAdventures==200&&retention.MaxReplays==20&&
                retention.Adventures==5&&retention.FavoriteAdventures==1&&retention.FavoriteBattles==1,
                "retention reports effective settings and canonical counts");
        }
        finally{world.Close();}
    }

    private static string BuildBasic(RecordStore store)
    {
        const string adventure="policy-basic";
        var book=store.Open(Header(adventure),true);
        Put(book,Fact(1,adventure,"",RecordEventKind.AdventureOpened,"adventure/"+adventure,"open"));
        var map=Fact(2,adventure,"",RecordEventKind.MapAdvanced,"map/"+adventure,"level/7");map.Detail="7";Put(book,map);
        var open=Fact(3,adventure,Battle,RecordEventKind.BattleOpened,"battle/"+Battle,"open");open.Detail="stage-1";Put(book,open);
        Round(book,adventure,4,"r1",1);
        Put(book,PlayerHit(5,adventure,Battle,"r1"));
        var result=Fact(6,adventure,Battle,RecordEventKind.BattleResult,"battle/"+Battle,"result");result.Detail="Win";Put(book,result);
        Put(book,Fact(7,adventure,Battle,RecordEventKind.BattleClosed,"battle/"+Battle,"close"));
        Put(book,Fact(8,adventure,"",RecordEventKind.AdventureClosed,"adventure/"+adventure,"close"));
        Policy(book,adventure,Battle,"Basic",8);
        return store.Seal(book,book.Head).Id;
    }

    private static string BuildDetailed(RecordStore store)
    {
        const string adventure="policy-detailed";
        var book=store.Open(Header(adventure),true);
        Put(book,Fact(1,adventure,"",RecordEventKind.AdventureOpened,"adventure/"+adventure,"open"));
        var open=Fact(2,adventure,Battle,RecordEventKind.BattleOpened,"battle/"+Battle,"open");open.Detail="stage-1";Put(book,open);
        Round(book,adventure,3,"r1",1);
        book.PutCheckpoint(new ArchivedCheckpoint{Adventure=adventure,Perspective=Player,Battle=Battle,Sequence=3,Milliseconds=3000,
            Units=new[]{Unit("actor",CombatTeam.Players,20,30),Unit("enemy",CombatTeam.Enemies,14,18)}});
        Put(book,PlayerHit(4,adventure,Battle,"r1"));
        var result=Fact(5,adventure,Battle,RecordEventKind.BattleResult,"battle/"+Battle,"result");result.Detail="Win";Put(book,result);
        Put(book,Fact(6,adventure,Battle,RecordEventKind.BattleClosed,"battle/"+Battle,"close"));
        Put(book,Fact(7,adventure,"",RecordEventKind.AdventureClosed,"adventure/"+adventure,"close"));
        Policy(book,adventure,Battle,"Detailed",7);
        Journey(book,adventure,1,"SessionOpened","开始记录本人冒险",0,10,2,1);
        Journey(book,adventure,2,"ShopSettlement","购买商品",7000,5,2,1,new AdventureAssetChange{Container="Deck",Definition="card-1",Instance="c1",Before=0,After=1});
        Journey(book,adventure,3,"SessionClosed","结束本次游玩",7000,5,2,1);
        Observe(book,new RecordObservation{Kind=RecordObservationKind.RecordingGap,Player=Player,AdventureId=adventure,BattleId=Battle,
            OperationId="recording",StepId="gap/1",AfterSequence=6,ObservedUtc=RecordJson.Stamp(),Detail="记录已关闭；关闭期间未采集，不补录。"});
        return store.Seal(book,book.Head).Id;
    }

    private static string BuildComplete(RecordStore store,string adventure,bool scene,bool retained)
    {
        var book=store.Open(Header(adventure),true);
        Put(book,Fact(1,adventure,"",RecordEventKind.AdventureOpened,"adventure/"+adventure,"open"));
        var open=Fact(2,adventure,Battle,RecordEventKind.BattleOpened,"battle/"+Battle,"open");open.Detail="stage-1";Put(book,open);
        Round(book,adventure,3,"r1",1);
        book.PutCheckpoint(new ArchivedCheckpoint{Adventure=adventure,Perspective=Player,Battle=Battle,Sequence=3,Milliseconds=3000,
            Units=new[]{Unit("actor",CombatTeam.Players,20,30),Unit("enemy",CombatTeam.Enemies,14,18)}});
        Put(book,PlayerHit(4,adventure,Battle,"r1"));
        var result=Fact(5,adventure,Battle,RecordEventKind.BattleResult,"battle/"+Battle,"result");result.Detail="Win";Put(book,result);
        Put(book,Fact(6,adventure,Battle,RecordEventKind.BattleClosed,"battle/"+Battle,"close"));
        Put(book,Fact(7,adventure,"",RecordEventKind.AdventureClosed,"adventure/"+adventure,"close"));
        Policy(book,adventure,Battle,"Complete",7);
        if(scene)
        {
            var view=new RecordObservation{Kind=RecordObservationKind.BattlePresentation,Player=Player,AdventureId=adventure,BattleId=Battle,
                OperationId="view/capture",StepId="0000000001",AfterSequence=4,PresentationMilliseconds=4000,ObservedUtc=RecordJson.Stamp()};
            view.Id=RecordJson.Key(Player,Battle,view.OperationId,view.StepId,view.Kind.ToString());
            book.PutObservation(view,new SceneCommit{Build="fixture",Catalog=new ReplayPresentationCapsule(),
                Layout=new ReplayPresentationCheckpoint{EventSequence=4},State=new ReplayVisibleState{PerspectivePlayerId=Player}});
            Observe(book,new RecordObservation{Kind=RecordObservationKind.MediaCue,Player=Player,AdventureId=adventure,BattleId=Battle,
                OperationId="native/presentation",StepId="cue/1",AfterSequence=5,ObservedUtc=RecordJson.Stamp(),
                Media=new RecordedMediaCue{Kind="Start",Channel="Bgm.Main",ResourceKey="music",Resolvable=true,DurationSeconds=1,Volume=1,Pitch=1}});
        }
        if(retained)
            Observe(book,new RecordObservation{Kind=RecordObservationKind.Retention,Player=Player,AdventureId=adventure,BattleId=Battle,
                OperationId="recording",StepId="retention",AfterSequence=7,ObservedUtc=RecordJson.Stamp(),Source="Trimmed",
                Detail=ContributionStatistics.RetentionReason});
        return store.Seal(book,book.Head).Id;
    }

    private static void BuildEnemy(RecordStore store)
    {
        const string adventure="policy-enemy";
        var book=store.Open(Header(adventure),true);
        Put(book,Fact(1,adventure,Battle,RecordEventKind.BattleOpened,"battle/"+Battle,"open"));
        Round(book,adventure,2,"r1",1);
        Put(book,PlayerHit(3,adventure,Battle,"r1"));
        var strike=Fact(4,adventure,Battle,RecordEventKind.EffectSettled,"enemy-op","damage","r1");
        strike.Effect=CombatEffectKind.Damage;strike.Outcome=CombatOutcome.Applied;strike.ActualType="Normal";
        strike.Evidence=CombatEvidence.NativeUnit|CombatEvidence.Application|CombatEvidence.HealthWrite;
        strike.ExecutorId="enemy-1";strike.ExecutorGeneration=1;strike.ExecutorTeam=CombatTeam.Enemies;strike.OriginalTeam=CombatTeam.Enemies;
        strike.OwnerId=null;strike.TargetId="actor";strike.Source="enemy-strike";
        strike.Before=Unit("actor",CombatTeam.Players,20,30);strike.After=Unit("actor",CombatTeam.Players,14,30);strike.HealthLost=6;
        Put(book,strike);
        Put(book,Fact(5,adventure,Battle,RecordEventKind.BattleClosed,"battle/"+Battle,"close"));
        Policy(book,adventure,Battle,"Basic",5);
        store.Seal(book,book.Head);
    }

    private static ArchiveHeader Header(string adventure)=>new(){Adventure=adventure,Name=adventure,Perspective=Player,
        GameBuild="25641160",CoreVersion="0.1.162",RulesVersion="archive-fixture",UpdatedUtc=RecordJson.Stamp()};

    private static RecordFact Fact(long sequence,string adventure,string battle,RecordEventKind kind,string operation,string step,string? round=null)=>new()
    {
        Sequence=sequence,PresentationMilliseconds=sequence*1000,RecordedUtc=RecordJson.Stamp(),AdventureId=adventure,BattleId=battle,
        Kind=kind,OperationId=operation,StepId=step,RoundId=round
    };

    private static RecordedUnit Unit(string id,CombatTeam team,int health,int max)=>
        new(){Id=id,Name=id,Generation=1,Team=team,Health=health,MaximumHealth=max,Shield=0,Dead=health==0};

    private static RecordFact PlayerHit(long sequence,string adventure,string battle,string round)
    {
        var fact=Fact(sequence,adventure,battle,RecordEventKind.EffectSettled,"card-op","damage",round);
        fact.Effect=CombatEffectKind.Damage;fact.Outcome=CombatOutcome.Applied;fact.ActualType="Normal";
        fact.Evidence=CombatEvidence.NativeUnit|CombatEvidence.Application|CombatEvidence.HealthWrite;
        fact.ExecutorId="actor";fact.ExecutorGeneration=1;fact.ExecutorTeam=CombatTeam.Players;fact.OriginalTeam=CombatTeam.Players;
        fact.OwnerId=Player;fact.ControllerId=Player;fact.TargetId="enemy";fact.Source="strike";fact.ActionId="play-1";
        fact.Before=Unit("enemy",CombatTeam.Enemies,20,18);fact.After=Unit("enemy",CombatTeam.Enemies,14,18);fact.HealthLost=6;
        return fact;
    }

    private static void Round(RecordBook book,string adventure,long sequence,string id,int revision)
    {
        var fact=Fact(sequence,adventure,Battle,RecordEventKind.RoundOpened,"round/"+Battle,id,id);
        fact.HostRoundRevision=revision;fact.Party=new[]{Player};fact.Opening=false;
        Put(book,fact);
    }

    private static void Policy(RecordBook book,string adventure,string battle,string level,long after)=>Observe(book,
        new RecordObservation{Kind=RecordObservationKind.RecordingPolicy,Player=Player,AdventureId=adventure,BattleId=battle,
            OperationId="recording",StepId="detail",AfterSequence=after,ObservedUtc=RecordJson.Stamp(),Source=level});

    private static void Journey(RecordBook book,string adventure,long order,string kind,string title,long active,int wallet,int deck,int relics,
        AdventureAssetChange? change=null)=>Observe(book,new RecordObservation{Kind=RecordObservationKind.AdventureJournal,Player=Player,
            AdventureId=adventure,OperationId="journal-"+order,StepId=order.ToString(),AfterSequence=0,ObservedUtc=RecordJson.Stamp(),
            Journey=new AdventureJournalEntry{Order=order,Session="session-1",Event=kind,Title=title,TimeUtc=RecordJson.Stamp(),
                ActiveMilliseconds=active,Wallet=wallet,DeckSize=deck,EquippedRelics=relics,
                Changes=change==null?Array.Empty<AdventureAssetChange>():new[]{change}}});

    private static void Observe(RecordBook book,RecordObservation observation)
    {
        observation.Id=RecordJson.Key(observation.Player,observation.BattleId,observation.OperationId,observation.StepId,observation.Kind.ToString());
        book.PutObservation(observation);
    }

    private static void Put(RecordBook book,RecordFact fact)=>book.Put(new ArchivedFact{Fact=fact,Audience=new[]{Player}});

    private static object? Invoke(object target,string name,params object?[] args)=>target.GetType()
        .GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(target,args);
    private static void Set(object target,string name,object? value)=>target.GetType()
        .GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(target,value);
}
