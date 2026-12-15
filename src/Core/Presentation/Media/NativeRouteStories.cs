using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    private readonly Dictionary<(string Provider,string Mode,string Event),HashSet<SessionAccess>> routes=new();
    internal bool HasRouteStorySubject(string subject)=>routes.Keys.Any(k=>k.Event==subject);
    private readonly List<RoutePlayback> openRoutes=new();
    private readonly Dictionary<(ScopeRef Scope,string Room,long Epoch,string Operation),HashSet<string>> routeReleases=new();
    private readonly HashSet<(ScopeRef Scope,string Room,long Epoch,string Operation)> originalRouteReleases=new();
    private Result<Unit> RegisterRouteStory(SessionAccess actor,string mode,string subject)
    {
        var allowed=actor.CheckControl();if(!allowed.IsSuccess)return allowed;
        if(!Id(mode)||!Name(subject)||subject=="*")return Fail<Unit>(CoreErrorCode.InvalidInput,"剧情模式或原事件身份无效。");
        var key=(actor.Provider.Value,mode,subject);
        if(!routes.TryGetValue(key,out var group))routes[key]=group=new HashSet<SessionAccess>();
        if(group.Add(actor))actor.OnClose(()=>{if(group.Remove(actor)&&group.Count==0)routes.Remove(key);});
        return Ok();
    }
    internal sealed class RoutePlayback
    {
        internal string Room="",Operation="",Subject="",Player="",Save="",Page="";internal long Epoch;internal ScopeRef Scope;
        internal Func<bool> Original=null!;internal Func<string> ReadSave=null!;internal Action? Next;
        internal bool Released,Consumed,Started;
        internal void Continue(Action next)
        {
            if(Consumed||!Original()||Save.Length>0&&ReadSave()!=Save)return;
            if(!Released){Next??=next;return;}
            Consumed=true;Next=null;next();
        }
    }
    internal RoutePlayback? EnterRouteStory(ScopeRef scope,string provider,string mode,string subject,Func<string> readSave,int chapter,int position,Func<bool> original)
    {
        if(!routes.ContainsKey((provider,mode,subject))||!owner.HasLocalPlayer||!scopes.IsLive(scope))return null;
        var room=network.CurrentMembership;
        var gate=new RoutePlayback{Scope=scope,Subject=subject,Player=owner.LocalPlayer.Id,Room=room.RoomId,Epoch=room.Generation,
            Page=Key(provider,mode,subject,chapter.ToString(),position.ToString()),ReadSave=readSave,Original=original};
        openRoutes.Add(gate);StartRoute(gate);return gate;
    }
    private void StartRoute(RoutePlayback gate)
    {
        if(gate.Started)return;
        var room=network.CurrentMembership;
        if(gate.Room!=room.RoomId||gate.Epoch!=room.Generation)return;
        string save=gate.ReadSave();
        if(string.IsNullOrEmpty(save))return;
        gate.Save=save;gate.Operation="mode-page/"+Key(save,gate.Page);gate.Started=true;
        if(!room.Connected||room.IsHost)
        {
            var names=RouteStoryAssets(gate.Scope,gate.Subject).Select(a=>a.Id).Distinct(StringComparer.Ordinal).Take(12).ToArray();
            var started=Begin(owner,new PresentationRequest(gate.Scope,PresentationSlot.RouteStory,gate.Subject,gate.Operation,"route-story",PresentationAudience.Unified,
                names,StoryRelease.AfterAudienceFinishes),true);
            if(!started.IsSuccess){ReleaseRoute(gate,started.Error.Code.ToString());return;}
            gate.Released=started.Value.StoryReleased;
        }
    }
    private Asset[] RouteStoryAssets(ScopeRef scope,string subject,IReadOnlyList<string>? requested=null)
    {
        var eligible=Entries(PresentationSlot.RouteStory,subject)
            .Where(d=>SuggestedFor(d,subject))
            .OrderByDescending(d=>d.Spec.Subject==subject)
            .ThenByDescending(d=>d.Spec.Priority)
            .ThenBy(d=>d.Id,StringComparer.Ordinal)
            .ToArray();
        var ids=requested!=null&&requested.Count>0
            ?requested.Where(id=>eligible.Any(d=>d.Id==id))
            :DefaultIds(PresentationSlot.RouteStory,subject,eligible.Select(d=>d.Id));
        var list=new List<Asset>();
        foreach(string id in ids.Distinct(StringComparer.Ordinal))
        {
            if(!definitions.TryGetValue(id,out var spec))continue;
            foreach(string resource in PlaybackOrder(spec.Spec,"route-story",id))
            {
                var found=Resolve(PresentationSlot.RouteStory,id,resource,spec.Spec.Seconds,scope,subject);
                if(found.IsSuccess){found.Value.OrderedFallbacks=spec.Spec.OrderedFallbacks;list.Add(found.Value);}
            }
        }
        return list.Take(12).ToArray();
    }
    private void ReleaseRoute(RoutePlayback gate,string reason)
    {
        gate.Released=true;var room=network.CurrentMembership;
        if(room.Connected&&room.IsHost)
        {
            routeReleases[(gate.Scope,gate.Room,gate.Epoch,gate.Operation)]=new HashSet<string>(room.Members,StringComparer.Ordinal);
            dirty=true;
        }
        Diag.For(log, "presentation.route-released")?.Write(("operation", gate.Operation), ("reason", reason));
    }
    private void CloseRoutes(ScopeRef scope)
    {
        foreach(var item in routeReleases.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())routeReleases.Remove(item);
        originalRouteReleases.RemoveWhere(k=>k.Scope.Equals(scope));
        foreach(var gate in openRoutes.Where(r=>r.Scope.Equals(scope)).ToArray()){gate.Next=null;openRoutes.Remove(gate);}
    }
    private void ContinueRouteStories()
    {
        foreach(var gate in openRoutes.ToArray())
        {
            if(!owner.HasLocalPlayer||owner.LocalPlayer.Id!=gate.Player||!scopes.IsLive(gate.Scope)||!gate.Original()||
                gate.Save.Length>0&&gate.ReadSave()!=gate.Save)
            {gate.Next=null;openRoutes.Remove(gate);continue;}
            if(!gate.Released)
            {
                StartRoute(gate);
                var room=network.CurrentMembership;
                var playback=jobs.Values.FirstOrDefault(j=>j.Scope.Equals(gate.Scope)&&j.Request.Operation==gate.Operation&&j.Request.Step=="route-story"&&
                    j.Request.Subject==gate.Subject&&j.Request.Audience==PresentationAudience.Unified&&
                    (j.Room.Length==0||j.Room==gate.Room&&j.RoomGeneration==gate.Epoch));
                bool lost=gate.Room!=room.RoomId||gate.Epoch!=room.Generation;
                gate.Released=gate.Released||playback?.Released==true||lost||originalRouteReleases.Contains((gate.Scope,gate.Room,gate.Epoch,gate.Operation));
                if(lost)Diag.For(log, "presentation.route-released")?.Write(("operation", gate.Operation), ("reason", "original-membership-ended"));
            }
            if(gate.Released)
            {
                openRoutes.Remove(gate);
                if(gate.Next is Action next)gate.Continue(next);
            }
        }
    }
}
