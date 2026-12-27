using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Worlds;

namespace Aura.Core.Adventure.Worlds;

// World discoveries belong to the host's world. Equipped cards are per character.
internal sealed class WorldJournal
{
    public bool Shop;
    public string Borrowed="";
    public long Day=-1;
    internal WorldJournal Copy()=>(WorldJournal)MemberwiseClone();
    internal string Active(long hour)=>Day==hour/24?Borrowed:"";
    internal WorldFold? Closed(WorldJourney d,long hour)=>d.Magic.Leaf(Active(hour))?.Effect;
    internal static bool Known(WorldUnlock requirement,bool shop,bool relay,int wins)=>requirement switch
    {
        WorldUnlock.Known=>true,WorldUnlock.Shop=>shop,WorldUnlock.Relay=>relay,WorldUnlock.Win=>wins>0,_=>false
    };
    internal bool Knows(WorldJourney d,WorldSave save,WorldUnlock unlock)=>
        Known(unlock,Shop,d.Sites.Any(s=>s.Kind==WorldSiteKind.Relay&&save.Visited.Contains(s.Id)),save.Wins);
    internal bool Valid(WorldJourney d,WorldSave save)
    {
        if(Borrowed==""?Day!=-1:Day<0||Day>save.Hour/24||d.Magic.Leaf(Borrowed) is not {} leaf||!Knows(d,save,leaf.Unlock))
            return false;
        return save.Heroes.All(h=>h.Cards.Length==3&&h.Cards.Distinct().Count()==3&&
            h.Cards.All(id=>d.Magic.Spell(id) is {} spell&&Knows(d,save,spell.Unlock)));
    }
}

// Positions use thousandths on both axes. A route is at most 25 bounded samples, never a recording of raw input.
internal sealed class WorldPulse
{
    internal const int Samples=24;
    public bool Running;
    public int Elapsed,Burn;
    public string Leaf="";
    public List<string> Order=new();
    public Dictionary<string,List<int>> Paths=new(),Echoes=new();
    public Dictionary<string,string> Previous=new();
    internal WorldPulse Copy()
    {
        var clone=(WorldPulse)MemberwiseClone();
        clone.Order=new(Order);clone.Previous=new(Previous);
        clone.Paths=Paths.ToDictionary(k=>k.Key,k=>new List<int>(k.Value));
        clone.Echoes=Echoes.ToDictionary(k=>k.Key,k=>new List<int>(k.Value));
        return clone;
    }
    internal static int Pack(int x,int y)=>x*1001+y;
    internal static int X(int packed)=>packed/1001;
    internal static int Y(int packed)=>packed%1001;
    internal static bool Near(int x,int y,int packed,int range)
    {
        float dx=(x-X(packed))*WorldFloor.Width*.001f,dy=(y-Y(packed))*WorldFloor.Depth*.001f;
        return dx*dx+dy*dy<=range*range;
    }
    internal bool Charged(string id,int radius)
    {
        if(!Echoes.TryGetValue(id,out var trace))return false;
        int end=trace[Samples];
        foreach(var point in trace)if(!Near(X(point),Y(point),end,radius))return true;
        return false;
    }
    // Key is the echo owner's slot. The first eligible caster claims a single circle.
    internal Dictionary<string,string> Claims(WorldSave save,Dictionary<string,string> online,int radius,Dictionary<string,string>? buffer=null)
    {
        var result=buffer??new Dictionary<string,string>();
        result.Clear();
        if(!Running)return result;
        foreach(string actor in Order)
        {
            if(!online.ContainsKey(actor))continue;
            var h=save.Find(actor)!;
            string? match=null;
            foreach(string source in save.Fighters)
            {
                if(!online.ContainsKey(source)||result.ContainsKey(source)||!Charged(source,radius)||
                   !Near(h.X,h.Y,Echoes[source][Samples],radius))continue;
                if(match==null||actor==source)match=source;
            }
            if(match!=null)result.Add(match,actor);
        }
        return result;
    }
    internal void Sample(WorldSave w,int count)
    {
        foreach(var pair in Paths)
        {
            var actor=w.Find(pair.Key)!;
            while(pair.Value.Count<count)pair.Value.Add(Pack(actor.X,actor.Y));
        }
    }
    internal bool Valid(WorldJourney d,WorldSave w)
    {
        bool Path(List<int> points,int count)=>points.Count==count&&points.All(p=>p>=0&&p<=Pack(1000,1000));
        if(Elapsed<0||Elapsed>=d.Magic.ExecutionMs||Burn is <0 or >400||!Running&&(Elapsed!=0||Paths.Count!=0)||
            w.Round==0&&(Running||Burn!=0||Leaf!="")||
            Leaf!=""&&(d.Magic.Leaf(Leaf) is not {} leaf||!w.Journal.Knows(d,w,leaf.Unlock)||
                (Running?w.Journal.Active(w.Hour)!=Leaf:w.Journal.Active(w.Hour)!="")))return false;
        if(w.Played.Count!=Order.Count||Order.Distinct().Count()!=Order.Count||
           Order.Any(id=>!w.Fighters.Contains(id)||!w.Played.TryGetValue(id,out var move)||
               !w.Find(id)!.Cards.Contains(move)||w.Find(id)!.Health<=0||
               d.Magic.Spell(move)?.Effect==WorldArt.Nova&&w.Find(id)!.Health<=2))return false;
        if(Running&&(Order.Count==0||Order.Count!=Paths.Count||
               Order.Any(id=>!Paths.TryGetValue(id,out var path)||!Path(path,1+Elapsed*Samples/d.Magic.ExecutionMs))))return false;
        return Echoes.Count==Previous.Count&&Echoes.All(pair=>w.Fighters.Contains(pair.Key)&&
            Previous.TryGetValue(pair.Key,out var move)&&d.Magic.Spell(move)!=null&&Path(pair.Value,Samples+1));
    }
}
