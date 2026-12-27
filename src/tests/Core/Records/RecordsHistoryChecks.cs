#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Core.Hosting.Modules;
using Aura.Core.Records;
using Aura.Core.Replay.Contract;
using Newtonsoft.Json.Linq;

namespace Aura.Services.Tests;

internal static class RecordsHistoryChecks
{
    private const string Player="local";

    internal static void Run(string root)
    {
        CheckLibrary(Path.Combine(root,"library"));
        CheckOverviewAndGrowth(Path.Combine(root,"overview"));
        CheckLongGrowthPages();
        CheckReplayRetention(Path.Combine(root,"replays"));
        CheckAdventureRetention(Path.Combine(root,"adventures"));
        CheckInterruptedRetention(Path.Combine(root,"interrupted"));
        CheckFavoritesAndDelete(Path.Combine(root,"delete"));
    }

    private static void CheckLongGrowthPages()
    {
        const int size=12;
        var entries=Enumerable.Range(0,320).Select(n=>new AdventureJournalEntry{
            Order=n,Title="记录"+n,TimeUtc=At(n),Event="Assets",Session="s",
            Changes=Enumerable.Range(0,n%17==0?0:32).Select(i=>new AdventureAssetChange{
                Container="Deck",Definition="strike",Instance=n+"/"+i,Before=i,After=i+1}).ToArray()}).ToArray();
        var warm=AdventureRecordService.GrowthPage(entries,0,size);
        Require(warm.Changes.Count==size&&warm.More,"long growth first page");
        long before=GC.GetAllocatedBytesForCurrentThread();
        var all=new System.Collections.Generic.List<AdventureGrowthChange>();
        foreach(var entry in entries)
            foreach(var item in entry.Changes)
                all.Add(new AdventureGrowthChange{TimeUtc=entry.TimeUtc,Title=entry.Title,Event=entry.Event,
                    Container=item.Container,Definition=item.Definition,Instance=item.Instance,Before=item.Before,After=item.After});
        long expanded=GC.GetAllocatedBytesForCurrentThread()-before;
        before=GC.GetAllocatedBytesForCurrentThread();
        var sample=AdventureRecordService.GrowthPage(entries,all.Count/2,size);
        long paged=GC.GetAllocatedBytesForCurrentThread()-before;
        Require(sample.Changes.Count==size&&sample.More&&paged<expanded,"one page should allocate fewer rows than full expansion");
        for(int skip=0;skip<=all.Count;skip+=size)
        {
            var (rows,more)=AdventureRecordService.GrowthPage(entries,skip,size);
            Require(rows.Count==Math.Min(size,all.Count-skip)&&more==(skip+size<all.Count),"long growth page boundary");
            for(int i=0;i<rows.Count;i++)
            {
                var a=rows[i];var b=all[skip+i];
                Require(a.Title==b.Title&&a.Event==b.Event&&a.TimeUtc==b.TimeUtc&&a.Instance==b.Instance&&
                    a.Definition==b.Definition&&a.Container==b.Container&&a.Before==b.Before&&a.After==b.After,"growth row changed");
            }
        }
        Console.WriteLine($"Growth rows={all.Count} page={size} expandedBytes={expanded} pageBytes={paged}");
    }

    // ---- fixtures -------------------------------------------------------
    private static string At(int minute)=>new DateTime(2026,3,1,0,0,0,DateTimeKind.Utc).AddMinutes(minute).ToString("o",CultureInfo.InvariantCulture);

    private static ArchiveHeader Header(string adventure,string time)=>new()
    {
        Adventure=adventure,Name="同名存档",Perspective=Player,GameBuild="25641160",
        CoreVersion="0.1.162",RulesVersion="history-fixture",UpdatedUtc=time
    };

    private static RecordFact Fact(string adventure,long seq,RecordEventKind kind,string battle,string operation,string step,string time,
        long milliseconds=0,string detail="",string round="")=>new()
    {
        Sequence=seq,PresentationMilliseconds=milliseconds,RecordedUtc=time,AdventureId=adventure,BattleId=battle,Kind=kind,
        OperationId=operation,StepId=step,Detail=detail,RoundId=round.Length==0?null:round
    };

    private static RecordFact RoundFact(string adventure,long seq,string battle,string round,string time,long milliseconds)
    {
        var fact=Fact(adventure,seq,RecordEventKind.RoundOpened,battle,"round/"+battle,round,time,milliseconds,round:round);
        fact.Party=new[]{Player};fact.HostRoundRevision=int.Parse(round,NumberStyles.None,CultureInfo.InvariantCulture);
        return fact;
    }

    private static RecordedUnit Unit(int health)=>new()
    {
        Id="enemy",Name="乙",Generation=1,Team=CombatTeam.Enemies,MaximumHealth=18,Health=health,Shield=0
    };

    private static RecordFact Damage(string adventure,long seq,string battle,string round,string time,long milliseconds,int healthLost)
    {
        var fact=Fact(adventure,seq,RecordEventKind.EffectSettled,battle,"op/"+seq,"damage",time,milliseconds,round:round);
        fact.TargetId="enemy";fact.ExecutorId="actor";fact.ExecutorGeneration=1;fact.ExecutorTeam=CombatTeam.Players;
        fact.TargetEffectiveTeam=CombatTeam.Enemies;fact.OwnerId=Player;fact.ActionId="play-1";fact.Source="strike";
        fact.Effect=CombatEffectKind.Damage;fact.Outcome=CombatOutcome.Applied;fact.ActualType="Normal";
        fact.Evidence=CombatEvidence.NativeUnit|CombatEvidence.Application|CombatEvidence.HealthWrite;
        fact.Before=Unit(18);fact.After=Unit(18-healthLost);fact.HealthLost=healthLost;fact.ShieldAbsorbed=0;
        return fact;
    }

    private static RecordObservation Note(string adventure,string battle,RecordObservationKind kind,string operation,string step,long after,
        string time,string source="",string detail="",AdventureJournalEntry? journey=null,RecordedMediaCue? media=null)=>new()
    {
        Kind=kind,Player=Player,AdventureId=adventure,BattleId=battle,OperationId=operation,StepId=step,AfterSequence=after,
        ObservedUtc=time,PresentationMilliseconds=after*100,Source=source,Detail=detail,Journey=journey,Media=media,
        Id=RecordJson.Key(Player,battle,operation,step,kind.ToString())
    };

    private static SceneCommit Scene(long after)=>new()
    {
        Build="fixture",Catalog=new ReplayPresentationCapsule(),State=new ReplayVisibleState{PerspectivePlayerId=Player},
        Layout=new ReplayPresentationCheckpoint{EventSequence=after}
    };

    private static RecordResources Manifest()
    {
        var value=new RecordResources{Revision=2,Entries=new[]{new RecordedResource{Key="Archive/strike",Version="2",Kind="Card",Sha256=new string('a',64)}}};
        value.Digest=RecordBook.ResourceDigest(value);
        return value;
    }

    private static void Put(RecordBook book,RecordFact fact)
    {
        if(!book.Put(new ArchivedFact{Fact=fact,Audience=new[]{Player}}))
            throw new InvalidOperationException("Fixture rejected "+fact.Kind+" at "+fact.Sequence+" in "+fact.AdventureId+".");
    }

