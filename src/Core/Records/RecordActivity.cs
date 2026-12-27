using System;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    private readonly List<ActivityWatch> activity=new();
    private sealed class ActivityWatch : IDisposable
    {
        internal readonly AdventureRecordService Service;
        internal readonly SessionAccess Access;
        internal readonly ScopeRef Scope;
        internal readonly OwnerRef Owner;
        internal readonly Action Changed;
        internal long Next;
        internal bool IncludeJourney;
        internal (RecordBook? Book,long Head,int Observations,string Battle,bool Temp,bool Recording) Stamp;
        internal RecordFact? Round;
        internal ActivityWatch(AdventureRecordService service,SessionAccess access,ScopeRef scope,OwnerRef owner,Action changed)
        {Service=service;Access=access;Scope=scope;Owner=owner;Changed=changed;}
        public void Dispose(){Service.activity.Remove(this);Access.RemoveCleanup(Dispose);}
    }

    private sealed partial class Api : IRecordActivityApi
    {
        public Result<ContributionSummary> ReadScore(string recordId,ContributionRange range,ContributionGroup group=ContributionGroup.Player)
            =>Query(owner=>Totals(owner,recordId,range,group,true));
        public Result<IDisposable> ObserveActivity(ScopeRef scope,OwnerRef owner,bool includeJourney,Action changed)
        {
            var valid=Perspective(scope,owner);
            if(!valid.IsSuccess)return Result<IDisposable>.Failure(valid.Error);
            if(scope.Kind is not (ScopeKind.Battle or ScopeKind.Adventure)||changed==null)
                return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"仅可观察当前冒险或战斗。");
            var watch=new ActivityWatch(service,access,scope,owner,changed){IncludeJourney=includeJourney};
            service.activity.Add(watch);access.OnClose(watch.Dispose);
            return Result<IDisposable>.Success(watch);
        }
    }

    private void PollActivity()
    {
        long now=clock.ElapsedMilliseconds;
        for(int i=activity.Count-1;i>=0;i--)
        {
            if(i>=activity.Count)continue;
            var w=activity[i];
            if(!w.Scope.Equals(w.Scope.Kind==ScopeKind.Battle?battle:adventure)||!w.Access.IsActive||
                !w.Access.HasLocalPlayer||!w.Owner.Equals(w.Access.LocalPlayer)){w.Dispose();continue;}
            var book=temporaryCapture&&temporaryBook!=null&&w.Scope.Equals(temporaryScope)?TemporaryRead():captureEnabled?active:null;
            if(w.Round==book?.LatestRound&&now<w.Next)continue;
            w.Next=now+160;
            var stamp=(book,book?.ScoreRevision??0,w.IncludeJourney?book?.JourneyRevision??0:0,battleId,temporaryCapture,captureEnabled);
            if(w.Stamp.Equals(stamp)&&w.Round==book?.LatestRound)continue;
            w.Stamp=stamp;w.Round=book?.LatestRound;
            try{using(ExecutionGuard.Restrict(w.Access))w.Changed();}
            catch(Exception ex){Diag.For(log,"records.listener-failed")?.Write(("provider",w.Access.Provider.Value),("reason",ex.GetBaseException()));}
        }
    }
}
