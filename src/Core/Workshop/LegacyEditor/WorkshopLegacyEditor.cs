using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Hosting.Modules;
using Aura.Core.Workshop.LegacyEditor;
using Newtonsoft.Json;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private sealed partial class Api : IWorkshopLegacyEditorApi
    {
        private IDisposable? legacyEditorRead;

        public Result<IDisposable> ChooseLegacyEditor(Action<Result<LegacyCardEditorSession>> completed) =>
            Run(true,()=>StartLegacyEditorRead(completed));

        private Result<IDisposable> StartLegacyEditorRead(Action<Result<LegacyCardEditorSession>> completed)
        {
            if(!access.HasLocalPlayer)return Result<IDisposable>.Failure(CoreErrorCode.NotAuthorized,"请选择当前本机作者。");
            if(completed==null || legacyEditorRead!=null)return Result<IDisposable>.Failure(CoreErrorCode.Conflict,"请先完成当前旧编辑记录的读取。");
            var main=SynchronizationContext.Current;
            if(main==null)return Result<IDisposable>.Failure(CoreErrorCode.SourceUnavailable,"等待宿主的界面线程。");
            var author=access.LocalPlayer;
            var cancellation=new CancellationTokenSource();
            var token=cancellation.Token;
            IDisposable? dialog=null;
            bool closed=false;
            void Release()
            {
                closed=true;legacyEditorRead=null;
                owner.authorChanged-=Cancel;access.RemoveCleanup(Cancel);
                cancellation.Dispose();
            }
            void Cancel()
            {
                if(closed)return;
                cancellation.Cancel();dialog?.Dispose();Release();
            }
            void Finish(Result<LegacyCardEditorSession> result)
            {
                if(closed)return;
                bool same=access.IsActive && access.HasLocalPlayer && access.LocalPlayer.Equals(author);
                Release();
                if(same)completed(result);
            }
            async void Read(string path)
            {
                Result<LegacyCardEditorSession> result;
                try{result=await Task.Run(()=>ReadEditorFile(path,author,token)).ConfigureAwait(false);}
                catch(OperationCanceledException){return;}
                catch(Exception ex){result=Result<LegacyCardEditorSession>.Failure(CoreErrorCode.SourceUnavailable,ex.GetBaseException().Message);}
                main.Post(_=>{
                    try{Finish(result);}
                    catch(Exception ex){Diag.For(owner.log, "work.legacy-editor-listener-failed")?.Write(("reason", ex.GetBaseException()));}
                },null);
            }
            var job=new ReleaseAction(Cancel);
            legacyEditorRead=job;access.OnClose(Cancel);owner.authorChanged+=Cancel;
            var chosen=Pick("选择旧自制卡编辑记录 CustomCardEditor.json","JSON\0*.json\0\0","",
                ()=>access.HasLocalPlayer && author.Equals(access.LocalPlayer) ? Result<Unit>.Success(Unit.Value) :
                    Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"原本机作者已更换。"),
                path=>Result<string>.Success(path),result=>{
                    if(!result.IsSuccess)Finish(Result<LegacyCardEditorSession>.Failure(result.Error));
                    else if(!closed)Read(result.Value);
                });
            if(!chosen.IsSuccess){Cancel();return Result<IDisposable>.Failure(chosen.Error);}
            dialog=chosen.Value;
            return Result<IDisposable>.Success(job);
        }

        private static Result<LegacyCardEditorSession> ReadEditorFile(string path,OwnerRef author,CancellationToken stop)
        {
            try{return Result<LegacyCardEditorSession>.Success(LegacyEditorFile.Read(path,author,stop));}
            catch(NotSupportedException error){return Result<LegacyCardEditorSession>.Failure(CoreErrorCode.UnsupportedVersion,error.Message);}
            catch(Exception error) when(error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or
                ArgumentException or FormatException or OverflowException or InvalidOperationException)
            {return Result<LegacyCardEditorSession>.Failure(CoreErrorCode.InvalidInput,error.GetBaseException().Message);}
        }
    }
}