    private static void Observe(RecordBook book,RecordObservation item,SceneCommit? scene=null)=>book.PutObservation(item,scene);

    // A journal-backed book records canonical order and lets the test pin the archive file timestamp.
    private static void Touch(RecordStore store,string adventure,string time)
    {
        string journal=Path.Combine(store.RecordDirectory(Player,adventure),"journal");
        if(!Directory.Exists(journal))return;
        var stamp=DateTime.Parse(time,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind).ToUniversalTime();
        foreach(string file in Directory.EnumerateFiles(journal,"*.r1"))File.SetLastWriteTimeUtc(file,stamp);
    }

    private static void SeedSimple(RecordStore store,string adventure,bool closed,bool seal,string time)
    {
        var book=store.Open(Header(adventure,time),true);
        Put(book,Fact(adventure,1,RecordEventKind.AdventureOpened,"","adventure/open","open",time));
        bool hasBattle=adventure=="del-battlefav"||adventure=="del-plain";
        if(hasBattle)
        {
            Put(book,Fact(adventure,2,RecordEventKind.BattleOpened,"b1","battle/b1","open",time));
            Put(book,Fact(adventure,3,RecordEventKind.BattleClosed,"b1","battle/b1","close",time));
        }
        if(closed)Put(book,Fact(adventure,hasBattle?4:2,RecordEventKind.AdventureClosed,"","adventure/close","close",time));
        if(seal){book.Fence();store.Seal(book,book.Head);}
    }

    // ---- A. library support: memory book, Attach, TryOpen, Evict ---------
    private static void CheckLibrary(string folder)
    {
        var store=new RecordStore(folder,Console.WriteLine);
        var header=Header("memory-adventure",At(1));
        var memory=store.OpenMemory(header);
        Require(!memory.PersistWrites&&!memory.HasArchive&&!memory.HasPendingWrites&&!memory.CanQueue&&!store.IsLoaded(memory),
            "memory book starts detached with no archive or journal");
        memory.Fence();
        Put(memory,Fact("memory-adventure",1,RecordEventKind.AdventureOpened,"","adventure/open","open",At(1)));
        var manifest=Manifest();
        memory.PutResources(manifest);
        Observe(memory,Note("memory-adventure","",RecordObservationKind.RecordingGap,"recording","gap",1,At(2),detail:"记录已关闭；关闭期间未采集，不补录。"));
        Require(memory.HasPendingWrites&&memory.Head==1&&!memory.PersistWrites,
            "paused memory writes update indexes and stay pending");
        Require(!Directory.Exists(Path.Combine(folder,"Records")),
            "memory-only book never touches the filesystem");
        Throws<InvalidOperationException>(()=>store.Seal(memory,memory.Head),"unpersisted memory record cannot be sealed");

        store.Attach(memory);
        Require(memory.PersistWrites&&memory.HasArchive&&!memory.HasPendingWrites&&memory.Head==1&&store.IsLoaded(memory),
            "Attach persists a memory record and keeps its head");
        memory.Fence();
        var cold=new RecordStore(folder,Console.WriteLine);
        var reopened=cold.Resolve(Player,"memory-adventure");
        Require(reopened.Info.LastSequence==1&&reopened.Book.Facts.Count==1&&reopened.Book.Observations.Count==1&&
            reopened.Book.ResourceManifests.Count==1,"attached memory rows reload in original order");

        Require(store.TryOpen(Header("missing-adventure",At(1)))==null,"TryOpen does not create a missing record");
        Require(ReferenceEquals(store.TryOpen(header),memory),"TryOpen reuses the live persisted book");
        store.Evict(memory);
        Require(!store.IsLoaded(memory)&&!store.IsLoaded(Player,"memory-adventure"),"Evict removes the cached book");
        var paused=store.TryOpen(header);
        Require(paused!=null&&!ReferenceEquals(paused,memory)&&paused!.Facts.Count==1,"TryOpen reopens from disk after Evict");

        paused!.PersistWrites=false;
        Put(paused,Fact("memory-adventure",2,RecordEventKind.AdventureClosed,"","adventure/close","close",At(3)));
        Require(paused.HasPendingWrites&&paused.Head==2,"a paused disk record holds pending rows");
        var beforeAttach=new RecordStore(folder,Console.WriteLine).Resolve(Player,"memory-adventure").Book;
        Require(beforeAttach.Head==1&&!beforeAttach.Facts.ContainsKey(2),"pending disk rows are not written before Attach");
        store.Attach(paused);
        Require(paused.PersistWrites&&!paused.HasPendingWrites,"Attach resumes a paused disk record");
        paused.Fence();
        var afterAttach=new RecordStore(folder,Console.WriteLine).Resolve(Player,"memory-adventure").Book;
        Require(afterAttach.Head==2&&afterAttach.Facts.Count==2&&afterAttach.Facts[2].Fact.Kind==RecordEventKind.AdventureClosed,
            "pending disk rows persist after Attach");

        var duplicate=store.OpenMemory(Header("memory-adventure",At(1)));
        Throws<IOException>(()=>store.Attach(duplicate),"a memory book never overwrites an existing run");
        store.Close();
        cold.Close();
    }

