using System;
using System.IO;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.State.Files;

internal sealed partial class SystemFileStore
{
    private sealed partial class Api : IPlayerJsonFiles
    {
        private IDisposable? activePicker;
        public Result<IDisposable> ChooseJson(ScopeRef scope, Action<Result<SelectedJsonFile>> completed)
        {
            var guard = access.CheckWrite(scope);
            if (!guard.IsSuccess) return Result<IDisposable>.Failure(guard.Error);
            if (!access.HasLocalPlayer || completed == null) return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"需要本人档案和选择回调。");
            if (activePicker != null) return Result<IDisposable>.Failure(CoreErrorCode.Conflict,"已有文件选择请求。");
            var owner = access.LocalPlayer;
            var dialog = new WindowsFilePicker();
            IDisposable? scopeWatch = null;
            Action? cancel = null;
            bool current = true;
            void Release()
            {
                current = false; dialog.Dispose(); activePicker = null;
                if (cancel != null) access.RemoveCleanup(cancel);
                scopeWatch?.Dispose();
            }
            cancel = Release;
            var ticket = new ReleaseAction(Release);
            var watch = access.Observe(c => { if (c.Kind == ScopeChangeKind.Closed && c.Scope.Equals(scope)) ticket.Dispose(); });
            if (!watch.IsSuccess) { dialog.Dispose(); return Result<IDisposable>.Failure(watch.Error); }
            scopeWatch = watch.Value; access.OnClose(cancel); activePicker = ticket;
            var shown = NativeFileSelection.Show(dialog,"选择 JSON 文件","JSON\0*.json\0\0",Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),(path,error) =>
            {
                if (!current) return;
                ticket.Dispose();
                if (!access.CheckWrite(scope).IsSuccess || !access.HasLocalPlayer || !access.LocalPlayer.Equals(owner)) return;
                var result = path == null ? Result<SelectedJsonFile>.Failure(CoreErrorCode.SourceUnavailable,error ?? "已取消选择。") : Checked(() => ReadSelected(path));
                try { completed(result); }
                catch (Exception ex) { access.ReportCallback("files.picker-callback-failed",ex); }
            });
            if (shown.IsSuccess) return Result<IDisposable>.Success(ticket);
            ticket.Dispose(); return Result<IDisposable>.Failure(shown.Error);
        }

        private static Result<SelectedJsonFile> ReadSelected(string path)
        {
            if (!string.Equals(Path.GetExtension(path),".json",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择 JSON 文件。");
            using var stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if (stream.Length < 2 || stream.Length > 2 * 1024 * 1024) throw new InvalidDataException("文档为空或超过 2 MiB。");
            byte[] data = new byte[(int)stream.Length];
            int offset=0;
            while (offset<data.Length)
            {
                int count=stream.Read(data,offset,data.Length-offset);
                if(count==0)throw new EndOfStreamException();
                offset+=count;
            }
            string json = AtomicFileStore.ReadUtf8(data);
            if (JToken.Parse(json, new JsonLoadSettings { DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error }) is not JObject)
                throw new InvalidDataException("文档根节点必须为 JSON 对象。");
            return Result<SelectedJsonFile>.Success(new SelectedJsonFile(Path.GetFileName(path),json));
        }
    }
}
