using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Api.Adventure.Worlds
{
    public static class WorldFloor
    {
        public const float Width=1900,Depth=540,LampRadius=55;
        public const int Margin=25;
    }
    public enum WorldFacing { Front, Back, Left, Right, FrontRight, BackRight, BackLeft, FrontLeft }
    public enum WorldArt { Strike, Frost, Ward, Repeat, Mend, Nova }
    public enum WorldReaction { None, Guard, Heal, Flinch, Stagger, Down, Victory }
    public enum WorldClip
    {
        WalkFront, WalkNear, WalkSide, WalkAway, WalkBack,
        RunFront, RunNear, RunSide, RunAway, RunBack,
        Turn, Leisure, Touch, Spells, Solstice
    }

    /// <summary>Pixel bounds and grounding/hand anchors, measured from the top left of a pose sheet.</summary>
    public sealed class WorldGesture
    {
        public string Atlas {get;}
        public int Width {get;}
        public int Height {get;}
        public IReadOnlyList<(int Left,int Top,int Width,int Height,int Center,int Sole,int HandX,int HandY)> Frames {get;}
        // Optional registration in local pixels. Hair is independent of a headdress or a raised foot.
        public IReadOnlyList<(int HairY,int FootX)> Steps {get;}
        public WorldGesture(string atlas,int width,int height,
            IEnumerable<(int Left,int Top,int Width,int Height,int Center,int Sole,int HandX,int HandY)> frames)
            :this(atlas,width,height,frames,Array.Empty<(int,int)>()) {}
        public WorldGesture(string atlas,int width,int height,
            IEnumerable<(int Left,int Top,int Width,int Height,int Center,int Sole,int HandX,int HandY)> frames,
            IEnumerable<(int HairY,int FootX)> steps)
        {
            Atlas=atlas;Width=width;Height=height;Frames=Array.AsReadOnly(frames.ToArray());
            Steps=Array.AsReadOnly(steps.ToArray());
        }
        bool ValidSteps()
        {
            if(Steps.Count==0)return true;
            if(Steps.Count!=12||Steps.Count!=Frames.Count)return false;
            for(int i=0;i<Steps.Count;i++)
            {
                var s=Steps[i];var f=Frames[i];
                if(s.HairY<0||s.HairY>=f.Sole||s.FootX<0||s.FootX>=f.Width)return false;
            }
            return true;
        }
        public bool Valid=>!string.IsNullOrWhiteSpace(Atlas)&&Width>0&&Height>0&&(Frames.Count==8||Frames.Count==12)&&ValidSteps()&&Frames.All(f=>
            f.Left>=0&&f.Top>=0&&f.Width>0&&f.Height>0&&f.Left<=Width-f.Width&&f.Top<=Height-f.Height&&
            f.Center>=0&&f.Center<f.Width&&f.Sole>0&&f.Sole<=f.Height&&
            f.HandX>=0&&f.HandX<f.Width&&f.HandY>=0&&f.HandY<f.Height);
    }

    public sealed class WorldGait
    {
        public WorldStride Side {get;}
        public WorldStride Front {get;}
        public WorldStride Back {get;}
        public WorldGesture Cast {get;}
        public IReadOnlyDictionary<WorldClip,WorldGesture> Clips {get;}
        public WorldGait(WorldStride side,WorldStride front,WorldStride back,WorldGesture cast,
            IDictionary<WorldClip,WorldGesture> clips)
        {
            Side=side;Front=front;Back=back;Cast=cast;
            Clips=new System.Collections.ObjectModel.ReadOnlyDictionary<WorldClip,WorldGesture>(
                new Dictionary<WorldClip,WorldGesture>(clips));
        }
        public bool Valid=>Side?.Valid==true&&Front?.Valid==true&&Back?.Valid==true&&Cast?.Valid==true&&Cast.Frames.Count==8&&
            Clips.Count==Enum.GetValues(typeof(WorldClip)).Length&&
            Clips.All(kv=>Enum.IsDefined(typeof(WorldClip),kv.Key)&&kv.Value?.Valid==true&&
                kv.Value.Frames.Count==(kv.Key<WorldClip.Turn?12:8));
        public static bool Mirrored(WorldFacing f)=>f==WorldFacing.Left||f==WorldFacing.FrontLeft||f==WorldFacing.BackLeft;
        public static bool Known(WorldFacing f)=>(uint)f<=(uint)WorldFacing.FrontLeft;
        public static WorldClip Cycle(WorldFacing facing,bool run)
        {
            int angle=facing switch
            {
                WorldFacing.Front=>0,WorldFacing.FrontLeft or WorldFacing.FrontRight=>1,
                WorldFacing.BackLeft or WorldFacing.BackRight=>3,WorldFacing.Back=>4,_=>2
            };
            return (run?WorldClip.RunFront:WorldClip.WalkFront)+angle;
        }
        public WorldStride For(WorldFacing facing)=>facing==WorldFacing.Front?Front:facing==WorldFacing.Back?Back:Side;
    }

    /// <summary>Top-left pixel coordinates within a cell. The first two poses are rest and blink.</summary>
    public sealed class WorldStride
    {
        public string Atlas {get;}
        public int Columns {get;}
        public int Width {get;}
        public int Height {get;}
        public int Distance {get;}
        public IReadOnlyList<(int Center,int Sole)> Pivots {get;}
        public WorldStride(string atlas,int columns,int width,int height,int distance,
            IEnumerable<(int Center,int Sole)> pivots,IEnumerable<int>? order=null)
        {
            Atlas=atlas;Columns=columns;Width=width;Height=height;Distance=distance;
            Pivots=Array.AsReadOnly(pivots.ToArray());Order=order==null?null:Array.AsReadOnly(order.ToArray());
        }
        public IReadOnlyList<int>? Order {get;}
        public bool Valid=>Columns>0&&Width>0&&Height>0&&Distance>0&&Pivots.Count>=4&&Pivots.Count<=64&&
            Pivots.Count%Columns==0&&
            (Order==null||Order.Count==Pivots.Count-2&&Order.Distinct().Count()==Order.Count&&Order.All(i=>i>=2&&i<Pivots.Count))&&Pivots.All(p=>p.Center>0&&p.Center<Width&&p.Sole>0&&p.Sole<=Height);
        public int Step(float distance)
        {
            int i=(int)(Math.Max(0,distance)%Distance/Distance*(Pivots.Count-2))%(Pivots.Count-2);
            return Order==null?i+2:Order[i];
        }
    }
}
