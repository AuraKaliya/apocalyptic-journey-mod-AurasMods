#nullable enable
using Aura.Core.Api.Adventure.Worlds;
using UnityEngine;

namespace Aura.Core.Presentation
{
    // Normalised save coordinates, distances on the ground, and projected pixels are distinct.
    // The same motor drives local input and the editor's walk-through.
    public sealed class TravelMotor
    {
        public const float Width=WorldFloor.Width, Depth=WorldFloor.Depth, Speed=383, Radius=WorldFloor.LampRadius;
        const float Rise=.076f;
        public const float Run=1.53f;
        static readonly WorldFacing[] compass={WorldFacing.Right,WorldFacing.BackRight,WorldFacing.Back,WorldFacing.BackLeft,
            WorldFacing.Left,WorldFacing.FrontLeft,WorldFacing.Front,WorldFacing.FrontRight};
        public static Vector2 Axis(WorldFacing facing)=>facing switch
        {
            WorldFacing.Right=>Vector2.right,WorldFacing.Left=>Vector2.left,
            WorldFacing.Back=>Vector2.up,WorldFacing.Front=>Vector2.down,
            WorldFacing.FrontRight=>new Vector2(.7071068f,-.7071068f),
            WorldFacing.FrontLeft=>new Vector2(-.7071068f,-.7071068f),
            WorldFacing.BackLeft=>new Vector2(-.7071068f,.7071068f),
            _=>new Vector2(.7071068f,.7071068f)
        };
        float speed;
        Vector2 last;
        public static Vector2 Ground(Vector2 p)=>new Vector2(p.x*Width,p.y*Depth);
        static Vector2 Unit(Vector2 p)=>new Vector2(p.x/Width,p.y/Depth);
        static Vector2 Bound(Vector2 p)=>new Vector2(Mathf.Clamp(p.x,WorldFloor.Margin*.001f,1-WorldFloor.Margin*.001f),Mathf.Clamp01(p.y));
        public static Vector2 Stick(Vector2 input)
        {
            float length=input.magnitude;
            if(length<=.16f)return Vector2.zero;
            return input.normalized*Mathf.Lerp(.21f,1,Mathf.InverseLerp(.16f,1,length));
        }
        public static WorldFacing Direction(Vector2 step,WorldFacing prior)
        {
            if(step.sqrMagnitude<.000001f)return prior;
            // Keep four degrees of hysteresis either side of each octant boundary.
            if(Vector2.Dot(step.normalized,Axis(prior))>.8949f)return prior;
            return Octant(Mathf.Atan2(step.y,step.x)*Mathf.Rad2Deg);
        }
        internal static WorldFacing Octant(float degrees)=>compass[Mathf.RoundToInt(degrees/45)&7];
        public static float Pace(bool battle,bool shift,float stick)
            =>battle?1:shift?Run:Mathf.Lerp(1,Run,Mathf.InverseLerp(.69f,1,stick));
        public void Halt(){speed=0;last=Vector2.zero;}
        public static Vector2 Aim(Vector2 from,Vector2 target,Vector2? post)
        {
            target=Bound(target);
            if(!post.HasValue)return target;
            Vector2 radial=Ground(target-post.Value);
            if(radial.magnitude>=Radius+2)return target;
            if(radial.sqrMagnitude<1)radial=Ground(from-post.Value);
            if(radial.sqrMagnitude<1)radial=Vector2.down;
            return Bound(post.Value+Unit(radial.normalized*(Radius+2)));
        }
        public Vector2 Advance(Vector2 at,Vector2 stick,Vector2? goal,Vector2? post,float dt,float pace=1)
        {
            if(!goal.HasValue&&stick.sqrMagnitude<.0001f){Halt();return at;}
            var pos=Ground(at);
            Vector2 gap=goal.HasValue?Ground(goal.Value)-pos:Vector2.ClampMagnitude(stick,1);
            Vector2 heading=gap.normalized;
            if(Vector2.Dot(heading,last)<0)speed=0;
            last=heading;
            float wanted=Speed*(goal.HasValue?1:gap.magnitude)*Mathf.Clamp(pace,1,Run);
            float applied=Mathf.Min(dt,Mathf.Abs(wanted-speed)*Rise/Speed);
            float after=Mathf.MoveTowards(speed,wanted,Speed*dt/Rise);
            float remaining=.5f*(speed+after)*applied+after*(dt-applied);
            speed=after;
            var result=Trace(pos,heading,goal,post,remaining);
            if(goal.HasValue&&result==goal.Value)Halt();
            return result;
        }
        public static Vector2 Follow(Vector2 at,Vector2 target,Vector2? post,float dt)
        {
            float gap=Ground(target-at).magnitude;
            float step=Mathf.Min(680*dt,Mathf.Max(1,gap*(1-Mathf.Exp(-18*dt))));
            return Trace(Ground(at),Vector2.zero,target,post,step);
        }
        static Vector2 Trace(Vector2 pos,Vector2 heading,Vector2? goal,Vector2? post,float remaining)
        {
            var obstacle=Ground(post.GetValueOrDefault());
            while(remaining>.0001f)
            {
                float amount=Mathf.Min(remaining,8);
                remaining-=amount;
                if(goal.HasValue)
                {
                    var gap=Ground(goal.Value)-pos;
                    if(gap.magnitude<=amount)return goal.Value;
                    heading=gap.normalized;
                }
                Vector2 next=pos+heading*amount;
                if(post.HasValue&&(next-obstacle).sqrMagnitude<Radius*Radius)
                {
                    var normal=(pos-obstacle).normalized;
                    if(normal==Vector2.zero)normal=-heading;
                    if(goal.HasValue)
                    {
                        // Walk around the near edge even when the click lies directly behind the post.
                        var tangent=Vector2.Perpendicular(normal);
                        next=pos+tangent*(Vector2.Dot(heading,tangent)<0?-amount:amount);
                    }
                    var radial=next-obstacle;
                    if(radial.sqrMagnitude<Radius*Radius)
                        next=obstacle+(radial.sqrMagnitude<.0001f?normal:radial.normalized)*Radius;
                }
                pos=next;
            }
            return Bound(Unit(pos));
        }
    }
}
