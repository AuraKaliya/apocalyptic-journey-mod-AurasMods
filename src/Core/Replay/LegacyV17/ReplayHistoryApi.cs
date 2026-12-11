using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Core.Hosting.Modules;
using Aura.Core.Replay.LegacyV17;

namespace Aura.Core.Replay;

internal sealed partial class ReplayService
{
    private sealed partial class Api
    {
        private HistoryWork? historyWork;

        private sealed class HistoryWork : IDisposable
        {
            internal readonly CancellationTokenSource Stop=new();
            internal readonly string Owner;
            internal Task Background=Task.CompletedTask;
            internal Action? Deliver;
            private Action? cleanup;
            internal HistoryWork(string owner,Action? cleanup){Owner=owner;this.cleanup=cleanup;}
            internal void Release()=>Interlocked.Exchange(ref cleanup,null)?.Invoke();
            public void Dispose(){Deliver=null;Stop.Cancel();Release();}
        }
        private Result<IDisposable> BeginHistory<T,R>(Func<T> read,Func<T,R> publish,Action<Result<R>> completed,Action? cleanup=null)
        {
            var guard=access.CheckControl();if(!guard.IsSuccess)return Result<IDisposable>.Failure(guard.Error);
            if(completed==null)return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"缺少旧回放读取完成通知。");
            if(!access.HasLocalPlayer)return Result<IDisposable>.Failure(CoreErrorCode.NotAuthorized,"当前没有已认证的本人存档。");
            if(historyWork!=null)return Result<IDisposable>.Failure(CoreErrorCode.Conflict,"上一份旧记录读取尚在结束。");
            var work=new HistoryWork(access.LocalPlayer.Id,cleanup);
            var task=Task.Run(()=>V17ReadCancellation.Read(work.Stop.Token,read));
            work.Background=task;
            // Observe errors even when the module closes before another host tick.
            task.ContinueWith(failed=>{var ignored=failed.Exception;},CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted|TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
            work.Deliver=()=>
            {
                Result<R> result;
                try{result=Result<R>.Success(publish(task.GetAwaiter().GetResult()));}
                catch(Exception e)
                {
                    Diag.For(service.log, "replay.v17-read-failed")?.Write(("reason", e.GetBaseException()));
                    result=Result<R>.Failure(e is UnauthorizedAccessException?CoreErrorCode.NotAuthorized:CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);
                }
                try{using(ExecutionGuard.Restrict(access))completed(result);}
                catch(Exception e){Diag.For(service.log, "replay.v17-listener-failed")?.Write(("reason", e.GetBaseException()));}
            };
            historyWork=work;return Result<IDisposable>.Success(work);
        }
        private void PollHistory()
        {
            var work=historyWork;if(work==null)return;
            if(!access.IsActive||!access.HasLocalPlayer||access.LocalPlayer.Id!=work.Owner){work.Dispose();history=null;}
            if(!work.Background.IsCompleted)return;
            historyWork=null;var deliver=work.Deliver;work.Deliver=null;
            try{deliver?.Invoke();}finally{work.Release();}
        }
        public Result<IDisposable> ListV17(Action<Result<HistoricalReplayList>> completed)
        {
            var guard=access.CheckControl();if(!guard.IsSuccess)return Result<IDisposable>.Failure(guard.Error);
            if(!access.HasLocalPlayer)return Result<IDisposable>.Failure(CoreErrorCode.NotAuthorized,"当前没有已认证的本人存档。");
            var next=new V17Library(service.dataRoot,UnityEngine.Application.dataPath);string owner=access.LocalPlayer.Id;
            return BeginHistory(()=>next.List(owner),rows=>{history=next;return rows;},completed);
        }
        public Result<IDisposable> OpenV17(HistoricalReplay original,Action<Result<PlaybackSession>> completed)
        {
            var guard=access.CheckControl();if(!guard.IsSuccess)return Result<IDisposable>.Failure(guard.Error);
            if(!access.HasLocalPlayer||original==null||original.Perspective!=access.LocalPlayer.Id)
                return Result<IDisposable>.Failure(CoreErrorCode.NotAuthorized,"仅可打开本人固定视角的旧回放。");
            var catalogue=history;if(catalogue==null)return Result<IDisposable>.Failure(CoreErrorCode.StaleRevision,"请先读取本人旧回放目录。");
            return BeginHistory(()=>new V17Timeline(catalogue.Read(original,original.Perspective),original.DocumentRoot),historyView=>
            {
                var local=Array.Empty<RecordObservation>();
                var visual=new ReplaySceneTrack(historyView.Record,local,historyView.ReadAsset,historyView);
                var player=new Player(historyView.Timeline,local,visual){Historical=historyView};
                var session=historyView.Timeline.Session;players.Add(session,player);
                Diag.For(service.log, "replay.v17-open")?.Write(
                    ("record", original.RecordId), ("root", original.DocumentRoot), ("player", original.Perspective),
                    ("source", original.Source));
                return session;
            },completed);
        }
        public Result<IReadOnlyList<HistoricalReplayAsset>> GetV17Assets(PlaybackSession session)
        {
            var live=Find(session);if(!live.IsSuccess)return Result<IReadOnlyList<HistoricalReplayAsset>>.Failure(live.Error);
            return live.Value.Historical is V17Timeline doc?Result<IReadOnlyList<HistoricalReplayAsset>>.Success(doc.Assets):
                Result<IReadOnlyList<HistoricalReplayAsset>>.Failure(CoreErrorCode.InvalidInput,"该会话不属于 V17 回放。");
        }
        public Result<byte[]> ReadV17Asset(PlaybackSession session,string sha256)
        {
            var live=Find(session);if(!live.IsSuccess)return Result<byte[]>.Failure(live.Error);
            if(live.Value.Historical is not V17Timeline doc)return Result<byte[]>.Failure(CoreErrorCode.InvalidInput,"该会话不属于 V17 回放。");
            try{return Result<byte[]>.Success(doc.ReadAsset(sha256));}
            catch(Exception e)when(V17Library.Recoverable(e)){return Result<byte[]>.Failure(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
        }
    }
}
