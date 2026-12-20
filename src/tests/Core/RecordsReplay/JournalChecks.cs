using System;
using System.IO;
using System.Linq;
using System.Threading;
using Aura.Core.Api.Records;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Records;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using System.Collections.Generic;
using Aura.Core.Replay.Contract;
using Aura.Core.Replay;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Services.Tests;

internal static partial class RecordsReplayChecks
{
    private static void CheckJournal(string folder)
    {
        CheckPublishedSprites(folder);
        CheckStructuredState();
        Require(RecordPerformance.Active==null,"performance collector is dormant by default");
        var metrics=new RecordPerformance();
        metrics.Frame(null);metrics.Count("guiComponents");metrics.Frame(null);
        string summary="";
        metrics.Finish(line=>summary=line,Battle,null);
        Require(RecordPerformance.Active==null&&summary.Contains("p95Ms=")&&summary.Contains("p99Ms=")&&summary.Contains("guiComponents=1/"),
            "one development summary releases the host-thread collector");
        CheckLiveContributions(Path.Combine(folder,"totals"));
        CheckWriteFailure(Path.Combine(folder,"fail"));
        using(var release=new ManualResetEventSlim(false))
        using(var started=new ManualResetEventSlim(false))
        {
            int last=0,failures=0;
            using var queue=new OrderedBatchQueue<int>(4,2,50,items=>
            {
                started.Set();release.Wait(3000);
                foreach(int item in items)if(item!=++last)throw new InvalidDataException();
            },(_,_)=>Interlocked.Increment(ref failures));
            for(int i=1;i<=4;i++)Require(queue.TrySubmit(i,out var n)&&n==i,"FIFO submit");
            Require(started.Wait(2000)&&!queue.TrySubmit(5,out _)&&queue.Completed==0,"bounded queue includes in-flight work");
            release.Set();
            Require(queue.WaitFor(4,3000)&&queue.Backlog==0&&failures==0&&last==4,"FIFO fence");
        }
        var initial=new RecordStore(folder,Console.WriteLine).Open(Header(Adventure),true);
        initial.Put(new ArchivedFact{Fact=Fact(1,RecordEventKind.BattleOpened,"open"),Audience=new[]{Player}});
        var store=new RecordStore(folder,Console.WriteLine);
        store.BeginRecording();
        string before,after;
        const RecordObservationKind kind=RecordObservationKind.BattlePresentation;
        var row=new RecordObservation{Kind=kind,Player=Player,BattleId=Battle,AdventureId=Adventure,AfterSequence=2,
            OperationId="view",StepId="01",ObservedUtc=RecordJson.Stamp(),PresentationMilliseconds=200,
            Id=RecordJson.Key(Player,Battle,"view","01",kind.ToString())};
        try
        {
            var book=store.Open(Header(Adventure),false);
            bool Submit(long n)=>book.Put(new ArchivedFact{Fact=Fact(n,RecordEventKind.RoundOpened,"start","round-"+n),Audience=new[]{Player}});
            Require(Submit(2)&&!book.Put(book.Facts[2]),"journal fact deduplication");
            book.PutCheckpoint(new ArchivedCheckpoint{Adventure=Adventure,Perspective=Player,Battle=Battle,Sequence=2,Units=new[]{Enemy(10,2)}});
            before=store.Seal(book,2).Id;
            book.PutDecision(new ArchivedCheckpoint{Adventure=Adventure,Perspective=Player,Battle=Battle,Sequence=2,Simulation=new JObject{["private"]=1}});
            book.PutObservation(row,new SceneCommit{Build="fixture",Catalog=new ReplayPresentationCapsule(),
                Layout=new ReplayPresentationCheckpoint{EventSequence=2},State=new ReplayVisibleState{PerspectivePlayerId=Player},
                Cues=new[]{new ReplayJournalEvent{EventType=ReplayEventTypes.DamageTextPresented,
                    Presentation=new ReplayPresentationMessage{DisplayText="7",TruthEventSequence=2}}}});
            after=store.Seal(book,2).Id;
            Require(book.Persisted(book.Submitted)&&before!=after,"seal observes durable local evidence");
            for(int i=3;i<=202;i++)Submit(i);
        }
        finally{store.Close();}
        var cold=new RecordStore(folder,Console.WriteLine);
        var early=cold.Resolve(Player,before).Book;var late=cold.Resolve(Player,after).Book;
        Require(early.Performances.Count==0&&early.Decisions.Count==0&&early.Head==2,"sealed view excludes later private data at same sequence");
        Require(late.Performances[row.Id].Cues.Single().Presentation?.DisplayText=="7"&&
            late.Performances[row.Id].State?.PerspectivePlayerId==Player&&late.WithDecision(late.Checkpoints[2]).Simulation?["private"]?.Value<int>()==1,
            "reopen private state, cue and decision");
        Require(cold.Resolve(Player,Adventure).Book.Facts.Count==202&&cold.List(Player).Single(x=>!x.Sealed).LastSequence==202,
            "synchronous prefix plus batched tail after shutdown");
        var files=Directory.GetFiles(Path.Combine(folder,"Records"),"*.r1",SearchOption.AllDirectories).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        Require(files.Length>=3&&files.Length<40&&Directory.GetFiles(Path.Combine(folder,"Records"),"*.png",SearchOption.AllDirectories).Length==0,"batched storage without captured images");
        var damaged=files.Last();
        using(var stream=File.OpenWrite(damaged))stream.SetLength(57);
        var reopened=new RecordStore(folder,Console.WriteLine).Resolve(Player,Adventure).Book;
        Require(reopened.Facts.Count>=2&&reopened.Facts.Count<202&&reopened.Corrupt.Any(g=>g.Kind==RecordGapKind.Storage)&&
            reopened.Performances.ContainsKey(row.Id)&&new FileInfo(damaged).Length==57,"damaged tail is retained and preceding batches survive");
        Console.WriteLine("R1 journal: 201 facts plus private state, decisions and checkpoints, "+files.Length+" batches");
    }
    private static void CheckLiveContributions(string folder)
    {
        var records=new RecordStore(folder,Console.WriteLine).Open(Header(Adventure),true);
        void Put(RecordFact fact)=>records.Put(new ArchivedFact{Fact=fact,Audience=new[]{Player}});
        ContributionSummary Current()=>ContributionStatistics.Query(records,records.Head,new ContributionRange(Battle),ContributionGroup.Player);
        Put(Fact(1,RecordEventKind.BattleOpened,"start"));
        Put(Fact(2,RecordEventKind.RoundOpened,"start","r1"));
        Require(Current().Team.OutputDpt==0,"empty round is counted");
        var hit=Hit(3,"r1",Enemy(18,4),Enemy(12,0));hit.OwnerId=null;
        Put(hit);
        Require(Current().Team.OutputDpt==10&&Current().Unattributed.HealthLost==6,"incremental DPT");
        var owner=Fact(4,RecordEventKind.AttributionResolved,"owner","r1");
        owner.AttributionSourceSequence=3;owner.OwnerId=Ally;owner.ExecutorTeam=CombatTeam.Players;
        Put(owner);
        Require(Current().Rows.Single(x=>x.Id==Ally).HealthLost==6&&Current().Unattributed.HealthLost==0,"late ownership invalidates cached totals");
        Put(Fact(5,RecordEventKind.RoundOpened,"start","r2"));
        Require(Current().Team.OutputDpt==5&&Current().Team.Sequences.SequenceEqual(new[]{3L}),"incremental denominator");
    }
    private static void CheckStructuredState()
    {
        var scene=new SceneCommit{State=new ReplayVisibleState(),Catalog=new ReplayPresentationCapsule(),
            Layout=new ReplayPresentationCheckpoint(),UnitGenerations=new Dictionary<string,long>{{"enemy",1}}};
        scene.State.Entities.Add(new ReplayEntityState{EntityId="enemy",CurrentHp=18,MaxHp=18});
        scene.Catalog.Buffs.Add(new ReplayBuffDescriptor{DescriptorId="buff",Provenance=new ReplayContentProvenance{StableContentId="mark"}});
        var row=new RecordObservation{AfterSequence=2,PresentationMilliseconds=200,BattleId=Battle,Player=Player};
        scene.State.PerspectivePlayerId=Player;
        foreach(string who in new[]{Ally,Player})
        {
            scene.State.Cards.Add(new ReplayVisibleCardState{OwnerPlayerId=who,Zone="Hand",CardInstanceId=who+"-card"});
            scene.State.Resources.Add(new ReplayVisibleResourceState{OwnerPlayerId=who,ResourceId="Power"});
            scene.State.ZoneCounts.Add(new ReplayVisibleZoneCount{OwnerPlayerId=who,Zone="Draw",Count=1});
        }
        var take=new StructuredTrack.Take(new[]{(row,scene)});
        var span=new ReplaySegment(Battle,1,8,100,800);
        Require(take.At(span,1,200)<0&&take.At(span,2,199)<0&&take.At(span,2,200)==0,"layout requires both fact and time");
        var unit=Enemy(8,0);unit.Buffs=new[]{new RecordedBuff{Id="mark",Level=3}};
        var fact=Fact(5,RecordEventKind.ActionSettled,"end");
        var display=StructuredFrameRenderer.State(take,0,new ReplayFrame(500,"r",new[]{unit},fact));
        Require(display.Cards.Single().OwnerPlayerId==Player&&display.Resources.Single().OwnerPlayerId==Player&&
            display.ZoneCounts.Single().OwnerPlayerId==Player,"hand, power and pile counts are local-only even in a mixed snapshot");
        scene.State.PerspectivePlayerId=Ally;
        Throws<InvalidDataException>(()=>StructuredFrameRenderer.State(take,0,new ReplayFrame(500,"r",new[]{unit},fact)),
            "another seat is never a fallback perspective");
        scene.State.PerspectivePlayerId=Player;
        Require(display.Entities.Single().CurrentHp==8&&display.Entities.Single().Buffs.Single().Level==3&&scene.State.Entities[0].CurrentHp==18,
            "intermediate buffs and damage survive seeks without mutating the layout");
        Require(StructuredFrameRenderer.State(take,0,new ReplayFrame(500,"r",Array.Empty<RecordedUnit>(),fact)).Entities.Count==0,
            "an old layout cannot revive a retired unit");
        bool stale=false;
        try{StructuredFrameRenderer.State(take,0,new ReplayFrame(500,"r",new[]{Enemy(18,0,2)},fact));}catch(InvalidDataException){stale=true;}
        Require(stale,"a reused ID cannot consume a prior generation's layout");
    }
    private static void CheckWriteFailure(string folder)
    {
        var journal=new RecordJournal();
        var bad=new RecordBook(Path.Combine(folder,"bad"),Header("bad"),Console.WriteLine,journal);
        var good=new RecordBook(Path.Combine(folder,"good"),Header("good"),Console.WriteLine,journal);
        var file=Path.Combine(folder,"bad","journal",1L.ToString("D19")+"-"+1L.ToString("D19")+".r1");
        AtomicFileStore.Write(file,new byte[]{7});
        var state=new RecordJournal.StreamState(Path.Combine(folder,"bad"),Header("bad"),0,0,bad);
        try
        {
            for(int i=0;i<64;i++)journal.Submit(state,new JournalRow{Advertised=1},1);
            journal.Submit(state,new JournalRow{Advertised=2},2);
            good.Advertise(9);
            good.Fence();
            bool refused=false;
            try{journal.Fence(state);}catch(IOException){refused=true;}
            Require(refused&&state.DurableHead==0&&state.WriteFailed&&good.Persisted(good.Submitted),"failed stream cannot acknowledge, other stream continues");
        }
        finally{journal.Dispose();}
        Require(Directory.GetFiles(Path.Combine(folder,"bad","journal"),"*.r1").Length==1&&File.ReadAllBytes(file).SequenceEqual(new byte[]{7}),
            "later batch cannot overtake failed first write or replace original");
    }
    private static void CheckPublishedSprites(string folder)
    {
        string root=Path.Combine(folder,"Terrias");
        const string animation="ModResource/AnimationLib/WuNa/Idle",path=animation+"/Idle-01.png";
        string file=AtomicFileStore.Resolve(root,path);
        var bytes=new byte[]{1,2,3,4};
        AtomicFileStore.Write(file,bytes);
        var catalog=new ContentCatalog(folder,Console.WriteLine);
        catalog.AddPackage("Terrias",new Version(1,0),root,new Dictionary<string,PublishedFile>
            {[path]=new PublishedFile(file,"resource",bytes.Length,AtomicFileStore.Digest(bytes))});
        const string request="Mods/Terrias/"+animation;
        var asset=catalog.PublishedSprites(request).Single();
        var refId=new ResourceId(new ProviderId("Terrias"),"Pickup");
        var pickup=new PickupFrame{Resource=refId.ToString(),Version="1.0",Hash=asset.Digest};
        Require(pickup.Matches(new PublishedResourceRef(refId,new Version(1,0),asset.Digest))&&
            !pickup.Matches(new PublishedResourceRef(refId,new Version(2,0),asset.Digest))&&
            !pickup.Matches(new PublishedResourceRef(new ResourceId(refId.Provider,"Other"),new Version(1,0),asset.Digest)),
            "An identical image cannot substitute for the recorded pickup or its version.");
        Require(catalog.ReadPublishedSprite(request,asset).SequenceEqual(bytes)&&catalog.PublishedSprites(request+"/Idle-01").Count==1,
            "registered animation directory and card-style single sprite lookup");
        Require(catalog.PublishedSprites(request+"/../Idle").Count==0,"archive cannot grant a relative file path");
        AtomicFileStore.Write(file,new byte[]{4,3,2,1});
        bool denied=false;
        try{catalog.ReadPublishedSprite(request,asset);}catch(InvalidDataException){denied=true;}
        Require(denied,"same-size replacement with wrong digest rejected");
    }
}
