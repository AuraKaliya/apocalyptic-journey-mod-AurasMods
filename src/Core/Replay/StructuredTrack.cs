using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Records;
using Aura.Core.Content.Catalog;
using Aura.Core.Presentation.Media;
using Aura.Core.Records;
using Aura.Core.Replay.LegacyV17.Contract;
using Aura.Core.Replay.LegacyV17.Native;

namespace Aura.Core.Replay;

// Immutable per-open index. Cues can finish after their action, so index their original time and fact, not the flush time.
internal sealed class StructuredTrack
{
    internal sealed class Take
    {
        internal readonly string Build;
        internal readonly ReplayPresentationCapsuleV17 Catalog;
        internal readonly (RecordObservation Row,SceneCommit Data)[] Layouts;
        internal readonly (RecordObservation Row,NoteFrame Note)[] Notes;
        internal readonly (RecordObservation Row,PickupFrame Item)[] Pickups;
        internal readonly ReplayJournalEventV17[] Cues;
        internal readonly AimPoint[] Aim;
        internal readonly Dictionary<string,PublishedSprite[]> Art=new(StringComparer.OrdinalIgnoreCase);
        internal Take((RecordObservation Row,SceneCommit Data)[] rows)
        {
            var last=rows.Last(x=>x.Data.Catalog!=null).Data;
            Catalog=last.Catalog!;Build=last.Build;
            foreach(var item in rows)
                if(item.Data.Art!=null)foreach(var entry in item.Data.Art)Art[entry.Key]=entry.Value;
            Layouts=rows.Where(r=>r.Data.State!=null&&r.Data.Layout!=null).ToArray();
            Pickups=rows.Where(r=>r.Data.Pickup!=null).Select(r=>(r.Row,r.Data.Pickup!)).ToArray();
            Notes=rows.Where(r=>r.Data.Notation!=null).Select(r=>(r.Row,r.Data.Notation!)).ToArray();
            Aim=rows.SelectMany(r=>r.Data.Aim??Array.Empty<AimPoint>()).OrderBy(x=>x.Time).ThenBy(x=>x.Sequence).ToArray();
            Cues=rows.SelectMany(r=>r.Data.Cues).Where(c=>c.Presentation!=null&&c.TimeTicks>=0)
                .OrderBy(c=>c.TimeTicks).ThenBy(c=>c.Sequence).ToArray();
        }
        internal int At(ReplaySegment span,long sequence,long time)
        {
            int lo=0,hi=Layouts.Length;
            while(lo<hi)
            {
                int mid=lo+(hi-lo)/2;
                if(Layouts[mid].Row.PresentationMilliseconds<=time)lo=mid+1;else hi=mid;
            }
            for(int i=lo-1;i>=0;i--)
            {
                var row=Layouts[i].Row;
                if(row.AfterSequence<span.FirstSequence)return -1;
                if(row.AfterSequence<=sequence)return i;
            }
            return -1;
        }
    }
    private readonly Dictionary<string,Take[]> battles=new(StringComparer.Ordinal);
    internal readonly MediaService? Media;
    internal readonly ContentCatalog? Content;
    internal readonly ScopeRef Runtime;
    internal StructuredTrack(IEnumerable<(RecordObservation Row,SceneCommit Data)> observations,MediaService? media,ScopeRef runtime,ContentCatalog? content=null)
    {
        Media=media;Runtime=runtime;Content=content;
        foreach(var battle in observations.GroupBy(x=>x.Row.BattleId,StringComparer.Ordinal))
        {
            battles[battle.Key]=battle.Where(x=>x.Data.Version==1).GroupBy(x=>x.Row.OperationId,StringComparer.Ordinal)
                .Where(g=>g.Any(x=>x.Data.Catalog!=null)).Select(g=>new Take(g.OrderBy(x=>x.Row.PresentationMilliseconds)
                    .ThenBy(x=>x.Row.StepId,StringComparer.Ordinal).ToArray())).ToArray();
        }
    }
    internal bool Has(string battle)=>battles.ContainsKey(battle);
    internal (Take Take,int Index) Select(ReplaySegment span,long sequence,long time)
    {
        Take? found=null;
        int index=-1;
        foreach(var take in battles[span.BattleId])
        {
            int at=take.At(span,sequence,time);
            if(at>=0&&(found==null||take.Layouts[at].Row.PresentationMilliseconds>=found.Layouts[index].Row.PresentationMilliseconds))
            {found=take;index=at;}
        }
        if(found==null)throw new InvalidDataException("该时点尚无本视角的完整战场布局。");
        V17NativeResources.CheckBuild(found.Build);
        var scene=found.Catalog.Scene;
        if(scene.ReferenceWidth is <1 or >32768||scene.ReferenceHeight is <1 or >32768)
            throw new InvalidDataException("缺少有效的战场画布尺寸。");
        var layout=found.Layouts[index].Data;
        foreach(var entity in layout.State!.Entities)
            if(!layout.Layout!.EntityBindings.Any(x=>x.EntityId==entity.EntityId&&x.SpawnGeneration==entity.SpawnGeneration&&x.HasMeasuredLayout))
                throw new InvalidDataException("缺少角色布局 "+entity.EntityId);
        return (found,index);
    }
    internal IEnumerable<string> Coverage(ReplaySegment span,long first,long last,long start,long end)
    {
        var gaps=new HashSet<string>(StringComparer.Ordinal);
        void Check(long at,long time)
        {
            try{Select(span,at,time);}
            catch(Exception e){gaps.Add(e.GetBaseException().Message);}
        }
        Check(first,start);Check(last,end);
        foreach(var take in battles[span.BattleId])
            foreach(var row in take.Layouts)
                if(row.Row.AfterSequence>=first&&row.Row.AfterSequence<=last&&row.Row.PresentationMilliseconds>=start&&row.Row.PresentationMilliseconds<=end)
                    Check(row.Row.AfterSequence,row.Row.PresentationMilliseconds);
        return gaps;
    }
}
