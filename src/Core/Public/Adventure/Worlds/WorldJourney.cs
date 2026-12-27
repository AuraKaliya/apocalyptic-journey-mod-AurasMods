using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Adventure.Worlds;

/// <summary>Registers the single gate in the house. Core owns the room, persistence and screen lifetime.</summary>
public interface IWorldJourneyApi
{
    Result<Unit> Register(WorldJourney journey);
}

public enum WorldSiteKind { Town, Relay, Encounter }

public sealed class WorldInterior
{
    public string Background {get;}
    public GuiText Name {get;}
    public GuiText Description {get;}
    public GuiText Enter {get;}
    public GuiText Leave {get;}
    public WorldInterior(string background,GuiText name,GuiText description,GuiText enter,GuiText leave)
    { Background=background;Name=name;Description=description;Enter=enter;Leave=leave; }
}

public sealed class WorldRelay
{
    public GuiText Action {get;}
    public GuiText Completed {get;}
    public GuiText Result {get;}
    public int Hours {get;}
    public int Reward {get;}
    public WorldRelay(GuiText action,GuiText completed,GuiText result,int hours,int reward)
    { Action=action;Completed=completed;Result=result;Hours=hours;Reward=reward; }
}

/// <summary>Parameters of the shared encounter. The party and its forecast use the same damage table.</summary>
public sealed class WorldTrial
{
    public GuiText Opponent {get;}
    public string EnemyArt {get;}
    public int Resistance {get;}
    public GuiText FirstWin {get;}
    public int Cover {get;}
    public int Reward {get;}
    public int Hours {get;}
    public IReadOnlyList<int> Damage {get;}
    public WorldTrial(GuiText opponent,string enemyArt,GuiText firstWin,int resistance,int reward,int hours,IEnumerable<int> damage,
        int cover=0)
    {
        Opponent=opponent;EnemyArt=enemyArt;Resistance=resistance;FirstWin=firstWin;
        Reward=reward;Hours=hours;Damage=Array.AsReadOnly(damage.ToArray());Cover=cover;
    }
    public int DamageAt(int round)=>Damage[(round-1)%Damage.Count];
}

public sealed class WorldSite
{
    public string Id {get;}
    public GuiText Title {get;}
    public GuiText Description {get;}
    public WorldSiteKind Kind {get;}
    public string Restored {get;}
    public string Landscape(int wins)=>wins>0&&Restored!=""?Restored:Horizon==""?Background:Horizon;
    public string Background {get;}
    public int X {get;}
    public int Y {get;}
    public int Hours {get;}
    public string Requires {get;}
    public int ApproachX {get;}
    public int ApproachY {get;}
    public int FloorDepth {get;}
    public string Lantern {get;}
    public int LanternX {get;}
    public int LanternY {get;}
    // Canonical coordinates for acknowledgements, older saved positions and first entry.
    public (int X,int Y) Footing(int x,int y)
    {
        x=Math.Max(WorldFloor.Margin,Math.Min(1000-WorldFloor.Margin,x));
        y=Math.Max(0,Math.Min(1000,y));
        if(Lantern=="")return (x,y);
        float dx=(x-LanternX)*WorldFloor.Width/1000,dy=(y-LanternY)*WorldFloor.Depth/1000;
        double length=Math.Sqrt(dx*dx+dy*dy);
        if(length>=WorldFloor.LampRadius)return (x,y);
        if(length==0){length=1;dy=-1;}
        // Leave more than half a grid cell for rounding so the correction is idempotent.
        double radius=(WorldFloor.LampRadius+2)/length;
        return (LanternX+(int)Math.Round(dx*radius*1000/WorldFloor.Width),
            LanternY+(int)Math.Round(dy*radius*1000/WorldFloor.Depth));
    }
    public bool InReach(int x,int y)
    {
        float dx=(x-ApproachX)/54f,dy=(y-ApproachY)/167f;
        return dx*dx+dy*dy<=1;
    }
    public string Horizon {get;}
    public string Street {get;}
    public WorldSite(string id,GuiText title,GuiText description,WorldSiteKind kind,string background,int x,int y,int hours,
        string requires="",int approachX=500,string horizon="",string street="",int approachY=840,
        string lantern="",int lanternX=500,int lanternY=500,int floorDepth=160,string restored="")
    {
        Id=id;Title=title;Description=description;Kind=kind;Background=background;X=x;Y=y;Hours=hours;
        Requires=requires;ApproachX=approachX;ApproachY=approachY;Horizon=horizon;Street=street;
        Lantern=lantern;LanternX=lanternX;LanternY=lanternY;FloorDepth=floorDepth;Restored=restored;
    }
}

/// <summary>Preview cards never grant a player an additional playable identity.</summary>
public sealed class WorldGallery
{
    public string Folder {get;}
    public IReadOnlyList<(string Id,GuiText Name)> Cards {get;}
    /// <summary>Optional text-free atlas for journal and battle controls, owned by the journey provider.</summary>
    public string Controls {get;}
    public WorldGallery(string folder,IEnumerable<(string Id,GuiText Name)> cards)
        :this(folder,cards,"") {}
    public WorldGallery(string folder,IEnumerable<(string Id,GuiText Name)> cards,string controls)
    {
        Folder=folder;Cards=Array.AsReadOnly(cards.ToArray());Controls=controls;
    }
    internal IEnumerable<string> Files()=>new[]{"Sky","Rays","Orbit","Heading","Signature","Choose","Crest"}
        .Concat(Cards.SelectMany(c=>new[]{"Card"+c.Id,"Focus"+c.Id})).Select(file=>Folder+file+".png")
        .Concat(Controls==""?Array.Empty<string>():new[]{Controls});
}

/// <summary>Asset addresses are verified against the declaring package. Coordinates use a 1920×1080 map.</summary>
public sealed class WorldJourney
{
    public string Id {get;}
    public GuiText Title {get;}
    public GuiText Prologue {get;}
    public string Hero {get;}
    public GuiText HeroName {get;}
    public WorldGallery Gallery {get;}
    public string Avatar {get;}
    public string Atlas {get;}
    public WorldTrial Trial {get;}
    public WorldMagic Magic {get;}
    public WorldRelay Relay {get;}
    public WorldInterior Interior {get;}
    public string Foreground {get;}
    public string Gate {get;}
    public string SoundFolder {get;}
    public WorldGait Gait {get;}
    public int Vitality {get;}
    public IReadOnlyList<WorldSite> Sites {get;}
    public WorldJourney(string id,GuiText title,GuiText prologue,string hero,GuiText heroName,WorldGallery gallery,
        string avatar,string atlas,WorldTrial trial,WorldRelay relay,WorldInterior interior,
        string foreground,string gate,string soundFolder,WorldGait gait,int vitality,WorldMagic magic,IEnumerable<WorldSite> sites)
    {
        Id=id;Title=title;Prologue=prologue;Hero=hero;HeroName=heroName;
        Gallery=gallery;Avatar=avatar;Atlas=atlas;Trial=trial;Relay=relay;
        Interior=interior;Vitality=vitality;Magic=magic;
        Foreground=foreground;Gate=gate;SoundFolder=soundFolder;Gait=gait;
        Sites=Array.AsReadOnly(sites.ToArray());
    }
}
