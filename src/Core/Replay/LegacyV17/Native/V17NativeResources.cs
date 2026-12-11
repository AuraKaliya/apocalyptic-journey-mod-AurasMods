using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Aura.Core.Replay.LegacyV17.Native;

// V17 records the Witch assembly version and MVID. Embedded payloads belong to the verified document.
// Native resource names resolve in Unity's shipped database without reading arbitrary external files.
internal static class V17NativeResources
{
    private static readonly MethodInfo? Redirect=typeof(ResourceLoader).GetMethod("GetRedirectedPath",BindingFlags.NonPublic|BindingFlags.Static);
    internal static void CheckBuild(string recorded)
    {
        if(recorded!=ReplayResourceCompatibilityApi.CurrentGameBuild)
            throw new InvalidOperationException("原回放引用的游戏资源构建与当前 Witch 程序集不同。");
    }
    private static void Unredirected(string path)
    {
        if(Redirect?.Invoke(null,new object[]{path}) is not string resolved||!string.Equals(resolved,path,StringComparison.Ordinal))
            throw new InvalidOperationException("该原生资源地址已经改变："+path);
    }
    private static string Path(string path)
    {
        path=(path??"").Trim();
        if(path.Length==0||path.Length>512||path.IndexOfAny(new[]{'\\',':','\0'})>=0||
           path.Split('/').Any(part=>part.Length==0||part=="."||part==".."||part.Any(char.IsControl)))
            throw new InvalidOperationException("旧回放的原生资源路径无效。");
        Unredirected(path);
        const string resources="Assets/Resources/",gameResources="Assets/GameResources/";
        if(path.StartsWith(resources,StringComparison.Ordinal))path=path.Substring(resources.Length);
        if(path.StartsWith(gameResources,StringComparison.Ordinal))path=path.Substring(gameResources.Length);
        if(path.Length==0||path.StartsWith("Assets/",StringComparison.OrdinalIgnoreCase)||
            path.StartsWith("Mods/",StringComparison.OrdinalIgnoreCase)||System.IO.Path.HasExtension(path))
            throw new InvalidOperationException("该旧资源依赖外部文件或已更换来源："+path);
        Unredirected(path);
        return path;
    }
    internal static T? Load<T>(string path,bool addressable) where T:UnityEngine.Object
    {
        string key=Path(path);
        if(!addressable||AAReleaseSetting.GetGroupNameByPath(key)==null)return Resources.Load<T>(key);
        return V17NativeAssets.Get<T>(key,false).FirstOrDefault();
    }
    internal static T[] LoadAll<T>(string path) where T:UnityEngine.Object
    {
        string key=Path(path);
        if(AAReleaseSetting.GetGroupNameByPath(key)==null)return Resources.LoadAll<T>(key);
        return V17NativeAssets.Get<T>(key,true);
    }
    internal static void Retire(UnityEngine.Object item)
    {
        if(item is GameObject obj)obj.SetActive(false);
        if(item!=null)UnityEngine.Object.Destroy(item);
    }
}

internal static class V17RenderLog
{
    internal static void Info(string message)=>Diag.For(Aura.Core.Hosting.Modules.RuntimeDiagnostics.NativeSink,"replay.v17-render")?.Write(("detail",message));
    internal static void Error(string message,Exception error)=>Diag.For(Aura.Core.Hosting.Modules.RuntimeDiagnostics.NativeSink,"replay.v17-render-failed")?.Write(("reason",error));
    internal static string Message(string template,params object[] values)=>string.Format(template,values);
}
