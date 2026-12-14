using System;
using System.Linq;
using Aura.Core.Presentation.Media;
using UnityEngine;

namespace Aura.Core.Replay.Native;

// Scene captures refer to the Witch assembly version and MVID.
// Native resource names resolve in Unity's shipped database without reading arbitrary external files.
internal static class ReplayNativeResources
{
    internal static void CheckBuild(string recorded)
    {
        if(recorded!=ReplayResourceCompatibilityApi.CurrentGameBuild)
            throw new InvalidOperationException("录制时引用的游戏资源构建与当前 Witch 程序集不同。");
    }
    private static string Path(string path)
    {
        if(!NativeMediaSource.TryCanonical(path?.Trim(),out var key))
            throw new InvalidOperationException("该回放资源地址无效或已更换来源。");
        return key;
    }
    internal static T? Load<T>(string path,bool addressable) where T:UnityEngine.Object
    {
        string key=Path(path);
        if(!addressable||AAReleaseSetting.GetGroupNameByPath(key)==null)return Resources.Load<T>(key);
        return ReplayNativeAssets.Get<T>(key,false).FirstOrDefault();
    }
    internal static T[] LoadAll<T>(string path) where T:UnityEngine.Object
    {
        string key=Path(path);
        if(AAReleaseSetting.GetGroupNameByPath(key)==null)return Resources.LoadAll<T>(key);
        return ReplayNativeAssets.Get<T>(key,true);
    }
    internal static void Retire(UnityEngine.Object item)
    {
        if(item is GameObject obj)obj.SetActive(false);
        if(item!=null)UnityEngine.Object.Destroy(item);
    }
}

internal static class ReplayRenderLog
{
    internal static void Info(string message)=>Diag.For(Aura.Core.Hosting.Modules.RuntimeDiagnostics.NativeSink,"replay.scene-render")?.Write(("detail",message));
    internal static void Error(string message,Exception error)=>Diag.For(Aura.Core.Hosting.Modules.RuntimeDiagnostics.NativeSink,"replay.scene-render-failed")?.Write(("reason",error));
    internal static string Message(string template,params object[] values)=>string.Format(template,values);
}
