using System;
using System.Linq;
using System.Collections.Generic;
using Aura.Core.Api.Adventure.Worlds;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;

namespace Aura.Core.Adventure.Worlds;

internal sealed class WorldCatalog
{
    internal readonly NetworkActionService Network;
    private readonly Func<string,string,byte[]> read;
    private readonly string root;
    internal WorldJourney? Definition {get;private set;}
    internal SessionAccess? Owner {get;private set;}
    internal Func<AdventureSaveSummary,Modes.SaveCommand,Result<Unit>>? RequestSave;
    internal WorldCatalog(string dataRoot,NetworkActionService service,Func<string,string,byte[]> assets)
    { root=dataRoot;Network=service;read=assets; }
    internal IWorldJourneyApi Bind(SessionAccess access)=>new Binding(this,access);
    internal byte[] Art(string path)
    {
        var d=Definition;
        if(Owner?.IsActive!=true||d==null||!Assets(d).Contains(path))throw new InvalidOperationException("World art unavailable");
        return read(Owner.Provider.Value,path);
    }
    internal byte[] Sound(WorldCue cue)
    {
        if(Owner?.IsActive!=true||Definition==null||!Enum.IsDefined(typeof(WorldCue),cue))
            throw new InvalidOperationException("World sound unavailable");
        return read(Owner.Provider.Value,Definition.SoundFolder+cue+".wav");
    }
    private static IEnumerable<string> Assets(WorldJourney d)=>new[]{d.Gate,d.Atlas,d.Avatar,d.Trial.EnemyArt,
        d.Interior.Background,d.Foreground,d.Magic.Book,d.Magic.Cards,d.Magic.Seal,d.Gait.Side.Atlas,d.Gait.Front.Atlas,d.Gait.Back.Atlas,d.Gait.Cast.Atlas}
            .Concat(d.Gait.Clips.Values.Select(clip=>clip.Atlas)).Concat(d.Sites.SelectMany(s=>s.Horizon==""
            ?new[]{s.Background}:new[]{s.Background,s.Horizon,s.Street}))
            .Concat(d.Sites.Where(s=>s.Restored!="").Select(s=>s.Restored))
            .Concat(d.Sites.Where(s=>s.Lantern!="").Select(s=>s.Lantern)).Concat(d.Magic.Leaves.Select(l=>l.Scene)).Concat(d.Gallery.Files());
    internal WorldStore Storage(string player)=>new(root,Owner!.Provider.Value,Definition!,player);
    internal static bool Valid(WorldJourney j)
    {
        static bool Id(string value)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=48&&value.All(c=>char.IsLetterOrDigit(c)||c=='_');
        if(j==null||!Id(j.Id)||!Id(j.Hero)||j.Title==null||j.Prologue==null||j.HeroName==null||
           j.Gallery==null||string.IsNullOrEmpty(j.Gallery.Folder)||!j.Gallery.Folder.EndsWith("/",StringComparison.Ordinal)||
           j.Gallery.Cards.Count!=4||j.Gallery.Cards.Any(c=>!Id(c.Id)||c.Name==null)||
           j.Gallery.Cards.Select(c=>c.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=4||
           !j.Gallery.Cards.Any(c=>c.Id==j.Hero)||
           j.Interior?.Name==null||j.Interior.Description==null||j.Interior.Enter==null||j.Interior.Leave==null||
           j.Relay?.Action==null||j.Relay.Completed==null||j.Relay.Result==null||j.Relay.Hours is <0 or >48||j.Relay.Reward is <0 or >999||
           j.Trial?.Opponent==null||j.Trial.FirstWin==null||j.Trial.Hours is <0 or >48||j.Trial.Cover is <0 or >999||
           j.Trial.Damage.Count is <1 or >64||j.Trial.Damage.Any(hit=>hit is <0 or >9999)||
           j.Vitality is <1 or >999||j.Trial.Resistance is <1 or >9999||j.Trial.Reward is <0 or >999||
           j.Sites.Count is <1 or >12)return false;
        if(string.IsNullOrEmpty(j.SoundFolder)||!j.SoundFolder.StartsWith("Resources/Audio/",StringComparison.Ordinal)||
           !j.SoundFolder.EndsWith("/",StringComparison.Ordinal)||j.SoundFolder.Contains("..")||j.SoundFolder.Contains('\\'))return false;
        var magic=j.Magic;
        if(magic==null||magic.ExecutionMs is <1500 or >15000||magic.EchoRadius is <40 or >400||
           magic.Resonance is <1 or >100||magic.Spells.Count!=6||magic.Leaves.Count!=3||
           magic.Spells.Any(s=>s==null||!Id(s.Id)||s.Name==null||s.Help==null||s.Strength is <1 or >100||
               !Enum.IsDefined(typeof(WorldArt),s.Effect)||!Enum.IsDefined(typeof(WorldUnlock),s.Unlock))||
           magic.Spells.Take(3).Any(s=>s.Unlock!=WorldUnlock.Known)||
           magic.Spells.Skip(3).Any(s=>s.Unlock==WorldUnlock.Known||s.Item==null||s.Memory==null)||magic.Spells.Select(s=>s.Id).Distinct().Count()!=6||
           magic.Spells.Select(s=>s.Effect).Distinct().Count()!=6||
           magic.Leaves.Any(s=>s==null||!Id(s.Id)||s.Name==null||s.Help==null||s.Strength is <0 or >100||
               !Enum.IsDefined(typeof(WorldFold),s.Effect)||!Enum.IsDefined(typeof(WorldUnlock),s.Unlock))||
           magic.Leaves.Select(s=>s.Id).Distinct().Count()!=3||magic.Leaves.Select(s=>s.Effect).Distinct().Count()!=3)
            return false;
        var known=new HashSet<string>(StringComparer.Ordinal);
        foreach(var s in j.Sites)
        {
            if(s==null||!Id(s.Id)||s.Title==null||s.Description==null||s.X is <170 or >1750||s.Y is <160 or >882||
                s.Hours is <0 or >48||s.ApproachX is <25 or >975||s.ApproachY is <0 or >1000||s.FloorDepth is <60 or >460||
                s.Lantern!=""&&(s.LanternX is <100 or >900||s.LanternY is <200 or >800||s.InReach(s.LanternX,s.LanternY))||
                (s.Horizon=="")!=(s.Street=="")||!Enum.IsDefined(typeof(WorldSiteKind),s.Kind)||
                s.Requires!=""&&!known.Contains(s.Requires)||!known.Add(s.Id))return false;
        }
        return j.Sites.Any(s=>s.Kind==WorldSiteKind.Town&&s.Requires=="")&&j.Gait?.Valid==true&&Assets(j)
            .All(p=>!string.IsNullOrEmpty(p)&&p.EndsWith(".png",StringComparison.Ordinal)&&
                (p.StartsWith("Resources/",StringComparison.Ordinal)||p.StartsWith("ModResource/",StringComparison.Ordinal))&&
                !p.Contains("..")&&!p.Contains('\\'));
    }
    private sealed class Binding:IWorldJourneyApi
    {
        private readonly WorldCatalog catalog;
        private readonly SessionAccess access;
        internal Binding(WorldCatalog catalog,SessionAccess owner){this.catalog=catalog;access=owner;}
        public Result<Unit> Register(WorldJourney journey)
        {
            var auth=access.CheckContentControl();
            if(!auth.IsSuccess)return auth;
            if(!Valid(journey))return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Invalid world journey");
            if(catalog.Owner!=null)
                return catalog.Owner==access&&ReferenceEquals(catalog.Definition,journey)?Result<Unit>.Success(Unit.Value):
                    Result<Unit>.Failure(CoreErrorCode.Conflict,"House gate already assigned");
            catalog.Definition=journey;catalog.Owner=access;
            access.OnClose(()=>{if(catalog.Owner==access){catalog.Owner=null;catalog.Definition=null;}});
            return Result<Unit>.Success(Unit.Value);
        }
    }
}
