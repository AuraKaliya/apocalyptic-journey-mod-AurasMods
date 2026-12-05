using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using System.Threading;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Aura.Core.Workshop
{
    internal sealed partial class WorkshopService
    {
        private event Action? authorChanged;
        private sealed partial class Api : IWorkshopImageFiles
        {
            private IDisposable? picker;

            private Result<IDisposable> Pick<T>(string title, string filter, string directory, Func<Result<Unit>> validate,
                Func<string, Result<T>> read, Action<Result<T>> completed)
            {
                return Run(true, () =>
                {
                    var guard = validate();
                    if (!guard.IsSuccess) return Result<IDisposable>.Failure(guard.Error);
                    if (completed == null || picker != null) return Result<IDisposable>.Failure(CoreErrorCode.Conflict, "请先完成当前文件选择。");
                    var dispatch = SynchronizationContext.Current;
                    if (dispatch == null || Application.platform != RuntimePlatform.WindowsPlayer && Application.platform != RuntimePlatform.WindowsEditor)
                        return Result<IDisposable>.Failure(CoreErrorCode.CapabilityUnavailable, "系统文件选择器当前不可用。");
                    var player = access.LocalPlayer;
                    using var process = Process.GetCurrentProcess();
                    var window = process.MainWindowHandle;
                    var native = new WindowsFilePicker();
                    bool cancelled = false;
                    void Cancel()
                    {
                        cancelled = true;
                        native.Dispose();
                    }
                    var ticket = new ReleaseAction(Cancel);
                    picker = ticket;
                    access.OnClose(Cancel);
                    owner.authorChanged += Cancel;
                    void Finish(string? path, string? error)
                    {
                        owner.authorChanged -= Cancel;
                        access.RemoveCleanup(Cancel);
                        if (!ReferenceEquals(picker, ticket)) return;
                        picker = null;
                        if (cancelled || !access.IsActive || !access.HasLocalPlayer || !player.Equals(access.LocalPlayer)) return;
                        var result = Run(true, () =>
                        {
                            var check = validate();
                            if (!check.IsSuccess) return Result<T>.Failure(check.Error);
                            return path == null ? Result<T>.Failure(CoreErrorCode.SourceUnavailable, error ?? "已取消选择。") : read(path);
                        });
                        try { completed(result); }
                        catch (Exception ex)
                        {
                            if (result.IsSuccess && result.Value is IDisposable resource) resource.Dispose();
                            owner.log("event=work.picker-callback-failed provider=" + access.Provider + " reason=" + ex.GetBaseException().Message);
                        }
                    }
                    var thread = new Thread(() =>
                    {
                        string? path = null, error = null;
                        try { path = native.Select(title, filter, directory, window); }
                        catch (Exception ex) { error = ex.GetBaseException().Message; }
                        dispatch.Post(_ => Finish(path, error), null);
                    }) { IsBackground = true, Name = "Aura Workshop File Picker" };
                    try { thread.SetApartmentState(ApartmentState.STA); thread.Start(); }
                    catch { owner.authorChanged -= Cancel; access.RemoveCleanup(Cancel); picker = null; ticket.Dispose(); throw; }
                    return Result<IDisposable>.Success(ticket);
                });
            }

            public Result<IDisposable> ChooseReference(WorkDraft draft, Action<Result<IWorkshopReferenceImage>> completed) =>
                Pick("选择参考图片", "PNG / JPEG\0*.png;*.jpg;*.jpeg\0\0", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                    () => owner.CheckDraft(access, draft), path => ReferenceImage.Load(access, path), completed);

            public Result<string> ExportFrames(WorkDraft draft) => Run(true, () =>
            {
                var guard = owner.CheckDraft(access, draft);
                if (!guard.IsSuccess) return Result<string>.Failure(guard.Error);
                var art = draft.Content.Art;
                if (art == null) return Result<string>.Failure(CoreErrorCode.InvalidInput, "草稿没有可导出的画布。");
                var validation = new WorkCompilation();
                WorkCompiler.ValidateArt(art, draft.Kind, validation);
                if (validation.Diagnostics.Count > 0) return Result<string>.Failure(CoreErrorCode.InvalidInput, validation.Diagnostics[0].Message);
                var images = new List<(string Name, byte[] Bytes, string Sha)>();
                var frames = new JArray();
                for (int i = 0; i < art.Frames.Count; i++)
                {
                    string name = "frame-" + (i + 1).ToString("D3", System.Globalization.CultureInfo.InvariantCulture) + ".png";
                    var texture = WorkPixels.Texture(art, i);
                    byte[] png;
                    try { png = texture.EncodeToPNG(); }
                    finally { UnityEngine.Object.Destroy(texture); }
                    if (png == null || png.Length == 0) throw new InvalidDataException("无法编码第 " + (i + 1) + " 帧。");
                    string sha = AtomicFileStore.Digest(png);
                    images.Add((name, png, sha));
                    frames.Add(new JObject { ["file"] = name, ["durationMs"] = art.Frames[i].DurationMs, ["sha256"] = sha });
                }
                string manifest = new JObject { ["author"] = access.LocalPlayer.Id, ["provider"] = access.Provider.Value,
                    ["work"] = draft.LocalId, ["resource"] = draft.Resource.ToString(), ["width"] = art.Width, ["height"] = art.Height,
                    ["playOnce"] = art.PlayOnce, ["frames"] = frames }.ToString(Formatting.Indented);
                string identity = AtomicFileStore.Key(manifest);
                var parent = AtomicFileStore.Resolve(owner.exportRoot, AtomicFileStore.Key(access.LocalPlayer.Id).Substring(0, 16));
                var destination = AtomicFileStore.Resolve(parent, identity.Substring(0, 32));
                if (!Directory.Exists(destination))
                {
                    var staging = AtomicFileStore.Resolve(parent, ".export-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(staging);
                    try
                    {
                        foreach (var image in images) AtomicFileStore.Write(AtomicFileStore.Resolve(staging, image.Name), image.Bytes);
                        AtomicFileStore.Write(AtomicFileStore.Resolve(staging, "frames.json"), System.Text.Encoding.UTF8.GetBytes(manifest));
                        try { Directory.Move(staging, destination); }
                        catch (IOException) when (Directory.Exists(destination)) { }
                    }
                    finally
                    {
                        if (Directory.Exists(staging))
                        {
                            foreach (string file in images.Select(i => i.Name).Append("frames.json"))
                                File.Delete(AtomicFileStore.Resolve(staging, file));
                            Directory.Delete(staging, false);
                        }
                    }
                }
                string index = AtomicFileStore.Resolve(destination, "frames.json");
                if (!File.Exists(index) || File.ReadAllText(index) != manifest ||
                    images.Any(i => AtomicFileStore.Fingerprint(AtomicFileStore.Resolve(destination, i.Name)) != i.Sha))
                    return Result<string>.Failure(CoreErrorCode.Conflict, "已有同版导出被修改。请移走该目录后重新导出：" + destination);
                return Result<string>.Success(destination);
            });
        }
    }
}
