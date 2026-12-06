using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Records;
using Aura.Core.Records;
using Aura.Core.Replay.LegacyV17.Contract;

namespace Aura.Core.Replay.LegacyV17;

internal sealed class V17Timeline
{
    internal readonly ReplayDocumentV17 Document;
    internal readonly ReplayJournalEventV17[] Events;
    // A collapsed decision wait can make different source instants look simultaneous.
    // Retain the signed effective times separately, without modifying the V17 document.
    private readonly long[]? originalTicks;
    internal readonly string OriginalRoot;
    internal readonly RecordInfo Record;
    internal readonly ReplayTimeline Timeline;
    internal readonly IReadOnlyList<HistoricalReplayAsset> Assets;
    private readonly Dictionary<string,ReplayAssetV17> attachments;
    private readonly ReplayStateReducerV17 reducer=new(false);
    private readonly ReplayJournalEventV17[] truths;
    private readonly ReplayTruthCheckpointV17[] originalPoints;
    private readonly long[] truthAt;
    private readonly Dictionary<string,ReplayEntityDescriptorV17> names;
    private int nextTruth;
    private IReadOnlyList<RecordedUnit>? known;
    private long knownAt=-1;
    internal V17Timeline(ReplayDocumentV17 doc,string root)
    {
        OriginalRoot=root;
        var playback=new ReplayDecisionTimelineV17(doc);
        var original=doc;
        Document=doc=playback.Document;var h=doc.Header;
        attachments=doc.Assets.ToDictionary(a=>a.Sha256,StringComparer.OrdinalIgnoreCase);
        Assets=Array.AsReadOnly(doc.Assets.Select(a=>new HistoricalReplayAsset(a.Sha256,a.MediaType,a.Usage,a.ByteLength,a.Width,a.Height,a.Channels,a.SampleRate,a.SampleFrames)).ToArray());
        var ordered=Events=doc.TruthEvents.Concat(doc.PresentationEvents).OrderBy(At).ThenBy(e=>e.Sequence).ToArray();
        if(ordered.Length==0)throw new InvalidDataException("封存的 V17 文档没有任何已确认步骤。");
        if(playback.HasDecisionTiming)
        {
            var ticks=original.TruthEvents.Concat(original.PresentationEvents).ToDictionary(e=>e.Sequence,At);
            originalTicks=ordered.Select(e=>ticks[e.Sequence]).ToArray();
        }
        truths=doc.TruthEvents.OrderBy(e=>e.Sequence).ToArray();originalPoints=doc.TruthCheckpoints.OrderBy(p=>p.EventSequence).ToArray();
        names=doc.Presentation.Entities.ToDictionary(x=>x.DescriptorId,StringComparer.Ordinal);reducer.Reset(doc.InitialState);
        long end=playback.DurationTicks;
        bool tail=end>At(ordered[ordered.Length-1]);
        Record=new RecordInfo{Id="v17/"+root,AdventureId=h.AdventureId??"",Name=V17Original.Title(h),Perspective=h.PerspectivePlayerId,
            GameBuild=h.GameBuildProvenance??"",CoreVersion=h.RecorderBuild??"",RulesVersion="Replay Document v17",LastSequence=ordered.Length+(tail?1:0),Sealed=true,UpdatedUtc=h.EndedUtc??""};
        truthAt=new long[checked((int)Record.LastSequence)];var facts=new RecordFact[truthAt.Length];long prefix=0;
        for(int i=0;i<ordered.Length;i++)
        {
            if(i%256==0)V17ReadCancellation.Check();
            var ev=ordered[i];if(ev.Lane==ReplayJournalLanesV17.Truth)prefix=ev.Sequence;truthAt[i]=prefix;
            var t=ev.Transaction;
            facts[i]=new RecordFact{Sequence=i+1,PresentationMilliseconds=Millis(At(ev)),AdventureId=Record.AdventureId,BattleId=h.BattleSessionId,
                Kind=ev.EventType==ReplayEventTypesV17.RoundStarted?RecordEventKind.RoundOpened:RecordEventKind.HistoricalObservation,
                RoundId=ev.RoundSequence>0?"v17/"+ev.RoundSequence:null,HostRoundRevision=ev.RoundSequence,ActionId=ev.TransactionId,OperationId=ev.TransactionId,
                StepId=ev.EventId,Source=t?.SourceDescriptorId??ev.Presentation?.DescriptorId??"",Trigger=ev.EventType,ExecutorId=ev.ActorId,
                Detail="V17 "+ev.Lane+" #"+ev.Sequence+" "+ev.EventType+(t==null||t.Label.Length==0?"":" · "+t.Label)};
        }
        if(tail){truthAt[truthAt.Length-1]=prefix;facts[facts.Length-1]=new RecordFact{Sequence=facts.Length,PresentationMilliseconds=Millis(end),
            AdventureId=Record.AdventureId,BattleId=h.BattleSessionId,Kind=RecordEventKind.HistoricalObservation,Detail="原已观测演出的结束时点"};}
        var firstUnits=Units(1);
        var zero=new RecordCheckpoint(Record.Id,h.BattleSessionId,1,facts[0].PresentationMilliseconds,
            ReplayCanonicalJsonV17.StateHash(reducer.Current),firstUnits,null,Array.Empty<RecordGapKind>());
        var checkpoints=new Dictionary<long,RecordCheckpoint>{{1,zero}};
        var gaps=new List<RecordGap>();
        Timeline=new ReplayTimeline(Record,facts,checkpoints,new RecordCoverage(new long[]{1},gaps.AsReadOnly()),Units);
    }
    private static long At(ReplayJournalEventV17 e)=>e.Presentation==null?e.TimeTicks:ReplayPresentationTimingV17.EffectiveTimeTicks(e);
    internal (long Playback,long Original) Instant(int index)
    {
        long playback=At(Events[index]);
        return (playback,originalTicks?[index]??playback);
    }
    private static long Millis(long ticks)=>ticks/(ReplayProtocolV17.TimebaseTicksPerSecond/1000);
    private IReadOnlyList<RecordedUnit> Units(long cursor)
    {
        long head=truthAt[checked((int)cursor)-1];
        if(head==knownAt&&known!=null)return known;
        var cp=Last(originalPoints,p=>p.EventSequence,head);
        long start=cp?.EventSequence??0;
        if(head<reducer.LastTruthSequence||start>reducer.LastTruthSequence)
        {
            reducer.Reset(cp?.State??Document.InitialState,start);nextTruth=After(truths,e=>e.Sequence,start);
        }
        while(nextTruth<truths.Length&&truths[nextTruth].Sequence<=head)reducer.Apply(truths[nextTruth++],false);
        knownAt=head;
        var rows=reducer.Current.Entities.Where(v=>v.IsPresent).Select(v=>new RecordedUnit{Id=v.EntityId,Generation=v.SpawnGeneration,
            Name=names.TryGetValue(v.DescriptorId,out var d)?d.Name:v.DescriptorId,Team=v.Team==ReplayTeamsV17.Friendly?CombatTeam.Players:
                v.Team==ReplayTeamsV17.Enemy?CombatTeam.Enemies:CombatTeam.Unknown,Health=v.CurrentHp,MaximumHealth=v.MaxHp,Shield=v.Defense,Dead=!v.IsAlive,
            Buffs=Array.AsReadOnly(v.Buffs.Select(b=>new RecordedBuff{Id=b.DescriptorId,Level=b.Level}).ToArray())}).OrderBy(v=>v.Team).ThenBy(v=>v.Id,StringComparer.Ordinal);
        return known=Array.AsReadOnly(rows.ToArray());
    }
    private static int After<T>(T[] sorted,Func<T,long> sequence,long key)
    {int lo=0,hi=sorted.Length;while(lo<hi){int mid=lo+(hi-lo)/2;if(sequence(sorted[mid])<=key)lo=mid+1;else hi=mid;}return lo;}
    private static T? Last<T>(T[] sorted,Func<T,long> sequence,long key) where T:class
    {int after=After(sorted,sequence,key);return after==0?null:sorted[after-1];}
    internal byte[] ReadAsset(string digest)
    {
        if(!V17Package.Digest(digest)||!attachments.TryGetValue(digest,out var asset))throw new FileNotFoundException("本回放未引用该份原始附件。");
        return (byte[])asset.Payload.Clone();
    }
}
