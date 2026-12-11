using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;

namespace Aura.Core.Presentation.Media
{
    internal sealed partial class MediaService
    {
        private sealed class Continuation
        {
            internal string Id="",Signature="",Reason="";internal SessionAccess Owner=null!;internal Playback Playback=null!;
            internal Func<Result<OperationId>>? Submit;internal OperationId? Operation;internal PresentationStepStatus Status;
            internal PresentationContinuation Read()=>new PresentationContinuation(Id,Status,Operation,Reason);
        }
        private readonly Dictionary<string,Continuation> continuations=new Dictionary<string,Continuation>(StringComparer.Ordinal);
        private Result<PresentationContinuation> EnqueueStory<T>(SessionAccess issuer,string playbackId,ActionRequest<T> request)
        {
            var guard=issuer.CheckControl();if(!guard.IsSuccess)return Result<PresentationContinuation>.Failure(guard.Error);
            if(!issuer.HasLocalPlayer||request==null||!Name(request.Kind)||!Name(request.IntentId)||!jobs.TryGetValue(playbackId??"",out var job)||
                !job.Scope.Equals(request.Scope)||job.Owner!=issuer.Provider.Value+"/"+issuer.Module.Value||job.Player!=issuer.LocalPlayer.Id||
                !request.Actor.Equals(issuer.LocalPlayer)||job.Replica||job.Request.Preview)
                return Fail<PresentationContinuation>(CoreErrorCode.NotAuthorized,"剧情续步必须由原演出模块在本机原作用域提交。");
            string body,signature;
            try
            {
                body=JsonConvert.SerializeObject(request.Payload,Formatting.None);
                if(body.Length>16384)return Fail<PresentationContinuation>(CoreErrorCode.InvalidInput,"剧情续步负载过大。");
                signature=Key(request.Kind,typeof(T).FullName??typeof(T).Name,request.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    request.Target??"",body,JsonConvert.SerializeObject(request.ExpectedRevisions?.OrderBy(p=>p.Key,StringComparer.Ordinal)));
            }
            catch(JsonException ex){return Fail<PresentationContinuation>(CoreErrorCode.InvalidInput,ex.Message);}
            string id=Key(job.Id,request.IntentId);
            if(continuations.TryGetValue(id,out var old))return old.Signature==signature?Result<PresentationContinuation>.Success(old.Read()):
                Fail<PresentationContinuation>(CoreErrorCode.Conflict,"原演出续步已登记不同负载。");
            var row=new Continuation{Id=id,Signature=signature,Owner=issuer,Playback=job,Status=PresentationStepStatus.Waiting};
            var api=operations.Bind(issuer);
            row.Submit=()=>api.SubmitAction(new ActionRequest<T>(job.Scope,"media-story/"+id,request.Actor,request.Kind,
                JsonConvert.DeserializeObject<T>(body)!,request.ExpectedRevisions,request.Version,request.Target));
            continuations[id]=row;return Result<PresentationContinuation>.Success(row.Read());
        }
        private void ContinueStories()
        {
            foreach(var row in continuations.Values.Where(s=>s.Submit!=null).ToArray())
            {
                var job=row.Playback;
                if(!row.Owner.IsActive||!Local(job)||job.Room.Length>0&&(network.CurrentMembership.RoomId!=job.Room||network.CurrentMembership.Generation!=job.RoomGeneration))
                {row.Status=PresentationStepStatus.Cancelled;row.Reason="原玩家、房间或作用域已经结束。";row.Submit=null;continue;}
                if(!job.Released)continue;
                var action=row.Submit;row.Submit=null;
                try
                {
                    var result=action!();
                    if(result.IsSuccess){row.Status=PresentationStepStatus.Submitted;row.Operation=result.Value;}
                    else{row.Status=PresentationStepStatus.Failed;row.Reason=result.Error.Message;}
                }
                catch(Exception ex){row.Status=PresentationStepStatus.Failed;row.Reason=ex.GetBaseException().Message;}
                Diag.For(log, "presentation.story-step")?.Write(("id", row.Id), ("operation", row.Operation), ("status", row.Status));
            }
        }
    }
}
