using System;
using System.Linq;
using System.Collections.Generic;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Records;
using Aura.Core.Combat.Careers;
using Aura.Core.Presentation;

namespace Aura.Core.Records;

internal sealed class PickupFrame
{
    public string Key="",Label="",Resource="",Version="",Hash="";
    public long Remaining;

    internal bool Matches(PublishedResourceRef available)=>Resource==available.Id.ToString()&&
        Version==available.Version.ToString()&&Hash==available.Sha256;
}

internal sealed partial class AdventureRecordService
{
    private Action? detachInteractions;
    internal void BindInteractions(CareerRuleService careers,ChoiceRouter choices)
    {
        companions.Interaction=Companion;
        careers.ClaimChanged=Claim;
        choices.RecordCards=Selected;
        choices.RecordPickup=Pickup;
        detachInteractions=()=>{companions.Interaction=null;careers.ClaimChanged=null;choices.RecordCards=null;choices.RecordPickup=null;};
    }
    private void ReleaseInteractions()
    {
        detachInteractions?.Invoke();detachInteractions=null;
        DropInteractions(null,"SessionClosed");visiblePickups.Clear();
    }
    // Only immutable identities and observed values can outlive a battle. No continuation or actor is retained.
    private readonly List<(ScopeRef Scope,RecordObservation Value)> waitingInteractions=new();
    private readonly Dictionary<string,(ScopeRef Scope,string Label,string Image,long Due)> visiblePickups=new(StringComparer.Ordinal);
    private void ObserveInteraction(ScopeRef scope,RecordObservation value,bool ending=false)
    {
        if(closed||!captureEnabled||!Detailed||temporaryCapture||!core.HasLocalPlayer||(!scopes.IsLive(scope)&&!(ending&&battle.Equals(scope))))return;
        value.Player=core.LocalPlayer.Id;
        value.ObservedUtc=RecordJson.Stamp();
        value.PresentationMilliseconds=checked(originMilliseconds+Math.Max(0,clock.ElapsedMilliseconds-originTick));
        waitingInteractions.Add((scope,value));
        FlushInteractions();
    }
    private void FlushInteractions(RecordBook? delivered=null)
    {
        if(waitingInteractions.Count==0||!core.HasLocalPlayer)return;
        bool local=Authority;
        var book=local?active:delivered??replicaArchive;
        // The host's battle binding and the archive page may arrive in either order.
        waitingInteractions.RemoveAll(entry=>
        {
            var value=entry.Value;
            if(value.Player!=core.LocalPlayer.Id)return false;
            if(value.BattleId.Length==0)
            {
                if(local&&nativeOrigin&&active!=null&&battle.Equals(entry.Scope)&&battleId.Length!=0)
                {value.AdventureId=active.Header.Adventure;value.BattleId=battleId;}
                else if(!local&&replicaBattle.Equals(entry.Scope)&&projectedBattle.Length!=0)
                {value.AdventureId=projectedArchive;value.BattleId=projectedBattle;}
                else return false;
            }
            if(book==null||!local&&(currentPage==null||book.Head<currentPage.Head))return false;
            bool attached=false;
            Safe(()=>attached=book.TryAttachInteraction(value));
            return attached;
        });
    }
    private void DropInteractions(ScopeRef? scope,string reason)
    {
        int lost=waitingInteractions.RemoveAll(x=>scope==null||scope.Equals(x.Scope)&&x.Value.BattleId.Length==0);
        if(lost>0)Diag.For(log,"records.interaction-gap")?.Write(("count",lost),("reason",reason),("scope",scope?.InstanceId));
    }
    private void ForgetInteractions(ScopeRef scope)
    {
        FlushInteractions();
        DropInteractions(scope,"BattleIdentityUnavailable");
        foreach(var key in visiblePickups.Where(x=>scope.Equals(x.Value.Scope)).Select(x=>x.Key).ToArray())visiblePickups.Remove(key);
    }
    private void Companion(ScopeRef scope,string operation,string status,string source,string target,string owner,string controller,string executor,string unit)
    {
        ObserveInteraction(scope,new RecordObservation{Kind=RecordObservationKind.CompanionChange,OperationId=operation,StepId=status,
            Target=target,Source=source,Detail=status,CardInstance=unit,OriginalOwner=owner,Controller=controller,Executor=executor},
            status.StartsWith("Exit/",StringComparison.Ordinal));
    }
    private void Claim(ScopeRef scope,CareerShieldClaim claim)
    {
        string status=claim.Status.ToString();
        ObserveInteraction(scope,new RecordObservation{Kind=RecordObservationKind.ShieldClaim,OperationId=claim.Id,StepId=status,
            Target=claim.Target,Source=claim.Career,Detail=status,ShieldAfter=claim.ActualShield,Executor=claim.Beneficiary});
    }
    private void Selected(ScopeRef scope,string id,string title,string result,CardSelectionResult outcome)
    {
        string instances=outcome.OutcomeInstance??string.Join(",",outcome.Selected.Select(c=>c.InstanceId));
        string definitions=outcome.OutcomeDefinition??string.Join(",",outcome.Selected.Select(c=>c.NativeId));
        if(outcome.Cancelled&&outcome.OutcomeInstance!=null)result="Random";
        ObserveInteraction(scope,new RecordObservation{Kind=RecordObservationKind.CardSelection,OperationId=id,StepId=result,
            Target=outcome.OutcomeLabel??definitions,Source=title,Detail=result,CardInstance=instances,SelectedDefinitions=definitions});
    }
    private void Pickup(ScopeRef scope,string key,string label,string image,long due)
    {
        if(due==0)
        {
            if(!visiblePickups.TryGetValue(key,out var prior)||!prior.Scope.Equals(scope))return;
            visiblePickups.Remove(key);
        }
        else if(scopes.IsLive(scope))visiblePickups[key]=(scope,label,image,due);
        if(!battle.Equals(scope)||!PrivateComplete)return;
        ObserveMotion(session=>WritePickup(session,key,label,image,due));
    }
    private void RestorePickups(PresentationSession session)
    {
        foreach(var pair in visiblePickups)
            if(battle.Equals(pair.Value.Scope))WritePickup(session,pair.Key,pair.Value.Label,pair.Value.Image,pair.Value.Due);
    }
    private void WritePickup(PresentationSession session,string key,string label,string image,long due)
    {
            var frame=new PickupFrame{Key=key,Label=label,Resource=image,Remaining=due==0?-1:Math.Max(0,due-DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())};
            if(due!=0&&RecordContent!=null&&ResourceId.TryParse(image,out var id))
            {
                var result=RecordContent.ResourceStore.Active(id);
                if(result.IsSuccess){frame.Version=result.Value.Identity.Version.ToString();frame.Hash=result.Value.Identity.Sha256;}
            }
            session.Pickup(frame);
    }
    private sealed partial class PresentationSession
    {
        internal void Pickup(PickupFrame frame)=>Commit(new SceneCommit{Pickup=frame});
    }
}
