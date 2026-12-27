using System;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Presentation.Media;

// Only witnessed writes on an already attached buff may start a refill.
// Polling reconciles the displayed count after either one-shot animation.
internal sealed class RoleLevelPlayback
{
    private readonly RoleBuffLevels levels;
    private object? instance;
    private int last;
    private double position, elapsed;
    private bool reachedZero, refill, awaitOpening;
    private enum Sequence { None, Opening, Refill }
    private Sequence sequence;

    internal RoleLevelPlayback(RoleBuffLevels levels,bool opening=false)
    {
        this.levels=levels;
        awaitOpening=opening&&levels.OpeningSamples>0;
    }
    private int Stops=>levels.Count*levels.SamplesPerLevel;
    internal int Steps=>Stops+levels.RefillSamples+levels.OpeningSamples;
    internal int Step {get;private set;}

    internal void Observe(object buff,int level)
    {
        if(!ReferenceEquals(buff,instance))return;
        if(level==0&&last>0)reachedZero=true;
        if(reachedZero&&level>0){refill=true;reachedZero=false;}
        last=level;
    }

    // The caller supplies game-speed-adjusted elapsed time. Opening is armed
    // once by Fight_Start, even if the first visible frame precedes the grant.
    internal void Tick(object? buff,int level,bool revive,double delta,double secondsPerLevel)
    {
        int target=buff==null?0:Math.Clamp(level,0,levels.Count)*levels.SamplesPerLevel;
        bool bind=revive||!ReferenceEquals(instance,buff);
        if(bind)
        {
            instance=buff;
            reachedZero=refill=false;
            sequence=Sequence.None;
            position=target;
            if(revive)awaitOpening=false;
        }
        last=level;
        if(target==0)
        {
            sequence=Sequence.None;
            refill=false;
            Step=0;
            position=0;
            return;
        }

        delta=Math.Max(0,delta);
        if(refill||awaitOpening)
        {
            sequence=refill?Sequence.Refill:Sequence.Opening;
            refill=awaitOpening=false;
            elapsed=0;
        }
        else elapsed+=delta;

        if(sequence!=Sequence.None)
        {
            // Never replay stale levels after a transient. Further losses,
            // even during a cast, are reflected at its exact end.
            position=target;
            bool opening=sequence==Sequence.Opening;
            int samples=opening?levels.OpeningSamples:levels.RefillSamples;
            double seconds=opening?levels.OpeningSeconds:levels.RefillSeconds;
            if(elapsed<seconds)
            {
                int first=Stops+(opening?levels.RefillSamples:0)+1;
                Step=first+Math.Min(samples-1,(int)(elapsed/seconds*samples));
                return;
            }
            sequence=Sequence.None;
        }
        double travel=delta*levels.SamplesPerLevel/secondsPerLevel;
        position+=Math.Clamp(target-position,-travel,travel);
        Step=(int)Math.Round(position,MidpointRounding.AwayFromZero);
    }
}
