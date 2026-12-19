using System;
using System.Diagnostics;
using System.Threading;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using UnityEngine;

namespace Aura.Core.Hosting.Modules;

internal static class NativeFileSelection
{
    internal static Result<Unit> Show(WindowsFilePicker native, string title, string filter, string directory, Action<string?,string?> finish,bool multiple=false)
    {
        var dispatch = SynchronizationContext.Current;
        if (dispatch == null || Application.platform != RuntimePlatform.WindowsPlayer && Application.platform != RuntimePlatform.WindowsEditor)
            return Result<Unit>.Failure(CoreErrorCode.CapabilityUnavailable, "无法在当前游戏线程打开系统文件选择器。");
        using var process = Process.GetCurrentProcess();
        var window = process.MainWindowHandle;
        var thread = new Thread(() =>
        {
            string? path = null, error = null;
            try { path = native.Select(title, filter, directory, window,multiple); }
            catch (Exception ex) { error = ex.GetBaseException().Message; }
            dispatch.Post(_ => finish(path, error), null);
        }) { IsBackground = true, Name = "Aura File Picker" };
        try { thread.SetApartmentState(ApartmentState.STA); thread.Start(); }
        catch (Exception ex) { return Result<Unit>.Failure(CoreErrorCode.CapabilityUnavailable, ex.GetBaseException().Message); }
        return Result<Unit>.Success(Unit.Value);
    }
}
