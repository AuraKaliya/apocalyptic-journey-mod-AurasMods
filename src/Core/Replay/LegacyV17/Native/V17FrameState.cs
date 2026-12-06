using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Replay.LegacyV17.Contract;

namespace Aura.Core.Replay.LegacyV17.Native;

// The inspector, exporter and its preflight all advance the same signed event prefix.
// A birth message can supply geometry at its own instant, never a later state or effect.
internal sealed class V17FrameState
{
    private readonly V17Timeline source;
    private readonly ReplayStateReducerV17 truth=new(false);
    private readonly HashSet<long> waits;
    private readonly Dictionary<(string Id,int Birth),ReplayEntityPresentationBindingV17> bindings=new();
    private readonly Dictionary<((long Playback,long Original) At,string Id,int Birth),int> firstBirths=new();
    private (long Playback,long Original)? attempted;
    private bool allBound;
    private V17VisibleCommits? commits;
    internal ReplayVisibleStateV17 Current { get; private set; }=null!;
    internal int Cursor { get; private set; }

    internal V17FrameState(V17Timeline source)
    {
        this.source=source;
        waits=new HashSet<long>();
        for(int i=0;i<source.Events.Length;i++)
        {
            var item=source.Events[i];
            if(item.EventType==ReplayEventTypesV17.VisualStateCommitted)
            {
                long sequence=item.Presentation!.TruthEventSequence;
                if(sequence>=item.Sequence)throw new InvalidOperationException("可见提交早于对应的原状态记录。");
                waits.Add(sequence);
            }
            else if(item.EventType==ReplayEventTypesV17.EntityPresented&&item.Presentation?.EntityBinding is {} birth)
                firstBirths.TryAdd((source.Instant(i),birth.EntityId,birth.SpawnGeneration),i);
        }
        Reset();
    }

    internal void Reset()
    {
        Cursor=0;bindings.Clear();commits=null;attempted=null;allBound=false;
        Current=source.Document.InitialState;truth.Reset(Current);
    }

    internal void Advance(int stop,Action<ReplayJournalEventV17,ReplayVisibleStateV17,bool>? apply=null,
        Action<ReplayEntityPresentationBindingV17,ReplayVisibleStateV17>? showBirth=null)
    {
        if(stop<Cursor)Reset();
        while(Cursor<stop)
        {
            var item=source.Events[Cursor++];
            if(item.EventType is ReplayEventTypesV17.EntityPresented or ReplayEventTypesV17.EntityPresentationChanged &&
                item.Presentation?.EntityBinding is ReplayEntityPresentationBindingV17 binding)
            {
                var key=(binding.EntityId,binding.SpawnGeneration);
                // Do not recreate a combatant or restart its animation when we reach the same observed birth.
                if(bindings.TryGetValue(key,out var shown)&&ReferenceEquals(shown,binding))continue;
                bindings[key]=binding;
            }
            bool changed=Apply(item);
            if(changed){attempted=null;allBound=false;}
            // A native animation or damage number may precede EntityPresented in
            // its own tick. Bind before dispatch, without dispatching the later event.
            if(showBirth!=null&&item.Presentation!=null)ResolveBindings(showBirth,false);
            apply?.Invoke(item,Current,changed);
        }
    }

    // A legal V17 bootstrap or spawn may put EntityPresented after the visible unit
    // in the same tick. Only accept its first measured binding for this exact body.
    internal void RequireBindings(Action<ReplayEntityPresentationBindingV17,ReplayVisibleStateV17>? show=null)
        =>ResolveBindings(show,true);

    private void ResolveBindings(Action<ReplayEntityPresentationBindingV17,ReplayVisibleStateV17>? show,bool required)
    {
        if(allBound)return;
        var instant=Cursor>0?source.Instant(Cursor-1):((long Playback,long Original)?)null;
        if(!required&&attempted==instant)return;
        attempted=instant;
        bool complete=true;
        foreach(var body in Current.Entities)
        {
            var key=(body.EntityId,body.SpawnGeneration);
            if(!body.IsPresent||bindings.ContainsKey(key))continue;
            if(instant.HasValue&&firstBirths.TryGetValue((instant.Value,key.EntityId,key.SpawnGeneration),out int i)&&i>=Cursor&&
                source.Events[i].Presentation?.EntityBinding is {} birth&&birth.HasMeasuredLayout&&birth.DescriptorId==body.DescriptorId)
            {
                bindings.Add(key,birth);
                show?.Invoke(birth,Current);
                continue;
            }
            if(required)throw new InvalidOperationException("该原时点缺少在场单位的实际出生与画面位置。");
            complete=false;
        }
        allBound=complete;
    }

    internal ReplayPresentationCheckpointV17 Checkpoint(long ticks)=>new()
    {
        TimeTicks=ticks,EntityBindings=Current.Entities.Where(e=>e.IsPresent).Select(e=>bindings[(e.EntityId,e.SpawnGeneration)]).ToList()
    };

    private bool Apply(ReplayJournalEventV17 item)
    {
        if(item.Lane==ReplayJournalLanesV17.Truth)
        {
            bool wait=waits.Contains(item.Sequence);
            if(wait&&commits==null)commits=new V17VisibleCommits(Current);
            truth.Apply(item,false);
            if(item.EventType is ReplayEventTypesV17.EntitySpawned or ReplayEventTypesV17.EntityDespawned or ReplayEventTypesV17.StateDeltaApplied)
            {
                var after=truth.Current;
                if(commits!=null)
                {
                    if(!commits.Observe(after,item.Sequence,wait))return false;
                    Current=commits.State();
                }
                else Current=after;
                return true;
            }
        }
        else if(item.EventType==ReplayEventTypesV17.VisualStateCommitted&&commits!=null&&item.Presentation!=null)
        {
            bool changed=commits.Commit(item.Presentation.TruthEventSequence);
            if(!commits.Waiting){Current=truth.Current;commits=null;}
            else if(changed)Current=commits.State();
            return changed;
        }
        return false;
    }
}