    // ---- D. overview and growth enrichment ------------------------------
    private static void CheckOverviewAndGrowth(string folder)
    {
        var seed=new RecordStore(folder,Console.WriteLine);seed.BeginRecording();
        try
        {
            var journey=seed.Open(Header("journey",At(7)),true);
            Put(journey,Fact("journey",1,RecordEventKind.AdventureOpened,"","adventure/open","open",At(1)));
            Put(journey,Fact("journey",2,RecordEventKind.BattleOpened,"b1","battle/b1","open",At(2),100,"1-1"));
            Put(journey,RoundFact("journey",3,"b1","1",At(2),200));
            Put(journey,RoundFact("journey",4,"b1","2",At(2),250));
            Put(journey,Damage("journey",5,"b1","1",At(3),300,5));
            Put(journey,Fact("journey",6,RecordEventKind.BattleResult,"b1","battle/b1","result",At(3),350,"Win"));
            Put(journey,Fact("journey",7,RecordEventKind.BattleClosed,"b1","battle/b1","close",At(3),400));
            Put(journey,Fact("journey",8,RecordEventKind.BattleOpened,"b2","battle/b2","open",At(4),500,"1-2"));
            Put(journey,RoundFact("journey",9,"b2","1",At(4),550));
            Put(journey,Fact("journey",10,RecordEventKind.BattleResult,"b2","battle/b2","result",At(5),600,"Loss"));
            Put(journey,Fact("journey",11,RecordEventKind.BattleClosed,"b2","battle/b2","close",At(5),650));
            Put(journey,Fact("journey",12,RecordEventKind.MapAdvanced,"","map/advance","level/2",At(6),700,"2"));
            Put(journey,Fact("journey",13,RecordEventKind.AdventureClosed,"","adventure/close","close",At(7),800));
            Observe(journey,Note("journey","b1",RecordObservationKind.RecordingPolicy,"recording","detail",7,At(3),source:"Complete"));
            Observe(journey,Note("journey","b2",RecordObservationKind.RecordingPolicy,"recording","detail",11,At(5),source:"Detailed"));
            Observe(journey,Note("journey","b1",RecordObservationKind.BattlePresentation,"view/b1","01",6,At(3)),Scene(6));
            Observe(journey,Note("journey","",RecordObservationKind.AdventureJournal,"journal/s1","1",13,At(1),journey:new AdventureJournalEntry{
                Order=1,Event="SessionOpened",Title="开始记录本人冒险",TimeUtc=At(1),Session="s1",ActiveMilliseconds=0,
                Wallet=10,DeckSize=5,EquippedRelics=1,Changes=Array.Empty<AdventureAssetChange>()}));
            Observe(journey,Note("journey","",RecordObservationKind.AdventureJournal,"journal/s1","2",13,At(4),journey:new AdventureJournalEntry{
                Order=2,Event="Assets",Title="获得卡牌",TimeUtc=At(4),Session="s1",ActiveMilliseconds=1500,
                Wallet=12,DeckSize=6,EquippedRelics=2,Changes=new[]{
                    new AdventureAssetChange{Container="Deck",Definition="strike",Instance="c-1",Before=0,After=1},
                    new AdventureAssetChange{Container="Relic",Definition="ring",Instance="r-1",Before=0,After=1},
                    new AdventureAssetChange{Container="Wallet",Definition="Gold",Instance="",Before=5,After=10}}}));
            Observe(journey,Note("journey","",RecordObservationKind.AdventureJournal,"journal/s1","3",13,At(5),journey:new AdventureJournalEntry{
                Order=3,Event="SessionClosed",Title="结束本次游玩",TimeUtc=At(5),Session="s1",ActiveMilliseconds=2000,
                Wallet=12,DeckSize=6,EquippedRelics=2,Changes=Array.Empty<AdventureAssetChange>()}));
            journey.Fence();
            seed.Seal(journey,13);

            var basic=seed.Open(Header("basic",At(3)),true);
            Put(basic,Fact("basic",1,RecordEventKind.AdventureOpened,"","adventure/open","open",At(1)));
            Put(basic,Fact("basic",2,RecordEventKind.BattleOpened,"basic-b","battle/basic-b","open",At(2),500,"2-1"));
            Put(basic,Fact("basic",3,RecordEventKind.BattleClosed,"basic-b","battle/basic-b","close",At(2),500));
            Put(basic,Fact("basic",4,RecordEventKind.AdventureClosed,"","adventure/close","close",At(3),500));
            basic.Fence();
            seed.Seal(basic,4);
        }
        finally{seed.Close();}

        var world=new RoundServices("records-history-overview",1,folder,Console.WriteLine);
        try
        {
            var session=world.Bind("Archive","History");
            var records=Ok(session.GetService<IRecordApi>());
            var evidence=(IAdventureEvidenceApi)records;
            var overview=(IAdventureOverviewApi)records;

            var marked=Ok(records.SetRecordFavorite("journey",true));
            Require(marked.Favorite&&marked.HasFavorites,"record favorite is returned on the record");
            var battleMarked=Ok(records.SetBattleFavorite("journey","b2",true));
            Require(battleMarked.Favorite&&battleMarked.HasFavorites,"a battle favorite preserves the existing adventure favorite");
            var missingBattle=records.SetBattleFavorite("journey","missing",true);
            Require(!missingBattle.IsSuccess&&missingBattle.Error.Code==CoreErrorCode.SourceUnavailable,"unknown battle is rejected");
            Require(records.SetBattleFavorite("journey","",true).Error.Code==CoreErrorCode.InvalidInput,"empty battle id is invalid");
            var onlyBattle=Ok(records.SetRecordFavorite("journey",false));
            Require(!onlyBattle.Favorite&&onlyBattle.HasFavorites,"removing the adventure favorite retains its battle favorite");
            Require(Ok(records.SetRecordFavorite("journey",true)).Favorite,"favorite toggle restores");

            var run=Ok(evidence.ReadRunSummary("journey"));
            Require(run.StartedUtc==At(1)&&run.Stage=="2"&&run.Status=="已结束"&&run.Result=="Loss",
                "run header keeps old semantics and reports the latest battle result");
            Require(run.DurationMilliseconds==2000&&!run.DurationPartial,"journey duration comes from the closed session");
            Require(run.Favorite&&run.HasFavorites&&run.Wallet==12&&run.DeckSize==6&&run.EquippedRelics==2,
                "run assets and favorites are filled");
            Require(run.Battles.Count==2,"two battles are linked");
            var first=run.Battles[0];
            Require(first.Id=="b1"&&first.StartedUtc==At(2)&&first.Stage=="1-1"&&first.Result=="Win"&&first.Detail=="Complete"&&
                !first.Favorite&&first.ReplayRetained&&first.Rounds==2,"first battle link retains its complete replay");
            var second=run.Battles[1];
            Require(second.Id=="b2"&&second.StartedUtc==At(4)&&second.Stage=="1-2"&&second.Result=="Loss"&&second.Detail=="Detailed"&&
                second.Favorite&&!second.ReplayRetained&&second.Rounds==1,"second battle link reports detailed evidence and favorite");

            var full=Ok(overview.ReadOverview("journey"));
            Require(full.Result=="Loss"&&full.Battles.Count==2&&full.Favorite&&full.HasFavorites&&full.BestHit==5&&
                full.Players.Team.HealthLost==5,"overview reuses run enrichment and damage evidence");
            Require(full.Mvp==null,"overview no longer ranks a product MVP");

            var sealRow=Ok(records.ListRecords()).Single(row=>row.Sealed&&row.AdventureId=="journey");
            var sealedRun=Ok(evidence.ReadRunSummary(sealRow.Id));
            Require(sealedRun.Status=="已封存"&&sealedRun.Result=="Loss"&&!sealedRun.Favorite&&sealedRun.Battles.Count==2&&
                sealedRun.DurationMilliseconds==2000&&!sealedRun.DurationPartial,"sealed view summary is frozen and unmarked");

            var growth=Ok(overview.ReadGrowth("journey",0,2));
            Require(growth.Changes.Count==2&&growth.HasMore&&growth.PlayedMilliseconds==2000&&!growth.PartialDuration&&
                growth.Wallet==12&&growth.DeckSize==6&&growth.EquippedRelics==2,"growth first page flattens journal changes");
            Require(growth.Changes[0].Container=="Deck"&&growth.Changes[0].Definition=="strike"&&growth.Changes[0].Instance=="c-1"&&
                growth.Changes[0].Before==0&&growth.Changes[0].After==1&&growth.Changes[0].Event=="Assets"&&
                growth.Changes[0].Title=="获得卡牌"&&growth.Changes[0].TimeUtc==At(4),"first growth change carries its entry context");
            var secondPage=Ok(overview.ReadGrowth("journey",1,1));
            Require(secondPage.Changes.Count==1&&secondPage.HasMore&&secondPage.Changes[0].Container=="Relic"&&
                secondPage.Changes[0].After==1,"growth skip and count page the changes");
            var lastPage=Ok(overview.ReadGrowth("journey",2,1));
            Require(lastPage.Changes.Count==1&&!lastPage.HasMore&&lastPage.Changes[0].Container=="Wallet"&&
                lastPage.Changes[0].Before==5&&lastPage.Changes[0].After==10,"last growth page ends the page");
            Require(overview.ReadGrowth("journey",-1,1).Error.Code==CoreErrorCode.InvalidInput,"negative growth skip is rejected");
            var exact=Ok(overview.ReadGrowth("journey",0,3));
            var beyond=Ok(overview.ReadGrowth("journey",int.MaxValue,12));
            Require(!exact.HasMore&&exact.Changes.Count==3&&!beyond.HasMore&&beyond.Changes.Count==0&&
                beyond.Wallet==growth.Wallet&&beyond.PlayedMilliseconds==growth.PlayedMilliseconds,
                "exact and empty pages retain the full snapshot metadata without overflowing skip");
            var sealedPage=Ok(overview.ReadGrowth(sealRow.Id,1,2));
            Require(!sealedPage.HasMore&&sealedPage.Changes.Count==2&&sealedPage.Changes[0].Container=="Relic"&&
                sealedPage.Changes[1].Container=="Wallet","sealed growth pages preserve entry and change order");
            Require(overview.ReadGrowth("journey",0,0).Error.Code==CoreErrorCode.InvalidInput,"empty growth page is rejected");

            var basicRun=Ok(evidence.ReadRunSummary("basic"));
            Require(basicRun.DurationMilliseconds==500&&!basicRun.DurationPartial&&basicRun.Result==""&&basicRun.Wallet==null&&
                basicRun.Battles.Single().Detail==""&&!basicRun.Battles.Single().ReplayRetained&&basicRun.Battles.Single().Rounds==0,
                "basic summary falls back to the fact clock without a policy or journal");
            var basicGrowth=Ok(overview.ReadGrowth("basic"));
            Require(basicGrowth.Changes.Count==0&&!basicGrowth.HasMore&&basicGrowth.PlayedMilliseconds==500&&!basicGrowth.PartialDuration&&
                basicGrowth.Wallet==null&&basicGrowth.DeckSize==null&&basicGrowth.EquippedRelics==null,"basic growth has no journal and no assets");
            var basicSeal=Ok(records.ListRecords()).Single(row=>row.Sealed&&row.AdventureId=="basic");
            var basicSealedRun=Ok(evidence.ReadRunSummary(basicSeal.Id));
            Require(basicSealedRun.Status=="已封存"&&basicSealedRun.DurationMilliseconds==500&&!basicSealedRun.DurationPartial,
                "sealed basic duration is closed");
            Require(!Ok(overview.ReadGrowth(basicSeal.Id)).PartialDuration,"sealed basic growth duration is closed");

            var retention=Ok(records.ReadRetention());
            Require(retention.Adventures==2&&retention.CompleteReplays==1&&retention.FavoriteAdventures==1&&retention.FavoriteBattles==1&&
                !retention.Enabled&&retention.Detail==RecordDetailLevel.Detailed&&retention.MaxAdventures==200&&retention.MaxReplays==20,
                "read retention reports policy and counts without side effects");
        }
        finally{world.Close();}
    }

