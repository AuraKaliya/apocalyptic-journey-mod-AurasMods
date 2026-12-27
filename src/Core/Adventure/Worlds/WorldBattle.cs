using System;
using System.Linq;
using System.Collections.Generic;
using Aura.Core.Api.Adventure.Worlds;

namespace Aura.Core.Adventure.Worlds;

// The live preview and host settlement both read the same ordered spells.
internal sealed class WorldChorus
{
    internal int Damage,Healing,Burn;
    internal bool Mist,Delay,Shatter;
    internal readonly HashSet<int> Shields=new();
    internal readonly List<WorldArt> Effects=new();
    internal static int Band(int round)=>(round-1)%3; // near, far, full
    internal static bool Exposed(int round,int y)=>Band(round)==2||(Band(round)==0?y<500:y>=500);
    internal static WorldChorus Score(WorldMagic magic,IEnumerable<string> spells,string leaf,int burn)
    {
        var result=new WorldChorus{Damage=burn};
        int frost=0,slot=0,priorDamage=0,priorHealing=0;
        WorldArt? prior=null;
        foreach(var id in spells)
        {
            var card=magic.Spell(id)!;
            var effect=card.Effect;
            bool repeat=effect==WorldArt.Repeat&&prior.HasValue;
            if(repeat)effect=prior!.Value;
            result.Effects.Add(effect);
            int power=repeat?priorDamage:card.Strength,healing=0;
            if(effect==WorldArt.Frost)
            {
                if(prior==WorldArt.Strike||prior==WorldArt.Nova)result.Mist=true;
                frost++;
            }
            else
            {
                if(effect==WorldArt.Strike||effect==WorldArt.Nova)
                {
                    if(frost>0)
                    {
                        power+=magic.Resonance*frost;result.Shatter=true;
                        if(frost>1)result.Burn=magic.Resonance;
                    }
                }
                else if(effect==WorldArt.Ward)result.Shields.Add(slot);
                else if(effect==WorldArt.Mend){healing=repeat?priorHealing:power;power=0;}
                frost=0;
            }
            prior=effect;priorDamage=power;priorHealing=healing;
            result.Damage+=power;result.Healing+=healing;slot++;
        }
        if(magic.Leaf(leaf) is {} fold)
        {
            if(fold.Effect==WorldFold.Sanctuary)result.Healing+=fold.Strength;
            if(fold.Effect==WorldFold.Reflect)result.Damage+=fold.Strength;
            result.Delay=fold.Effect==WorldFold.Delay;
        }
        return result;
    }
    // Echo claims can change up to settlement. Only the locked sequence can guarantee a break.
    internal bool StopsCounter(int enemy)=>Delay||Damage>=enemy;
    // The heavy wave has one outer ring. Shattering it and intercepting it with
    // one or more wards are alternatives. Personal immunity remains independent.
    internal int Pressure(WorldTrial trial,int round)
    {
        if(Mist||Delay)return 0;
        int cover=Band(round)==2&&(Shatter||Shields.Count!=0)?trial.Cover:0;
        return Math.Max(0,trial.DamageAt(round)-cover);
    }
    internal int Loss(WorldTrial trial,int round,int y,int index,bool linked)
    {
        if(linked||Shields.Contains(index)||!Exposed(round,y))return 0;
        return Pressure(trial,round);
    }
    internal static int EchoDamage(WorldJourney d,int round,string spell)
    {
        var card=d.Magic.Spell(spell)!;
        return card.Effect==WorldArt.Ward?d.Trial.DamageAt(round):card.Strength;
    }
}

