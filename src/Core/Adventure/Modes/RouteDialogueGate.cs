using System;
using System.Collections.Generic;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class AdventureModeService
{
    private sealed class EventCue
    {
        internal ModePlan Plan=null!;
        internal ScopeRef Scope;
        internal string Scene="",Save="";
        internal OpeningStory Spec=null!;
        internal Func<bool> Original=null!;
        internal Action Resume=null!,Restore=null!;
        internal bool Released,Waiting;
        internal long Generation=-1;
    }
    private EventCue? eventCue;
    // Keep the last completed entry while an exit dialogue is active. A delayed
    // peer must still be able to release its event body and click Continue.
    private readonly Dictionary<string,StorySession> completedEntry=new(StringComparer.Ordinal);
    private long nextCueQuery;
    internal static string CueScene(ModePlan plan,FixedRouteNode node,bool after)
    {
        // Preserve the original per-player acknowledgement when moving the
        // opening from preparation to the first event of an existing run.
        if(!after&&node.Chapter==0&&node.Position==0&&plan.Spec.Preparation?.Story==null)return "";
        return node.Chapter+"/"+node.Position+"/"+node.Content+(after?"/after":"/before");
    }
    private ModePlan? StoryPlan(ScopeRef scope)=>eventCue is {} cue&&cue.Scope.Equals(scope)&&cue.Save==Save&&
        scope.Equals(ActiveScope)&&scopes.IsLive(scope)&&!Leaving?cue.Plan:OpeningMode(scope);
    private OpeningStory? CurrentStory(ModePlan? plan)=>eventCue is {} cue&&cue.Plan.ModeId==plan?.ModeId&&cue.Save==Save
        ?cue.Spec:FirstMap?plan?.Spec.Preparation?.Story:null;
    internal void BeginCue(ModePlan plan,FixedRouteNode node,bool after,OpeningStory spec,Func<bool> original,Action resume,Action restore)
    {
        CancelCue();
        if(!after)completedEntry.Clear();
        eventCue=new EventCue{Plan=plan,Scope=ActiveScope,Save=Save,Spec=spec,Original=original,Resume=resume,Restore=restore,
            Scene=CueScene(plan,node,after)};
        nextOpeningPoll=nextCueQuery=0;
        if(IsRemote)ReceiveOpeningStory(ActiveScope);
        else transport?.ProjectionsChanged();
    }
    internal void CancelCue()
    {
        if(eventCue==null)return;
        var old=eventCue;eventCue=null;
        native?.ReleaseOpeningStoryPage();
        answeredStory=null;storyTicket=null;retryStory=TimeSpan.MinValue;
        if(!old.Released)old.Restore();
    }
    private void PollCue(ScopeRef scope,EventCue cue)
    {
        if(!cue.Scope.Equals(scope)||cue.Save!=Save||!cue.Original()||Leaving||!scopes.IsLive(scope))
        {CancelCue();return;}
        if(cue.Released||!host.HasLocalPlayer||string.IsNullOrEmpty(Save)||RoleTable.Instance?.Id!=LocalMember)return;
        PollOpeningStory(scope,cue.Plan);
        if(!ReferenceEquals(cue,eventCue)||!cue.Original())return;
        long generation=transport!.CurrentMembership.Generation;
        if(host.IsAuthority&&cue.Generation!=generation){cue.Generation=generation;transport.ProjectionsChanged();}
        if(!StoryGroupReady(cue.Plan))
        {
            if(IsRemote&&OpeningNow>=nextCueQuery)
            {nextCueQuery=OpeningAfter(2);transport.RequestProjection(OpeningChannel,scope);}
            if(!cue.Waiting&&ReadStory(cue.Plan,LocalMember)?.Finished==true)
            {cue.Waiting=true;Witch.UI.UIManager.Instance?.ShowTip("等待其他玩家读完对话。");}
            return;
        }
        if(host.IsAuthority)
        {
            foreach(var member in Members())if(ReadStory(cue.Plan,member) is {} session)completedEntry[member]=session;
            transport.ProjectionsChanged();
        }
        cue.Released=true;
        cue.Restore();
        cue.Resume();
    }
    private void ProjectCompletedCue(string member,IDictionary<string,string> data)
    {
        if(!completedEntry.TryGetValue(member,out var last)||last.Save!=Save||!last.Finished)return;
        var room=transport!.CurrentMembership;
        data["previousStory"]=JsonConvert.SerializeObject(new StoryProjection{Room=room.RoomId,Generation=room.Generation,Own=last,AllFinished=true});
    }
}
