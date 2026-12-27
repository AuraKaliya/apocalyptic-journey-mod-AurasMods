using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Worlds;

namespace Aura.Core.Adventure.Worlds;

internal sealed class TravelOrder
{
    public string Session="",Action="",Site="";
    public long Stage,Sequence;
    public int X,Y;
    public WorldFacing Facing;
}

internal sealed class TravelMember
{
    public string Id="",Name="",Room="",Move="";
    public bool Selected,Ready,Waiting,Played;
    public long Sequence;
    public int Health,Experience,X,Y;
    public WorldFacing Facing;
    public string[] Cards=Array.Empty<string>();
    public int[] Trail=Array.Empty<int>();
    public string Prior="";
    public int Slot=-1,Claimant=-1;
    public int EchoSource=-1;
    public WorldReaction Reaction;
    public bool NextRound;
}

// Contains only the connected party. Never put the host save, other profiles or local paths on the wire.
internal sealed class TravelFrame
{
    public string Session="",Site="",Target="",Host="",Outcome="";
    public int Round,Enemy,Wins,Elapsed,Burn,Capacity;
    public bool Running,Held,Shop,Resuming,Blocked;
    public string Leaf="",Closed="";
    public string[] Chorus=Array.Empty<string>();
    public long Stage,Hour;
    public List<TravelMember> Members=new();
    public string[] Visited=Array.Empty<string>();
    internal TravelMember? Find(string player)=>Members.FirstOrDefault(p=>p.Id==player);
    internal bool AllReady=>Target!=""&&Members.All(p=>p.Selected&&p.Ready);
    [Newtonsoft.Json.JsonIgnore] internal bool EveryoneSelected=>Members.All(p=>p.Selected);
    internal WorldSite? Next(WorldJourney journey)=>journey.Sites.FirstOrDefault(s=>
        !Visited.Contains(s.Id)&&(s.Requires==""||Visited.Contains(s.Requires)));
    [Newtonsoft.Json.JsonIgnore] internal bool HasFighter=>Members.Any(x=>!x.Waiting&&x.Health>0&&(!Running||x.Played));
    [Newtonsoft.Json.JsonIgnore] internal bool AllPlanned=>HasFighter&&Members.All(x=>x.Waiting||x.Health<=0||x.Played);
    internal bool Known(WorldJourney d,WorldUnlock requirement)=>WorldJournal.Known(requirement,Shop,
        d.Sites.Any(s=>s.Kind==WorldSiteKind.Relay&&Visited.Contains(s.Id)),Wins);
    internal bool IsClosed(WorldJourney d,WorldSiteKind kind)=>d.Magic.Leaf(Closed)?.Effect switch
    {
        WorldFold.Delay=>kind==WorldSiteKind.Town,
        WorldFold.Reflect=>kind==WorldSiteKind.Relay,
        _=>false
    };
    internal TravelOrder Order(string player,string action,string site="",int x=0,int y=0)=>
        new(){Session=Session,Stage=Stage,Sequence=Find(player)!.Sequence,Action=action,Site=site,X=x,Y=y};
}