internal sealed partial class WorldParty
{
    internal bool Held {get;private set;}
    internal bool NeedsResume {get;private set;}
    internal bool Blocked=>settlement!=null;
    WorldSave? settlement;
    // Hold cosmetic results beside the exact pending save. Never expose a prediction or a failed write.
    readonly Dictionary<string,(WorldReaction Reaction,int Source)> impacts=new();
    long impactStage=-1;
    string result="";
    double fraction;
    int announced;
    private void Complete(WorldSave w,string eventName)
    {
        // At the deadline keep the already evaluated result, even across IO failure or a roster change.
        if(!Save.Pulse.Running||eventName=="retreat")
        {
            Commit(w);Held=NeedsResume=false;ResetStage();outcome=eventName;return;
        }
        settlement=w;result=eventName;Held=true;
        RetrySettlement();
    }
    internal void RetrySettlement()
    {
        if(settlement==null)return;
        Commit(settlement);
        settlement=null;Held=NeedsResume=false;outcome=result;ResetStage();
        impactStage=stage;
    }
    internal bool TrackHost(int x,int y,WorldFacing facing)
    {
        if(!Save.Pulse.Running||Held||Blocked||!Save.Played.ContainsKey(Save.Owner)||!WorldGait.Known(facing))return false;
        var hero=Save.Find(Save.Owner)!;
        if(hero.Health==0)return false;
        (hero.X,hero.Y)=journey.Sites.Single(s=>s.Id==Save.Site).Footing(x,y);
        facings[Save.Owner]=facing;Dirty=true;
        return true;
    }
    internal bool Tick(double seconds,bool pause)
    {
        if(!Save.Pulse.Running||Blocked)return false;
        if(pause||NeedsResume)return Advance(0,true);
        fraction+=Math.Min(.25,Math.Max(0,seconds))*1000;
        int whole=(int)(fraction+.000001);fraction-=whole;
        return Advance(whole);
    }
    private bool Battle(string player,TravelOrder cmd,WorldHero hero,bool host)
    {
        if(!Save.Fighters.Contains(player))return false;
        if(cmd.Action=="resume"&&host&&NeedsResume&&Save.Pulse.Order.Any(online.ContainsKey))
        {NeedsResume=Held=false;ResetStage();return true;}
        if(cmd.Action=="retreat"&&host){Finish(Save.Copy(),false);return true;}
        if(Save.Pulse.Running)
        {
            if(Held||hero.Health<=0||!Save.Played.ContainsKey(player))return false;
            return Walk(player,cmd,hero);
        }
        var turn=Save.Copy();
        var pulse=turn.Pulse;
        if(cmd.Action=="release"&&host&&TurnComplete(turn))
        {
            if(!pulse.Order.Any(online.ContainsKey))return false;
            if(pulse.Leaf!="")
            {
                if(turn.Journal.Active(turn.Hour)!="")return false;
                turn.Journal.Borrowed=pulse.Leaf;turn.Journal.Day=turn.Hour/24;
            }
            pulse.Running=true;
            foreach(string id in pulse.Order)pulse.Paths[id]=new List<int>();
            pulse.Sample(turn,1);
            Commit(turn);announced=0;fraction=0;Held=false;ResetStage();
            return true;
        }
        if(cmd.Action=="fold"&&host&&turn.Journal.Active(turn.Hour)=="")
        {
            if(cmd.Site!=""&&(journey.Magic.Leaf(cmd.Site) is not {} page||!turn.Journal.Knows(journey,turn,page.Unlock)))return false;
            pulse.Leaf=cmd.Site;
        }
        else if(cmd.Action=="cast"&&hero.Health>0&&hero.Cards.Contains(cmd.Site))
        {
            if(journey.Magic.Spell(cmd.Site)!.Effect==WorldArt.Nova&&hero.Health<=2)return false;
            if(turn.Played.ContainsKey(player))return false;
            turn.Played.Add(player,cmd.Site);
            pulse.Order.Add(player);
        }
        else if(cmd.Action=="unpick"&&turn.Played.Remove(player))pulse.Order.Remove(player);
        else if(cmd.Action=="shift"&&turn.Played.ContainsKey(player)&&cmd.X is -1 or 1)
        {
            int slot=pulse.Order.IndexOf(player)+cmd.X;
            if(slot<0||slot>=pulse.Order.Count)return false;
            pulse.Order.Remove(player);pulse.Order.Insert(slot,player);
        }
        else return false;
        Commit(turn);return true;
    }
    private bool Walk(string player,TravelOrder cmd,WorldHero hero)
    {
        if(cmd.Action!="walk"||Save.Site==""||hero.Room!=""||cmd.X is <0 or >1000||cmd.Y is <0 or >1000||
            !WorldGait.Known(cmd.Facing))return false;
        (hero.X,hero.Y)=journey.Sites.Single(s=>s.Id==Save.Site).Footing(cmd.X,cmd.Y);
        facings[player]=cmd.Facing;Dirty=true;
        return true;
    }
    // The host advances only its own unscaled clock. Snapshots never instruct a client to settle.
    internal bool Advance(int milliseconds,bool pause=false)
    {
        var pulse=Save.Pulse;
        if(!pulse.Running){Held=false;return false;}
        if(NeedsResume||Blocked)return false;
        bool changed=pause!=Held;
        Held=pause;
        if(pause||milliseconds<=0)return changed;
        int duration=journey.Magic.ExecutionMs;
        int elapsed=pulse.Elapsed+Math.Min(milliseconds,duration);
        if(elapsed>=duration)
        {
            // A failed disk write leaves the live clock and the last sampled trace intact.
            var next=Save.Copy();next.Pulse.Sample(next,WorldPulse.Samples+1);
            Resolve(next);announced=0;
            return true;
        }
        pulse.Elapsed=elapsed;
        pulse.Sample(Save,1+elapsed*WorldPulse.Samples/duration);
        Dirty=true;
        if(!changed&&elapsed-announced<120)return false;
        announced=elapsed;return true;
    }
    private void Resolve(WorldSave w)
    {
        var pulse=w.Pulse;
        var score=WorldChorus.Score(journey.Magic,pulse.Order.Select(id=>w.Played[id]),pulse.Leaf,pulse.Burn);
        var claims=pulse.Claims(w,online,journey.Magic.EchoRadius);
        var members=online.Keys.OrderByDescending(id=>id==w.Owner).ThenBy(id=>id,StringComparer.Ordinal).ToList();
        impacts.Clear();
        int echoes=claims.Keys.Sum(id=>WorldChorus.EchoDamage(journey,w.Round,pulse.Previous[id]));
        foreach(string id in pulse.Order)
        {
            var actor=w.Find(id)!;
            if(journey.Magic.Spell(w.Played[id])!.Effect==WorldArt.Nova)actor.Health-=2;
            int healed=Math.Min(journey.Vitality-actor.Health,score.Healing);
            actor.Health+=healed;
            string? source=claims.FirstOrDefault(pair=>pair.Value==id).Key;
            impacts[id]=(healed>0?WorldReaction.Heal:WorldReaction.None,source==null?-1:members.IndexOf(source));
        }
        w.Enemy-=score.Damage+echoes;
        if(w.Enemy<=0)
        {
            foreach(var id in pulse.Order)impacts[id]=(WorldReaction.Victory,impacts[id].Source);
            Finish(w,true);return;
        }
        for(int i=0;i<pulse.Order.Count;i++)
        {
            string id=pulse.Order[i];
            var actor=w.Find(id)!;
            int damage=score.Loss(journey.Trial,w.Round,actor.Y,i,claims.ContainsValue(id));
            actor.Health=Math.Max(0,actor.Health-damage);
            var hit=impacts[id];
            WorldReaction reaction=actor.Health==0?WorldReaction.Down:damage>=5?WorldReaction.Stagger:
                damage>0?WorldReaction.Flinch:!score.Delay&&WorldChorus.Exposed(w.Round,actor.Y)?WorldReaction.Guard:hit.Reaction;
            impacts[id]=(reaction,hit.Source);
        }
        if(w.Fighters.All(id=>w.Find(id)!.Health==0))
        {Finish(w,false,true);return;}
        w.Pulse=new WorldPulse{Echoes=pulse.Paths,Previous=w.Played,Burn=score.Burn};
        w.Round++;w.Played=new();
        Complete(w,echoes>0?"echo":"cast");
    }
}