    // ---- C. MaxReplays: trim oldest complete replay evidence only -------
    private static void CheckReplayRetention(string folder)
    {
        var seed=new RecordStore(folder,Console.WriteLine);seed.BeginRecording();
        try
        {
            var r1=seed.Open(Header("r1",At(6)),true);
            var manifest=Manifest();
            Put(r1,Fact("r1",1,RecordEventKind.BattleOpened,"b-old","battle/b-old","open",At(1),100,"1-1"));
            Put(r1,RoundFact("r1",2,"b-old","1",At(1),200));
            var hit=Damage("r1",3,"b-old","1",At(1),300,5);hit.Resources=manifest.Digest;Put(r1,hit);
            Put(r1,Fact("r1",4,RecordEventKind.BattleResult,"b-old","battle/b-old","result",At(2),350,"Win"));
            Put(r1,Fact("r1",5,RecordEventKind.BattleClosed,"b-old","battle/b-old","close",At(2),400));
            Put(r1,Fact("r1",6,RecordEventKind.BattleOpened,"b-mid","battle/b-mid","open",At(3),500,"1-2"));
            Put(r1,RoundFact("r1",7,"b-mid","1",At(3),600));
            Put(r1,Fact("r1",8,RecordEventKind.BattleResult,"b-mid","battle/b-mid","result",At(4),650,"Win"));
            Put(r1,Fact("r1",9,RecordEventKind.BattleClosed,"b-mid","battle/b-mid","close",At(4),700));
            Put(r1,Fact("r1",10,RecordEventKind.BattleOpened,"b-detailed","battle/b-detailed","open",At(5),800,"1-3"));
            Put(r1,Fact("r1",11,RecordEventKind.BattleClosed,"b-detailed","battle/b-detailed","close",At(5),850));
            Put(r1,Fact("r1",12,RecordEventKind.BattleOpened,"b-basic","battle/b-basic","open",At(6),900,"1-4"));
            Put(r1,Fact("r1",13,RecordEventKind.BattleClosed,"b-basic","battle/b-basic","close",At(6),950));
            r1.PutCheckpoint(new ArchivedCheckpoint{Adventure="r1",Perspective=Player,Battle="b-old",Sequence=3,Milliseconds=300,
                Units=new[]{Unit(13)},Gaps=Array.Empty<RecordGapKind>()});
            r1.PutResources(manifest);
            r1.PutDecision(new ArchivedCheckpoint{Adventure="r1",Perspective=Player,Battle="b-old",Sequence=3,Milliseconds=300,
                Units=Array.Empty<RecordedUnit>(),Gaps=Array.Empty<RecordGapKind>(),Simulation=new JObject{["private"]=1}});
            Observe(r1,Note("r1","b-old",RecordObservationKind.RecordingPolicy,"recording","detail",5,At(2),source:"Complete"));
            Observe(r1,Note("r1","b-old",RecordObservationKind.BattlePresentation,"view","01",3,At(2)),Scene(3));
            Observe(r1,Note("r1","b-old",RecordObservationKind.MediaCue,"native/presentation","cue-1",3,At(2),
                media:new RecordedMediaCue{Channel="voice",Kind="Start",ResourceKey="old",DurationSeconds=1,Volume=1,Resolvable=true}));
            Observe(r1,Note("r1","b-mid",RecordObservationKind.RecordingPolicy,"recording","detail",9,At(4),source:"Complete"));
            Observe(r1,Note("r1","b-mid",RecordObservationKind.BattlePresentation,"view","01",7,At(4)),Scene(7));
            Observe(r1,Note("r1","b-mid",RecordObservationKind.MediaCue,"native/presentation","cue-2",7,At(4),
                media:new RecordedMediaCue{Channel="voice",Kind="Start",ResourceKey="mid",DurationSeconds=1,Volume=1,Resolvable=true}));
            Observe(r1,Note("r1","b-detailed",RecordObservationKind.RecordingPolicy,"recording","detail",11,At(5),source:"Detailed"));
            Observe(r1,Note("r1","b-detailed",RecordObservationKind.BattlePresentation,"view","01",10,At(5)),Scene(10));
            Observe(r1,Note("r1","b-basic",RecordObservationKind.RecordingPolicy,"recording","detail",13,At(6),source:"Basic"));
            Observe(r1,Note("r1","",RecordObservationKind.AdventureJournal,"journal/s1","1",13,At(6),journey:new AdventureJournalEntry{
                Order=1,Event="Assets",Title="获得卡牌",TimeUtc=At(6),Session="s1",ActiveMilliseconds=1000,Wallet=10,DeckSize=5,EquippedRelics=1,
                Changes=new[]{new AdventureAssetChange{Container="Deck",Definition="strike",Instance="c-1",Before=0,After=1}}}));
            r1.Fence();
            seed.Seal(r1,13);
            Put(r1,Fact("r1",14,RecordEventKind.AdventureClosed,"","adventure/r1","close",At(6),1000));

            var r2=seed.Open(Header("r2",At(9)),true);
            Put(r2,Fact("r2",1,RecordEventKind.BattleOpened,"c-new","battle/c-new","open",At(8),100,"2-1"));
            Put(r2,RoundFact("r2",2,"c-new","1",At(8),200));
            Put(r2,Fact("r2",3,RecordEventKind.BattleResult,"c-new","battle/c-new","result",At(9),250,"Win"));
            Put(r2,Fact("r2",4,RecordEventKind.BattleClosed,"c-new","battle/c-new","close",At(9),300));
            Observe(r2,Note("r2","c-new",RecordObservationKind.RecordingPolicy,"recording","detail",4,At(9),source:"Complete"));
            Observe(r2,Note("r2","c-new",RecordObservationKind.BattlePresentation,"view","01",2,At(9)),Scene(2));
            Observe(r2,Note("r2","c-new",RecordObservationKind.MediaCue,"native/presentation","cue-1",2,At(9),
                media:new RecordedMediaCue{Channel="voice",Kind="Start",ResourceKey="new",DurationSeconds=1,Volume=1,Resolvable=true}));
            r2.Fence();
            seed.Seal(r2,4);
            Put(r2,Fact("r2",5,RecordEventKind.AdventureClosed,"","adventure/r2","close",At(9),400));

            var r3=seed.Open(Header("r3",At(0)),true);
            Put(r3,Fact("r3",1,RecordEventKind.BattleOpened,"f-old","battle/f-old","open",At(0),100,"3-1"));
            Put(r3,Fact("r3",2,RecordEventKind.BattleClosed,"f-old","battle/f-old","close",At(0),200));
            Observe(r3,Note("r3","f-old",RecordObservationKind.RecordingPolicy,"recording","detail",2,At(0),source:"Complete"));
            Observe(r3,Note("r3","f-old",RecordObservationKind.BattlePresentation,"view","01",1,At(0)),Scene(1));
            Observe(r3,Note("r3","f-old",RecordObservationKind.MediaCue,"native/presentation","cue-1",1,At(0),
                media:new RecordedMediaCue{Channel="voice",Kind="Start",ResourceKey="old",DurationSeconds=1,Volume=1,Resolvable=true}));
            r3.Fence();
            seed.Seal(r3,2);
            Put(r3,Fact("r3",3,RecordEventKind.AdventureClosed,"","adventure/r3","close",At(0),300));
        }
        finally{seed.Close();}
        Touch(seed,"r1",At(6));Touch(seed,"r2",At(9));Touch(seed,"r3",At(0));

        string r1Seal;
        var world=new RoundServices("records-history-replays",1,folder,Console.WriteLine);
        try
        {
            var session=world.Bind("Archive","History");
            var records=Ok(session.GetService<IRecordApi>());
            var evidence=(IAdventureEvidenceApi)records;
            SetLimits(world,200,2);
            r1Seal=Ok(records.ListRecords()).Single(row=>row.Sealed&&row.AdventureId=="r1").Id;
            Ok(records.SetRecordFavorite("r3",true));
            Ok(records.SetBattleFavorite("r3","f-old",true));

            string marks=Directory.GetFiles(folder,"favorites.json",SearchOption.AllDirectories).Single();
            var valid=File.ReadAllBytes(marks);
            File.WriteAllText(marks,"{");
            Require(!records.EnforceRetention().IsSuccess&&!records.DeleteRecord("r3").IsSuccess&&
                !records.SetRecordFavorite("r3",false).IsSuccess&&File.ReadAllText(marks)=="{",
                "an unreadable favorite index must prevent cleanup, manual deletion and unprotecting items");
            File.WriteAllBytes(marks,valid);

            var before=Ok(evidence.ReadRunSummary("r1"));
            Require(before.Battles.Single(b=>b.Id=="b-old").ReplayRetained&&before.Battles.Single(b=>b.Id=="b-mid").ReplayRetained&&
                !before.Battles.Single(b=>b.Id=="b-detailed").ReplayRetained&&!before.Battles.Single(b=>b.Id=="b-basic").ReplayRetained,
                "only complete battles report retained replays before trimming");

            Ok(records.EnforceRetention());

            var run=Ok(evidence.ReadRunSummary("r1"));
            var old=run.Battles.Single(b=>b.Id=="b-old");
            Require(old.Detail=="Complete"&&old.Result=="Win"&&old.Rounds==1&&!old.ReplayRetained,
                "trimmed battle keeps policy, result and facts but loses its replay");
            Require(run.Battles.Single(b=>b.Id=="b-mid").ReplayRetained&&!run.Battles.Single(b=>b.Id=="b-detailed").ReplayRetained&&
                !run.Battles.Single(b=>b.Id=="b-basic").ReplayRetained,"newer complete and non-complete battles are untouched");

            var observations=Ok(records.GetLocalObservations("r1",0,13));
            var marker=observations.Single(o=>o.Kind==RecordObservationKind.Retention);
            Require(observations.Count==9&&observations.Count(o=>o.Kind==RecordObservationKind.BattlePresentation)==2&&
                observations.Count(o=>o.Kind==RecordObservationKind.MediaCue)==1&&observations.Count(o=>o.Kind==RecordObservationKind.RecordingPolicy)==4&&
                observations.Count(o=>o.Kind==RecordObservationKind.AdventureJournal)==1,
                "trimming removes only replay-only observations of the trimmed battle");
            Require(marker.Player==Player&&marker.AdventureId=="r1"&&marker.BattleId=="b-old"&&marker.OperationId=="recording"&&
                marker.StepId=="retention"&&marker.Source=="Trimmed"&&marker.Detail==ContributionStatistics.RetentionReason&&
                marker.AfterSequence==5&&marker.Id==RecordJson.Key(Player,"b-old","recording","retention","Retention")&&marker.ObservedUtc.Length>0,
                "trimmed battle receives one retention marker at its last fact");
            Require(!observations.Any(o=>o.BattleId=="b-old"&&o.Kind is RecordObservationKind.BattlePresentation or RecordObservationKind.MediaCue),
                "no replay or media observation remains for the trimmed battle");
            Require(observations.Any(o=>o.Kind==RecordObservationKind.BattlePresentation&&o.BattleId=="b-detailed")&&
                observations.Any(o=>o.Kind==RecordObservationKind.MediaCue&&o.BattleId=="b-mid"),
                "other battles keep their presentation and media evidence");

            var coverage=Ok(records.GetCoverage("r1"));
            var visual=coverage.Gaps.Single(g=>g.Kind==RecordGapKind.Visual&&g.FromSequence==1);
            Require(visual.ThroughSequence==5&&visual.Reason==ContributionStatistics.RetentionReason,
                "coverage explains the trimmed replay with the retention reason");
            Require(Ok(records.GetResources("r1",3)).Entries.Single().Version=="2","trimming preserves recorded resources");

            var sealedRun=Ok(evidence.ReadRunSummary(r1Seal));
            Require(sealedRun.Status=="已封存"&&sealedRun.Battles.Count==4&&!sealedRun.Battles.Single(b=>b.Id=="b-old").ReplayRetained&&
                Ok(records.QueryRecords(r1Seal,0,512)).Count==13,"existing sealed views stay readable without the trimmed evidence");

            var kept=Ok(evidence.ReadRunSummary("r2"));
            Require(kept.Battles.Single().ReplayRetained&&Ok(records.GetLocalObservations("r2",0,4)).Count==3,
                "newest complete replay is kept");
            var favorite=Ok(evidence.ReadRunSummary("r3"));
            Require(favorite.Favorite&&favorite.HasFavorites&&favorite.Battles.Single().Favorite&&favorite.Battles.Single().ReplayRetained&&
                Ok(records.GetLocalObservations("r3",0,2)).Count==3,"favorite record replays are protected and not counted");
            Require(Ok(records.GetLocalObservations("r3",0,2)).All(o=>o.Kind!=RecordObservationKind.Retention),
                "favorite record receives no retention marker");

            var retention=Ok(records.ReadRetention());
            Require(retention.Adventures==3&&retention.CompleteReplays==3&&retention.FavoriteAdventures==1&&retention.FavoriteBattles==1&&
                retention.MaxReplays==2&&retention.MaxAdventures==200,"retention counts complete battles without favorites or non-complete levels");
        }
        finally{world.Close();}

        var cold=new RecordStore(folder,Console.WriteLine);
        var book=cold.Resolve(Player,"r1").Book;
        Require(book.Head==14&&book.Facts.Count==14&&book.Checkpoints.Count==1&&book.Decisions.Count==1&&book.Observations.Count==9&&
            book.Performances.Count==2&&book.Corrupt.Count==0,"rewritten record reloads with facts, checkpoints, decisions and performances");
        Require(book.Decisions.ContainsKey(3)&&book.WithDecision(book.Checkpoints[3]).Simulation?["private"]?.Value<int>()==1,
            "rewritten record preserves the private decision");
        Require(ContributionStatistics.Query(book,book.Head,new ContributionRange("b-old"),ContributionGroup.Player).Team.HealthLost==5,
            "contribution facts of the trimmed battle remain queryable");
        var favoriteBook=cold.Resolve(Player,"r3").Book;
        Require(favoriteBook.Performances.Count==1&&favoriteBook.Observations.Count==3,"favorite record was not rewritten");
        Require(!Directory.EnumerateDirectories(cold.RunsDirectory(Player)).Any(path=>Path.GetFileName(path).StartsWith(".")),
            "no temporary or backup directory is left behind");
    }