internal sealed partial class WorldParty
{
    private readonly string session=Guid.NewGuid().ToString("N");
    private readonly WorldJourney journey;
    private readonly Action<WorldSave> persist;
    private readonly Dictionary<string,string> online=new();
    private readonly HashSet<string> ready=new();
    private readonly Dictionary<string,long> sequences=new();
    private readonly Dictionary<string,WorldFacing> facings=new();
    private string target="",outcome="";
    private long stage=1;
    internal WorldSave Save {get;private set;}
    internal bool Dirty {get;private set;}
    internal WorldParty(WorldJourney definition,WorldSave world,Action<WorldSave> commit)
    {
        journey=definition;Save=world;persist=commit;
        online.Add(world.Owner,world.Find(world.Owner)!.Name);
        NeedsResume=Held=Save.Pulse.Running;
        if(Save.Site!="")
        {
            var region=journey.Sites.Single(s=>s.Id==Save.Site);
            foreach(var member in Save.Heroes)
            {
                var point=region.Footing(member.X,member.Y);
                if(point==(member.X,member.Y))continue;
                (member.X,member.Y)=point;Dirty=true;
            }
        }
    }
    internal void Roster(IEnumerable<(string Id,string Name)> members)
    {
        var next=members.ToArray();
        if(next.Length is <1 or >4||next.Any(p=>!WorldStore.ValidId(p.Id)||!WorldStore.PlayerName(p.Name))||
            next.Select(p=>p.Id).Distinct().Count()!=next.Length||!next.Any(p=>p.Id==Save.Owner))
            throw new ArgumentException("Invalid party roster");
        if(online.Count==next.Length&&next.All(p=>online.TryGetValue(p.Id,out var n)&&n==p.Name))return;
        online.Clear();
        foreach(var p in next)online.Add(p.Id,p.Name);
        // A disconnect cannot turn a living party into a defeat. Wait for a caster or a withdrawal.
        if(Save.Pulse.Running&&!Blocked&&!Save.Pulse.Order.Any(online.ContainsKey))NeedsResume=Held=true;
        // Changing the travel roster invalidates all consents, never an accepted encounter.
        ResetStage();
        foreach(string key in sequences.Keys.Where(k=>!online.ContainsKey(k)).ToArray()){sequences.Remove(key);facings.Remove(key);}
    }
    private void ResetStage(){stage++;target="";ready.Clear();}
    // The host moves at display rate. Do not wait for the next network broadcast to reveal its claim.
    internal void CurrentClaims(Dictionary<string,string> buffer)
    {
        if(Blocked)buffer.Clear();
        else Save.Pulse.Claims(Save,online,journey.Magic.EchoRadius,buffer);
    }
    internal TravelFrame Frame()
    {
        var view=new TravelFrame{Session=session,Host=Save.Owner,Site=Save.Site,Target=target,Hour=Save.Hour,
            Stage=stage,Round=Save.Round,Enemy=Save.Enemy,Wins=Save.Wins,Outcome=outcome,Visited=Save.Visited.ToArray()};
        var pulse=Save.Pulse;
        var claims=new Dictionary<string,string>();
        CurrentClaims(claims);
        view.Capacity=journey.Trial.Resistance*Save.Fighters.Count;
        view.Resuming=NeedsResume;view.Blocked=Blocked;
        view.Running=pulse.Running;view.Held=Held;view.Elapsed=pulse.Elapsed;view.Burn=pulse.Burn;view.Leaf=pulse.Leaf;
        view.Chorus=pulse.Order.Select(id=>Save.Played[id]).ToArray();
        view.Shop=Save.Journal.Shop;view.Closed=Save.Journal.Active(Save.Hour);
        foreach(var p in online.OrderByDescending(x=>x.Key==Save.Owner).ThenBy(x=>x.Key,StringComparer.Ordinal))
        {
            var hero=Save.Find(p.Key);
            sequences.TryGetValue(p.Key,out long seq);
            facings.TryGetValue(p.Key,out var facing);
            var hit=stage==impactStage&&impacts.TryGetValue(p.Key,out var value)?value:(WorldReaction.None,-1);
            view.Members.Add(new TravelMember{Id=p.Key,Name=p.Value,Ready=ready.Contains(p.Key),Sequence=seq,Facing=facing,
                Reaction=hit.Item1,EchoSource=hit.Item2,
                Waiting=Save.Round>0&&!Save.Fighters.Contains(p.Key),Played=Save.Played.ContainsKey(p.Key),
                Move=Save.Played.TryGetValue(p.Key,out var move)?move:"",
                Health=hero?.Health??0,Experience=hero?.Experience??0,Selected=hero!=null,
                Cards=hero==null?Array.Empty<string>():(string[])hero.Cards.Clone(),Slot=pulse.Order.IndexOf(p.Key),
                Trail=pulse.Charged(p.Key,journey.Magic.EchoRadius)?pulse.Echoes[p.Key].ToArray():Array.Empty<int>(),
                Claimant=claims.TryGetValue(p.Key,out var by)?pulse.Order.IndexOf(by):-1,
                NextRound=pulse.Running&&Save.Fighters.Contains(p.Key)&&hero?.Health>0&&!Save.Played.ContainsKey(p.Key),
                Prior=pulse.Previous.TryGetValue(p.Key,out var previous)?previous:"",
                X=hero?.X??500,Y=hero?.Y??500,Room=hero?.Room??""});
        }
        return view;
    }
    private void Commit(WorldSave next)
    {
        next.Revision=checked(Save.Revision+1);
        persist(next);
        Save=next;Dirty=false;
    }
    internal void Flush()
    {
        if(Blocked)RetrySettlement();
        else if(Dirty)Commit(Save.Copy());
    }
    internal bool Apply(string player,TravelOrder cmd)
    {
        if(Blocked||cmd==null||!online.TryGetValue(player,out var name)||cmd.Session!=session||cmd.Stage!=stage)return false;
        sequences.TryGetValue(player,out var seq);
        if(cmd.Sequence!=seq)return false;
        bool host=player==Save.Owner;
        var hero=Save.Find(player);
        if(cmd.Action=="select"&&hero==null)
        {
            var selected=Save.Copy();
            var member=new WorldHero{Player=player,Hero=journey.Hero,Name=name,Health=journey.Vitality,Cards=journey.Magic.Initial()};
            if(selected.Site!="")
            {
                var taken=selected.Heroes.Where(h=>online.ContainsKey(h.Player)).ToArray();
                member.X=new[]{220,410,600,790}.OrderByDescending(x=>taken.Min(h=>Math.Abs(x-h.X))).First();
                (member.X,member.Y)=journey.Sites.Single(s=>s.Id==selected.Site).Footing(member.X,member.Y);
            }
            selected.Heroes.Add(member);
            Commit(selected);
        }
        else if(hero==null)return false;
        else if(Save.Round>0)
        {
            if(!Battle(player,cmd,hero,host))return false;
        }
        else if(cmd.Action=="equip"&&target==""&&cmd.X is >=0 and <3&&journey.Magic.Spell(cmd.Site) is {} spell&&
            Save.Journal.Knows(journey,Save,spell.Unlock)&&!hero.Cards.Contains(cmd.Site))
        {
            var next=Save.Copy();next.Find(player)!.Cards[cmd.X]=cmd.Site;Commit(next);
        }
        else if(cmd.Action is "gather" or "rest" or "explore" or "fight"&&online.Keys.Any(id=>Save.Find(id)==null))return false;
        else if(target!="")
        {
            if(cmd.Action=="cancel"&&host)ResetStage();
            else if(cmd.Action=="ready"&&!host){if(!ready.Add(player))ready.Remove(player);}
            else if(cmd.Action=="depart"&&host&&Frame().AllReady)Travel(target);
            else return false;
        }
        else if(cmd.Action=="gather"&&host)
        {
            var site=journey.Sites.FirstOrDefault(s=>s.Id==cmd.Site);
            if(cmd.Site==Save.Site||cmd.Site!=""&&(site==null||!Unlocked(site)))return false;
            if(online.Count==1)Travel(cmd.Site);
            else {ResetStage();target=cmd.Site==""?"@map":cmd.Site;ready.Add(player);}
        }
        else if(cmd.Action=="walk")
        {
            if(!Walk(player,cmd,hero))return false;
        }
        else if(cmd.Action=="rest"&&host&&Save.Site==""&&Save.Journal.Active(Save.Hour)!="")
        {
            var next=Save.Copy();Rest(next);Commit(next);ResetStage();outcome="rest";
        }
        else if(Save.Site!="")
        {
            var current=journey.Sites.Single(s=>s.Id==Save.Site);
            var next=Save.Copy();
            var self=next.Find(player)!;
            if(cmd.Action=="room"&&current.Kind==WorldSiteKind.Town&&(hero.Room!=""||
                current.InReach(hero.X,hero.Y)&&Save.Journal.Closed(journey,Save.Hour)!=WorldFold.Sanctuary))
            {
                self.Room=hero.Room==""?"inside":"";
                if(self.Room!="")next.Journal.Shop=true;
            }
            else if(cmd.Action=="rest"&&host&&current.Kind==WorldSiteKind.Town)
            {
                Rest(next);
            }
            else if(cmd.Action=="explore"&&host&&current.Kind==WorldSiteKind.Relay&&!next.Visited.Contains(current.Id)&&current.InReach(hero.X,hero.Y))
            {
                next.Visited.Add(current.Id);next.Hour+=journey.Relay.Hours;
                foreach(var member in online.Keys)next.Find(member)!.Experience+=journey.Relay.Reward;
            }
            else if(cmd.Action=="fight"&&host&&current.Kind==WorldSiteKind.Encounter&&current.InReach(hero.X,hero.Y))
            {
                next.Fighters=Frame().Members.Select(m=>m.Id).ToList();
                next.Pulse=new();next.Round=1;next.Enemy=journey.Trial.Resistance*next.Fighters.Count;
            }
            else return false;
            Commit(next);
            if(cmd.Action!="room"){ResetStage();outcome=cmd.Action;}
            else facings.Remove(player);
        }
        else return false;
        sequences[player]=seq+1;
        return true;
    }
    private void Rest(WorldSave next)
    {
        next.Hour+=next.Hour%24<8&&next.Journal.Active(next.Hour)==""?8-next.Hour%24:32-next.Hour%24;
        foreach(var p in next.Heroes.Where(p=>online.ContainsKey(p.Player)))p.Health=journey.Vitality;
    }
    private bool Unlocked(WorldSite site)=>(site.Requires==""||Save.Visited.Contains(site.Requires))&&!Frame().IsClosed(journey,site.Kind);
    private void Travel(string id)
    {
        var next=Save.Copy();
        next.Site=id=="@map"?"":id;
        var site=journey.Sites.FirstOrDefault(s=>s.Id==next.Site);
        if(site!=null)
        {
            next.Hour+=next.Visited.Contains(id)?0:site.Hours;
            if(site.Kind==WorldSiteKind.Town&&!next.Visited.Contains(id))next.Visited.Add(id);
        }
        var slots=online.Keys.OrderByDescending(id=>id==Save.Owner).ThenBy(id=>id,StringComparer.Ordinal).ToList();
        foreach(var p in next.Heroes)
        {
            int index=slots.IndexOf(p.Player);
            p.Room="";p.X=index<0?500:500-95*(slots.Count-1)+190*index;
            p.Y=index<0?500:index%2==0?450:750;
            if(site!=null)(p.X,p.Y)=site.Footing(p.X,p.Y);
        }
        Commit(next);facings.Clear();ResetStage();outcome="";
    }
    private bool TurnComplete(WorldSave w)=>w.Fighters.All(id=>!online.ContainsKey(id)||w.Find(id)!.Health==0||w.Played.ContainsKey(id));
    private void Finish(WorldSave w,bool won,bool defeated=false)
    {
        if(won)
        {
            w.Wins++;
            if(!w.Visited.Contains(w.Site))w.Visited.Add(w.Site);
        }
        foreach(var id in w.Fighters)
        {
            var p=w.Find(id)!;
            if(won)p.Experience+=journey.Trial.Reward;
            p.Health=Math.Max(1,p.Health);
        }
        w.Hour+=journey.Trial.Hours;w.Round=0;w.Fighters.Clear();w.Played.Clear();w.Enemy=0;
        w.Pulse=new();
        Complete(w,won?"victory":defeated?"defeat":"retreat");
    }
}
