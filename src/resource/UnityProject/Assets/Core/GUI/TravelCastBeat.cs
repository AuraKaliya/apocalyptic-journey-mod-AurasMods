#nullable enable
using UnityEngine;

namespace Aura.Core.Presentation
{
    // The actor, projectile and sound read the same normalized round. Seconds below are
    // authored animation time. Only the host can settle the round and publish damage.
    internal readonly struct TravelCastBeat
    {
        internal const float Duration=3.6f;
        const float GestureLength=.185f;
        internal readonly float Time,Prepare,Action,Flight,Arrival,ReleaseAge;
        internal readonly int Gesture;
        internal TravelCastBeat(float progress,int slot,int seats,int following,bool support)
        {
            // Leave the final caster a full swing even in a party of four. The contacts
            // arrive in order, about a tenth of a second apart, inside the existing turn.
            float begin=.707f-.031f*Mathf.Max(0,seats-2)+slot*.034f;
            float release=begin+GestureLength*(support?.51f:.65f);
            float contact=.988f-.030f*following;
            Time=(progress-begin)*Duration;
            Prepare=progress<=0?0:Mathf.InverseLerp(begin-.046f,begin,progress);
            Action=Mathf.InverseLerp(begin,begin+GestureLength,progress);
            Gesture=Action<=0?-1:Action<.16f?1:Action<.35f?2:Action<.51f?3:
                Action<.65f?4:Action<.91f?5:6;
            Flight=Mathf.InverseLerp(release,contact,progress);
            Arrival=(progress-contact)*Duration;
            ReleaseAge=(progress-release)*Duration;
        }
        // A brief accent at extension, then dim the palm independently of the forearm.
        internal float Palm=>Mathf.SmoothStep(0,1,Action*2.2f)*Mathf.InverseLerp(.185f,.018f,ReleaseAge);
        internal float Contact=>Mathf.InverseLerp(-.036f,0,Arrival)*Mathf.InverseLerp(.177f,0,Arrival);
    }

    // One transient, round-local origin per locked slot. Store floor coordinates only,
    // so movement can be interrupted and a page rebuilt without towing a released shot.
    internal sealed class TravelLaunches
    {
        readonly (Vector2 Point,float Floor)?[] starts=new (Vector2,float)?[4];
        internal bool FromRight { get; private set; }
        float shown;
        internal void Reset()
        {
            System.Array.Clear(starts,0,starts.Length);
            shown=0;FromRight=false;
        }
        // Arrival of a new position packet can reduce client extrapolation by up to
        // 120 ms. Never rewind this round's visuals or re-arm a release on redraw.
        internal float Advance(float progress)=>shown=Mathf.Max(shown,progress);
        internal Vector2 Origin(int slot,Vector2 now,Vector2 offset,ref float floor,bool last,float targetX)
        {
            if(!starts[slot].HasValue)
            {
                starts[slot]=(now-offset,floor-offset.y);
                if(last)FromRight=now.x>targetX;
            }
            var start=starts[slot]!.Value;
            floor=start.Floor+offset.y;
            return start.Point+offset;
        }
    }
}