    private static void CheckInterruptedRetention(string folder)
    {
        var seed=new RecordStore(folder,Console.WriteLine);seed.BeginRecording();
        try
        {
            foreach(string id in new[]{"mid-run","resumed","closed"})
            {
                var book=seed.Open(Header(id,At(0)),true);
                Put(book,Fact(id,1,RecordEventKind.AdventureOpened,"","first","open",At(0)));
                Put(book,Fact(id,2,RecordEventKind.BattleOpened,"b","battle","open",At(1)));
                Put(book,Fact(id,3,RecordEventKind.BattleClosed,"b","battle","close",At(2)));
                Observe(book,Note(id,"b",RecordObservationKind.RecordingPolicy,"recording","detail",3,At(2),source:"Complete"));
                Observe(book,Note(id,"b",RecordObservationKind.BattlePresentation,"view","01",2,At(2)),Scene(2));
                book.Fence();seed.Seal(book,3);
                if(id!="mid-run")Put(book,Fact(id,4,RecordEventKind.AdventureClosed,"","first","close",At(3)));
                if(id=="resumed")Put(book,Fact(id,5,RecordEventKind.AdventureResumed,"","second","open",At(4)));
            }
        }
        finally{seed.Close();}
        var world=new RoundServices("records-interrupted",1,folder,Console.WriteLine);
        try
        {
            var records=Ok(world.Bind("Archive","History").GetService<IRecordApi>());
            var evidence=(IAdventureEvidenceApi)records;
            SetLimits(world,200,0);Ok(records.EnforceRetention());
            Require(!Ok(evidence.ReadRunSummary("closed")).Battles.Single().ReplayRetained,
                "the normal closure allows replay trimming");
            SetLimits(world,0,0);Ok(records.EnforceRetention());
            var retained=Ok(records.ListRecords());
            Require(!retained.Any(r=>r.AdventureId=="closed"),"finished adventure and seal are retired together");
            foreach(string id in new[]{"mid-run","resumed"})
            {
                var views=retained.Where(r=>r.AdventureId==id).ToArray();
                Require(views.Length==2&&views.Count(r=>r.Sealed)==1&&views.All(r=>Ok(evidence.ReadRunSummary(r.Id)).Battles.Single().ReplayRetained),
                    "interrupted "+id+" retains the original, its seal and its complete replay");
            }
        }
        finally{world.Close();}
    }

