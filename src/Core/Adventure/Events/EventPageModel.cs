using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Events;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Adventure.Events
{
    internal sealed class EventPageModel
    {
        internal readonly string Id, Definition, TeamEvent;
        internal readonly ScopeRef Adventure, Interaction;
        internal readonly OwnerRef Owner;
        internal readonly HashSet<int> NativeBranches;
        internal List<EventOption> Options { get; private set; }
        internal EventDecisionSpec Decision { get; private set; } = new EventDecisionSpec();
        internal EmptyEventAction? OnEmpty { get; private set; }
        internal string? EmptyArgument { get; private set; }
        internal long Version { get; private set; } = 1;
        internal bool Submitted;
        internal bool RestoreEntry;
        internal string Save = "";
        // Only this live page can vouch for the effects of these completed steps.
        internal readonly HashSet<string> Continued = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<(string Id,int Index)> exits = new HashSet<(string,int)>();
        internal string ClickIntent() => "ui/"+Id+"/choice/"+Guid.NewGuid().ToString("N");
        internal void CaptureExits(Func<EventOption,bool> isExit)
        {
            foreach(var option in Options.Where(isExit))
                if(option.NativeIndex is int index)exits.Add((option.Id,index));
        }
        internal bool SupportsContinuation => exits.Count!=0;
        internal bool HasExit => Decision.Kind==EventDecision.Personal&&Options.Any(IsExit);
        internal bool IsExit(EventOption option) => option.NativeIndex is int index&&exits.Contains((option.Id,index))&&
            option.DisabledReason==null&&option.Gold==0&&option.Branch==null;
        internal void Continue(string operation)
        {
            Continued.Add(operation);
            Version++;
            Submitted=false;
        }
        internal void LockBranch(int index) => Disable(o=>o.NativeIndex==index,"原生选项已锁定");
        internal void LimitToExit() => Disable(o=>!IsExit(o),"上次选择已记录，请选择离开");
        private void Disable(Func<EventOption,bool> match,string reason)
        {
            bool changed=false;
            for(int i=0;i<Options.Count;i++)
            {
                var o=Options[i];
                if(o.DisabledReason!=null||!match(o))continue;
                Options[i]=new EventOption(o.Id,o.Label,o.Branch,o.Gold,reason,o.NativeIndex);
                changed=true;
            }
            if(changed)Version++;
        }
        private string? lastVote;
        private long voteSequence;
        internal string VoteIntent(string option)
        {
            if(lastVote!=option){lastVote=option;voteSequence++;}
            return "vote/"+Id+"/"+voteSequence;
        }
        internal EventPage Snapshot() => new EventPage(Adventure,Interaction,Id,Definition,Owner,new Revision(Version),Decision,Options);
        internal void BlockEmpty(string reason){OnEmpty=EmptyEventAction.Block;EmptyArgument=reason;}

        internal EventPageModel(string id,string definition,ScopeRef parent,ScopeRef page,OwnerRef owner,
            IEnumerable<EventOption> original,IEnumerable<int> availableBranches)
        {Id=id;int last=id.LastIndexOf('/');TeamEvent=last<0?id:id.Substring(0,last);Definition=definition;Adventure=parent;Interaction=page;Owner=owner;Options=original.ToList();NativeBranches=new HashSet<int>(availableBranches);}

        internal Result<Unit> Apply(string provider,IEnumerable<EventChanges> contributions,Func<string,bool> branchExists)
        {
            var next=new List<EventOption>(Options);var decision=Decision;var empty=OnEmpty;string? argument=EmptyArgument;
            bool changed=false;
            foreach(var change in contributions)
            {
                changed|=change.Decision!=null||change.OnEmpty.HasValue||change.Edits.Count!=0;
                if(change.Decision!=null)
                {
                    if(!Enum.IsDefined(typeof(EventDecision),change.Decision.Kind) || change.Decision.Kind==EventDecision.DesignatedMember&&string.IsNullOrWhiteSpace(change.Decision.Member))
                        return Fail("A designated team decision needs a concrete player.");
                    decision=change.Decision;
                }
                if(change.OnEmpty.HasValue) {empty=change.OnEmpty;argument=change.EmptyBranchOrReason;}
                foreach(var edit in change.Edits)
                {
                    if(edit==null)return Fail("Missing event option edit.");
                    int index=next.FindIndex(x=>x.Id==edit.Id);
                    switch(edit.Kind)
                    {
                        case EventEditKind.Clear: next.Clear();break;
                        case EventEditKind.Remove:
                            if(index<0)return Fail("Unknown event option: "+edit.Id);next.RemoveAt(index);break;
                        case EventEditKind.Add: case EventEditKind.Replace:
                            var item=edit.Option;
                            if(item==null || string.IsNullOrWhiteSpace(item.Id)||string.IsNullOrWhiteSpace(item.Label)||item.Gold<0||
                                (item.NativeIndex.HasValue ? !NativeBranches.Contains(item.NativeIndex.Value)||item.Branch!=null : string.IsNullOrWhiteSpace(item.Branch)||!branchExists(item.Branch!)))
                                return Fail("Option has an invalid native branch, cost or label.");
                            if(edit.Kind==EventEditKind.Add)
                            {
                                if(!item.Id.StartsWith(provider+"/",StringComparison.Ordinal)||next.Any(x=>x.Id==item.Id))return Fail("New options need a unique provider-owned ID.");
                            }
                            else {if(index<0||item.Id!=edit.Id)return Fail("A replacement must keep the original option ID.");next.RemoveAt(index);}
                            int position=edit.Position??(edit.Kind==EventEditKind.Add?next.Count:index);
                            if(position<0||position>next.Count)return Fail("Option position is outside this page.");next.Insert(position,item);break;
                        default:return Fail("Unknown edit.");
                    }
                }
            }
            if(next.Count==0 && (!empty.HasValue || empty==EmptyEventAction.Block&&string.IsNullOrWhiteSpace(argument) ||
                empty==EmptyEventAction.Branch&&(string.IsNullOrWhiteSpace(argument)||!branchExists(argument!))))return Fail("An explicitly empty event requires a valid exit or a reason to block.");
            if(changed){Options=next;Decision=decision;OnEmpty=empty;EmptyArgument=argument;Version++;}
            return Result<Unit>.Success(Unit.Value);
        }
        private static Result<Unit> Fail(string reason)=>Result<Unit>.Failure(CoreErrorCode.InvalidInput,reason);
    }

    internal sealed class EventBallot
    {
        private readonly Dictionary<string,string> votes=new Dictionary<string,string>(StringComparer.Ordinal);
        internal string? Winner { get; private set; }
        internal Result<Unit> Check(EventDecisionSpec rule,string host,IReadOnlyList<string> members,string player,string option)
        {
            if(!members.Contains(player,StringComparer.Ordinal) || rule.Kind==EventDecision.Host&&player!=host || rule.Kind==EventDecision.DesignatedMember&&player!=rule.Member)
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"This member cannot decide the current event.");
            return Winner!=null&&Winner!=option?Result<Unit>.Failure(CoreErrorCode.Conflict,"The host already committed another branch."):Result<Unit>.Success(Unit.Value);
        }
        internal Result<string?> Vote(EventDecisionSpec rule,string host,IReadOnlyList<string> members,string player,string option)
        {
            var ready=Check(rule,host,members,player,option);if(!ready.IsSuccess)return Result<string?>.Failure(ready.Error);
            if(Winner!=null)return Result<string?>.Success(Winner);
            votes[player]=option;
            return Result<string?>.Success(Resolve(rule,host,members));
        }
        internal string? Resolve(EventDecisionSpec rule,string host,IReadOnlyList<string> members)
        {
            if(Winner!=null||members.Count==0)return Winner;
            if(rule.Kind==EventDecision.Host||rule.Kind==EventDecision.DesignatedMember)
            {string? voter=rule.Kind==EventDecision.Host?host:rule.Member;if(voter!=null&&members.Contains(voter)&&votes.TryGetValue(voter,out var selected))Winner=selected;return Winner;}
            int required=rule.Kind==EventDecision.Unanimous?members.Count:members.Count/2+1;
            var majority=votes.Where(p=>members.Contains(p.Key,StringComparer.Ordinal)).GroupBy(p=>p.Value,StringComparer.Ordinal).FirstOrDefault(g=>g.Count()>=required);
            if(majority!=null)Winner=majority.Key;
            return Winner;
        }
    }
}
