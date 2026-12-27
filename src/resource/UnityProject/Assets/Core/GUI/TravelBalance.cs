using UnityEngine;
using Aura.Core.Api.Adventure.Worlds;

namespace Aura.Core.Presentation
{
    // Corrections are evaluated in the actor's local bind space. They never displace the actor,
    // the selection ring or the saved position. Projections and the palm use the same joints.
    internal readonly struct TravelBalance
    {
        readonly Vector2 weight;
        readonly float ankle,shoe;
        internal TravelBalance(Vector2 weight,float ankle=0,float shoe=0)
        {
            this.weight=weight;this.ankle=ankle;this.shoe=shoe;
        }
        internal Vector2 Offset(Vector2 p)
        {
            float hips=Mathf.SmoothStep(0,1,Mathf.InverseLerp(8,127,p.y));
            var delta=weight*hips;
            if(ankle==0||p.y>=94)return delta;
            float lower=Mathf.SmoothStep(1,0,Mathf.InverseLerp(13,94,p.y));
            float boot=Mathf.InverseLerp(73,25,Mathf.Abs(p.x-shoe));
            delta.x+=ankle*lower*boot;
            return delta;
        }
    }

    public sealed partial class TravelWorldView
    {
        // A roster change can rebuild the entire page while the local player is sprinting.
        // Only copy animation values, never a texture, node, callback or old actor position.
        public void ResumeStreet(TravelWorldView previous)
        {
            if(arena||previous.arena||indoor||previous.indoor||hero==null||previous.hero==null)return;
            // Contacts are anchored in the street, even when a hand on a door interrupts a gait.
            if(previous.water!=null)water?.Resume(previous.water);
            foreach(var pair in Walkers)
            {
                if(!previous.Walkers.TryGetValue(pair.Key,out var from))continue;
                var to=pair.Value;
                if(TravelMotor.Ground(to.At-from.At).magnitude>TravelMotor.Radius||!to.ContinueStep(from))continue;
                if(to!=hero||from!=previous.hero)continue;
                if(previous.panned)Pan(previous.cameraAim);
            }
        }
        public sealed partial class Walker
        {
            Vector2 landingPoint;
            float landingScale;
            internal bool ContinueStep(Walker from)
            {
                if(from.own!=own||sheets.Gait!=from.sheets.Gait||from.touch>=0||from.contact!=null)return false;
                yaw=from.yaw;look=from.look;clock=from.clock;
                cycle=from.cycle;coast=from.coast;alternate=from.alternate;
                moving=from.moving;rest=from.rest;speed=from.speed;wasMoving=from.wasMoving;
                running=from.running;runWeight=from.runWeight;runTime=from.runTime;
                flight=from.flight;wasAloft=from.wasAloft;returnLight=from.returnLight;
                landingPoint=from.landingPoint;landingScale=from.landingScale;
                wind=from.wind;drift=from.drift;breath=from.breath;idle=from.idle;
                brake=from.brake;compression=from.compression;
                DrawPose();
                return true;
            }
            float yaw,runWeight,compression,shoeX,clearance;
            WorldFacing look;
            bool hasHeading,landingNow,wasAloft;
            static float Bearing(WorldFacing face)
            {
                var axis=TravelMotor.Axis(face);
                return Mathf.Atan2(axis.y,axis.x)*Mathf.Rad2Deg;
            }
            void BalanceHeading(float dt)
            {
                float target=Bearing(Facing);
                if(!hasHeading){yaw=target;hasHeading=true;}
                // A reversal travels through a readable three-quarter view. Input itself has no turn lock.
                float delta=Mathf.DeltaAngle(yaw,target);
                if(Mathf.Abs(delta)>179.9f&&Mathf.Abs(Mathf.Sin(yaw*Mathf.Deg2Rad))<.1f)
                    delta=Mathf.Cos(yaw*Mathf.Deg2Rad)>0?-180:180;
                yaw=Mathf.Repeat(yaw+Mathf.Clamp(delta,-dt*1080,dt*1080),360);
                look=TravelMotor.Octant(yaw);
                runWeight=Mathf.MoveTowards(runWeight,running?1:0,dt*7);
            }
            // Half strides are indexed from the support event. Hair is measured separately
            // from the raised shoe so flight keys preserve the character's stature.
            TravelBalance Stride(WorldGesture track,int index,float phase,WorldFacing direction,
                bool run,float scale,ref float lift)
            {
                if(track.Steps.Count==0)return default;
                var f=track.Frames[index];var step=track.Steps[index];
                float unit=276f/f.Height;
                float height=(f.Sole-step.HairY)*unit;
                float shoe=(step.FootX-f.Center)*unit;
                float across=Mathf.Abs(TravelMotor.Axis(direction).x);
                float beat=Mathf.Repeat(phase*2,1);
                float crest=.5f-.5f*Mathf.Cos((beat-(run?.20f:0))*2*Mathf.PI);
                float normal=Mathf.Lerp(228,221-3*across,runWeight);
                float arc=Mathf.Lerp(4,9,runWeight)*crest*(1-flight);
                float desired=normal+arc-compression;
                // During suspension the foot is above ground by design. Never stretch
                // a tucked leg down to touch the floor, or add a second animated bounce.
                float rise=desired-height;
                if(run)
                {
                    float gap=Mathf.Max(0,rise-3);
                    lift+=gap;rise-=gap;
                }
                float sway=(3.1f-2.5f*across)*Mathf.Sin((phase+.08f)*2*Mathf.PI);
                float stride=StrideLength(direction,scale,run)/scale;
                float target=stride*across*((run?.218f:.286f)-.5f*beat);
                float support=run?Mathf.InverseLerp(.56f,.32f,beat):Mathf.InverseLerp(1,.84f,beat);
                float adjust=Mathf.Clamp(target-shoe,-18,18)*support*(1-flight)*across;
                shoeX=(shoe+adjust)*(WorldGait.Mirrored(direction)?-1:1);
                return new TravelBalance(new Vector2(sway,rise),adjust,shoe);
            }
            float StrideLength(WorldFacing face,float scale,bool run)
                =>(run?283:sheets.Gait.For(face).Distance)*Mathf.Lerp(.83f,1.07f,Mathf.InverseLerp(.69f,1.1f,scale));
        }
    }
}