    // ---- C. MaxAdventures: prune old finished records only --------------
    private static void CheckAdventureRetention(string folder)
    {
        var seed=new RecordStore(folder,Console.WriteLine);seed.BeginRecording();
        try
        {
            SeedSimple(seed,"r-old",true,true,At(1));
            SeedSimple(seed,"r-fav",true,true,At(2));
            SeedSimple(seed,"r-active",true,false,At(3));
            SeedSimple(seed,"r-interrupted",false,false,At(4));
            SeedSimple(seed,"r-closed",true,false,At(5));
            SeedSimple(seed,"r-new",true,true,At(6));
            SeedSimple(seed,"r-pending",true,false,At(0));
        }
        finally{seed.Close();}
        Touch(seed,"r-old",At(1));Touch(seed,"r-fav",At(2));Touch(seed,"r-active",At(3));
        Touch(seed,"r-interrupted",At(4));Touch(seed,"r-closed",At(5));Touch(seed,"r-new",At(6));Touch(seed,"r-pending",At(0));

        string sample=Path.Combine(folder,"Simulation","Samples","sample.txt");
        string export=Path.Combine(folder,"Exports","keep.txt");
        string workshop=Path.Combine(folder,"Exports","Workshop","keep.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(sample)!);File.WriteAllText(sample,"sample-original");
        Directory.CreateDirectory(Path.GetDirectoryName(export)!);File.WriteAllText(export,"export-original");
        Directory.CreateDirectory(Path.GetDirectoryName(workshop)!);File.WriteAllText(workshop,"workshop-original");

        var world=new RoundServices("records-history-adventures",1,folder,Console.WriteLine);
        try
        {
            var session=world.Bind("Archive","History");
            var records=Ok(session.GetService<IRecordApi>());
            SetLimits(world,2,20);
            var serviceStore=ServiceStore(world);
            var activeBook=OpenInService(world,"r-active");
            var pendingBook=OpenInService(world,"r-pending");
            SetActive(world,activeBook);
            pendingBook.PersistWrites=false;
            Put(pendingBook,Fact("r-pending",3,RecordEventKind.AdventureResumed,"","adventure/resume","open",At(0)));
            Require(pendingBook.HasPendingWrites&&pendingBook.Head==3,"pending fixture stays unpersisted");

            Ok(records.SetRecordFavorite("r-fav",true));
            var rows=Ok(records.ListRecords());
            var oldSeal=rows.Single(row=>row.Sealed&&row.AdventureId=="r-old").Id;
            var favoriteSeal=rows.Single(row=>row.Sealed&&row.AdventureId=="r-fav").Id;
            Require(Ok(records.ListRecords()).Any(row=>row.AdventureId=="r-active"&&!row.Sealed&&row.UpdatedUtc==At(3))&&
                Ok(records.ListRecords()).Any(row=>row.AdventureId=="r-pending"&&!row.Sealed&&row.UpdatedUtc==At(0)),
                "loaded and pending records report their in-memory update time");

            Ok(records.EnforceRetention());

            Require(!Directory.Exists(serviceStore.RecordDirectory(Player,"r-old"))&&!File.Exists(serviceStore.SealedPath(Player,oldSeal)),
                "oldest finished non-favorite adventure and its sealed view are removed");
            Require(Directory.Exists(serviceStore.RecordDirectory(Player,"r-fav"))&&File.Exists(serviceStore.SealedPath(Player,favoriteSeal)),
                "favorite adventure and its sealed view are kept");
            Require(Directory.Exists(serviceStore.RecordDirectory(Player,"r-active"))&&Directory.Exists(serviceStore.RecordDirectory(Player,"r-interrupted"))&&
                Directory.Exists(serviceStore.RecordDirectory(Player,"r-closed"))&&Directory.Exists(serviceStore.RecordDirectory(Player,"r-new"))&&
                Directory.Exists(serviceStore.RecordDirectory(Player,"r-pending")),
                "active, interrupted, closed and pending adventures are kept");
            var remaining=Ok(records.ListRecords());
            Require(remaining.All(row=>row.Readable)&&remaining.All(row=>row.AdventureId!="r-old")&&
                remaining.Count(row=>!row.Sealed)==6,"only the oldest finished adventure was pruned");
            Require(File.ReadAllText(sample)=="sample-original"&&File.ReadAllText(export)=="export-original"&&File.ReadAllText(workshop)=="workshop-original",
                "samples and exports are untouched by retention");

            var retention=Ok(records.ReadRetention());
            Require(retention.Adventures==6&&retention.FavoriteAdventures==1&&retention.FavoriteBattles==0&&retention.CompleteReplays==0&&
                retention.MaxAdventures==2&&retention.MaxReplays==20,"adventure retention counts canonical readable records only");

            var refusal=records.DeleteRecord("r-active");
            Require(!refusal.IsSuccess&&refusal.Error.Code==CoreErrorCode.Conflict,"an active record cannot be deleted explicitly");
            SetActive(world,null);
            Require(records.DeleteRecord("r-active").IsSuccess,"an inactive unsealed record can be deleted explicitly");
            Require(!Directory.Exists(serviceStore.RecordDirectory(Player,"r-active")),"explicit delete removes the run directory");
            Require(Ok(records.ListRecords()).All(row=>row.Readable),"no damaged row remains after deletion");
            GC.KeepAlive(activeBook);GC.KeepAlive(pendingBook);
        }
        finally{world.Close();}
    }

    // ---- B/C. favorites and explicit deletion ---------------------------
    private static void CheckFavoritesAndDelete(string folder)
    {
        string viaSealFirst,viaSealSecond;
        var seed=new RecordStore(folder,Console.WriteLine);seed.BeginRecording();
        try
        {
            SeedSimple(seed,"del-fav",true,true,At(1));
            SeedSimple(seed,"del-battlefav",true,true,At(1));
            SeedSimple(seed,"del-sealedfav",true,true,At(1));
            SeedSimple(seed,"del-plain",true,true,At(1));
            SeedSimple(seed,"del-active",true,false,At(1));
            SeedSimple(seed,"del-interrupted",false,false,At(1));
            var via=seed.Open(Header("del-via-seal",At(1)),true);
            Put(via,Fact("del-via-seal",1,RecordEventKind.AdventureOpened,"","adventure/open","open",At(1)));
            Put(via,Fact("del-via-seal",2,RecordEventKind.BattleOpened,"b1","battle/b1","open",At(1)));
            via.Fence();viaSealFirst=seed.Seal(via,2).Id;
            Put(via,Fact("del-via-seal",3,RecordEventKind.BattleClosed,"b1","battle/b1","close",At(1)));
            Put(via,Fact("del-via-seal",4,RecordEventKind.AdventureClosed,"","adventure/close","close",At(1)));
            via.Fence();viaSealSecond=seed.Seal(via,4).Id;
        }
        finally{seed.Close();}

        string sample=Path.Combine(folder,"Simulation","Samples","sample.txt");
        string export=Path.Combine(folder,"Exports","keep.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(sample)!);File.WriteAllText(sample,"sample-original");
        Directory.CreateDirectory(Path.GetDirectoryName(export)!);File.WriteAllText(export,"export-original");

        var world=new RoundServices("records-history-delete",1,folder,Console.WriteLine);
        try
        {
            var session=world.Bind("Archive","History");
            var records=Ok(session.GetService<IRecordApi>());
            var evidence=(IAdventureEvidenceApi)records;
            var serviceStore=ServiceStore(world);
            var rows=Ok(records.ListRecords());
            string SealOf(string adventure)=>rows.Single(row=>row.Sealed&&row.AdventureId==adventure).Id;
            string sealedFavoriteSeal=SealOf("del-sealedfav");
            string plainSeal=SealOf("del-plain");

            Require(rows.Single(row=>!row.Sealed&&row.AdventureId=="del-via-seal").Readable,"seeded records are readable");
            Ok(records.SetRecordFavorite("del-fav",true));
            Ok(records.SetBattleFavorite("del-battlefav","b1",true));
            Ok(records.SetRecordFavorite(sealedFavoriteSeal,true));
            var bad=records.SetBattleFavorite("del-plain","missing",true);
            Require(!bad.IsSuccess&&bad.Error.Code==CoreErrorCode.SourceUnavailable,"favorite rejects an unknown battle");
            Require(records.SetRecordFavorite("missing-record",true).Error.Code==CoreErrorCode.SourceUnavailable,"favorite rejects a missing record");
            Require(records.SetRecordFavorite("",true).Error.Code==CoreErrorCode.InvalidInput,"favorite rejects an empty id");

            var listed=Ok(records.ListRecords());
            Require(listed.Single(row=>!row.Sealed&&row.AdventureId=="del-fav") is{Favorite:true,HasFavorites:true}&&
                listed.Single(row=>!row.Sealed&&row.AdventureId=="del-battlefav") is{Favorite:false,HasFavorites:true}&&
                listed.Single(row=>row.Sealed&&row.AdventureId=="del-sealedfav") is{Favorite:true,HasFavorites:true}&&
                listed.Single(row=>!row.Sealed&&row.AdventureId=="del-sealedfav") is{Favorite:false,HasFavorites:false}&&
                listed.Single(row=>!row.Sealed&&row.AdventureId=="del-plain") is{Favorite:false,HasFavorites:false},
                "list enrichment distinguishes record and battle favorites");
            Require(Ok(evidence.ReadRunSummary("del-fav")).Favorite&&!Ok(evidence.ReadRunSummary("del-battlefav")).Favorite&&
                Ok(evidence.ReadRunSummary("del-battlefav")).HasFavorites,"run summaries carry favorite flags");

            var counts=Ok(records.ReadRetention());
            Require(counts.Adventures==7&&counts.FavoriteAdventures==2&&counts.FavoriteBattles==1,
                "retention counts fold sealed-view favorites into their canonical adventure");
            Ok(records.SetBattleFavorite("del-plain","b1",true));
            Require(Ok(records.ReadRetention()).FavoriteBattles==2&&Ok(records.ListRecords()).Single(row=>!row.Sealed&&row.AdventureId=="del-plain").HasFavorites,
                "battle favorite can be added");
            Ok(records.SetBattleFavorite("del-plain","b1",false));
            Require(Ok(records.ReadRetention()).FavoriteBattles==1&&!Ok(records.ListRecords()).Single(row=>!row.Sealed&&row.AdventureId=="del-plain").HasFavorites,
                "battle favorite can be cleared");

            var refused=records.DeleteRecord("del-fav");
            Require(!refused.IsSuccess&&refused.Error.Code==CoreErrorCode.Conflict&&refused.Error.Message==DeleteMessage,
                "record favorite protects explicit delete by default with a confirmation reason");
            Require(DeleteConflict(records,"del-battlefav"),"battle favorite protects explicit delete by default");
            Require(DeleteConflict(records,"del-sealedfav"),"sealed-view favorite protects its canonical adventure by default");
            Require(Directory.Exists(serviceStore.RecordDirectory(Player,"del-fav"))&&File.Exists(serviceStore.SealedPath(Player,SealOf("del-fav"))),
                "refused delete leaves files untouched");

            Require(records.DeleteRecord("del-plain").IsSuccess,"an unmarked record deletes without confirmation");
            Require(!Directory.Exists(serviceStore.RecordDirectory(Player,"del-plain"))&&!File.Exists(serviceStore.SealedPath(Player,plainSeal)),
                "delete removes run directory and sealed view");
            Require(records.DeleteRecord(viaSealFirst).IsSuccess,"deleting by a sealed view removes the whole adventure");
            Require(!Directory.Exists(serviceStore.RecordDirectory(Player,"del-via-seal"))&&!File.Exists(serviceStore.SealedPath(Player,viaSealFirst))&&
                !File.Exists(serviceStore.SealedPath(Player,viaSealSecond)),"all sealed views of that adventure are removed");
            Require(Ok(records.ListRecords()).All(row=>row.AdventureId!="del-via-seal"&&row.AdventureId!="del-plain"),
                "deleted records disappear from the list without damaged rows");

            Require(records.DeleteRecord("del-fav",deleteFavorites:true).IsSuccess,"explicit favorite deletion is allowed when confirmed");
            Require(Ok(records.ReadRetention()).FavoriteAdventures==1&&Ok(records.ReadRetention()).FavoriteBattles==1,
                "deleting a favorite adventure cleans its favorite marks");
            Require(records.DeleteRecord("del-battlefav",deleteFavorites:true).IsSuccess,"confirmed battle-favorite deletion is allowed");
            Require(Ok(records.ReadRetention()).FavoriteBattles==0,"deleting the battle-favorite record cleans the battle mark");
            Require(records.DeleteRecord("del-sealedfav",deleteFavorites:true).IsSuccess,"confirmed sealed-favorite deletion is allowed");
            Require(Ok(records.ReadRetention()).FavoriteAdventures==0,"deleting the sealed-favorite adventure cleans the mark");

            var activeBook=OpenInService(world,"del-active");SetActive(world,activeBook);
            Require(DeleteConflict(records,"del-active")&&DeleteConflict(records,"del-active",deleteFavorites:true),
                "an active record cannot be deleted even with confirmation");
            SetActive(world,null);
            Require(records.DeleteRecord("del-active").IsSuccess,"an inactive unsealed record can be deleted explicitly");
            Require(records.DeleteRecord("del-interrupted").IsSuccess,"an inactive interrupted record can be deleted explicitly");
            Require(DeleteConflict(records,"missing-record",expectCode:CoreErrorCode.SourceUnavailable),"deleting a missing record reports unavailable");
            Require(DeleteConflict(records,"",expectCode:CoreErrorCode.InvalidInput),"deleting an empty id is invalid");
            Require(Ok(records.ListRecords()).Count==0,"every deleted record disappears from the list");
            var gone=evidence.ReadRunSummary("del-plain");
            Require(!gone.IsSuccess&&gone.Error.Code==CoreErrorCode.SourceUnavailable,"deleted records no longer resolve");
            Require(File.ReadAllText(sample)=="sample-original"&&File.ReadAllText(export)=="export-original",
                "explicit deletion never touches samples or exports");
            Require(Ok(records.ReadRetention()).Adventures==0&&Ok(records.ReadRetention()).FavoriteAdventures==0&&
                Ok(records.ReadRetention()).FavoriteBattles==0,"final retention counts are empty");
            GC.KeepAlive(activeBook);
        }
        finally{world.Close();}
    }

    // ---- helpers --------------------------------------------------------
    private static string DeleteMessage=>"该记录包含收藏内容；默认保留收藏，请先取消收藏，或明确选择一并删除。";

    private static bool DeleteConflict(IRecordApi records,string id,bool deleteFavorites=false,CoreErrorCode? expectCode=null)
    {
        var result=records.DeleteRecord(id,deleteFavorites);
        if(result.IsSuccess)return false;
        if(expectCode.HasValue)return result.Error.Code==expectCode.Value;
        return result.Error.Code==CoreErrorCode.Conflict;
    }

    private static RecordStore ServiceStore(RoundServices world)=> (RecordStore)typeof(AdventureRecordService)
        .GetField("store",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(world.Records)!;

    private static RecordBook OpenInService(RoundServices world,string adventure)=>ServiceStore(world).Open(Header(adventure,At(0)),false);

    private static void SetActive(RoundServices world,RecordBook? book)=>typeof(AdventureRecordService)
        .GetField("active",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(world.Records,book);

    private static void SetLimits(RoundServices world,int adventures,int replays)
    {
        var type=typeof(AdventureRecordService);
        type.GetField("retentionMaxAdventures",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(world.Records,adventures);
        type.GetField("retentionMaxReplays",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(world.Records,replays);
    }

    private static T Ok<T>(Result<T> result)=>Checks.Take(result);
    private static void Require(bool pass,string detail)=>Checks.Check(pass,"Records/history "+detail);
    private static void Throws<T>(Action action,string detail) where T:Exception
    {
        try{action();}
        catch(T){return;}
        throw new InvalidOperationException("Records/history expected "+typeof(T).Name+" for "+detail);
    }
}
