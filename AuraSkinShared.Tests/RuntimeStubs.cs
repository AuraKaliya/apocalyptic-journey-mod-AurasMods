using AuraSkin.Shared.GameApi;

public sealed class DataConfig
{
    public IDictionary<string, string> data = new Dictionary<string, string>();
}

public sealed class PlayerManager
{
    public static PlayerManager? Instance { get; set; }
    public string PlayerId { get; set; } = "local";
}

public interface IStatusManager
{
    public enum AnimatedState { Idle, Attack, Hit, Skill, Special, Special1, Special2, Defend }
}

public static class ResourceLoader
{
    public static readonly Dictionary<string, string> redirectedPaths = new();
    public static readonly Dictionary<string, UnityEngine.Sprite[]> Frames = new();
    public static void RedirectPath(string original, string replacement) => redirectedPaths[original] = replacement;
    public static readonly Dictionary<string, UnityEngine.Object> Assets = new();
    public static string Resolve(string path)
    {
        path = path.Replace('\\', '/');
        foreach (var pair in redirectedPaths.OrderByDescending(pair => pair.Key.Length))
            if (path == pair.Key || path.StartsWith(pair.Key + "/", StringComparison.Ordinal)) return pair.Value + path.Substring(pair.Key.Length);
        return path;
    }
    public static T? Load<T>(string path, bool aa = true) where T : UnityEngine.Object
        => Assets.TryGetValue(Resolve(path), out var value) ? value as T : LoadAll<T>(path).FirstOrDefault();
    public static T[] LoadAll<T>(string path) where T : UnityEngine.Object
    {
        path = Resolve(path);
        return Frames.TryGetValue(path, out var frames) ? frames.Cast<T>().ToArray() : Array.Empty<T>();
    }
}

#if !UNITY_5_3_OR_NEWER
namespace UnityEngine
{
    public class Object { }
    public sealed class Sprite : Object { public string name = ""; }
    public sealed class TextAsset : Object { public string text = ""; }
}

#endif

namespace Witch.Core
{
    public static class TextExtensions
    {
        public static string Localize(this IDictionary<string, string> data, string key) => data.TryGetValue(key, out var text) ? text : "";
    }
}

namespace AuraGameData.Shared
{
    public sealed class AuraGameDataCatalogVersion { public bool NativeReady = true; public long Epoch = 1; }
    public static class AuraGameDataCatalogRuntime
    {
        public static event Action<AuraGameDataCatalogVersion>? SnapshotChanged;
        public static void Notify() => SnapshotChanged?.Invoke(new AuraGameDataCatalogVersion());
    }
    public static class AuraGameDataDiagnostics
    {
        public static long Timestamp() => 0;
        public static void RecordOperation(string key, long started) { }
    }
}

namespace AuraGameData.Shared.GameApi
{
    public sealed class Snapshot { public AuraGameData.Shared.AuraGameDataCatalogVersion Version = new(); }
    public static class AuraGameDataHostApi { public static Snapshot AcquireSnapshot() => new(); }
}

namespace AuraShared.Core
{
    public static class AuraSharedReflection
    {
        public static object? GetStaticMemberValue(Type type, string name) => type.GetField(name)?.GetValue(null);
    }
    public enum AuraSharedFramePhase { Reconcile }
    public sealed class AuraSharedFrameActionRequest
    {
        public string OwnerId = "", Key = "", Source = "";
        public AuraSharedFramePhase Phase;
        public int EstimatedCost;
        public Action Action = () => { };
    }
    public static class AuraSharedFrameScheduler { public static void RunOnceNextFrame(AuraSharedFrameActionRequest request) { } }
#if !UNITY_5_3_OR_NEWER
    public static class AuraSharedResourceCache
    {
        public static T? Load<T>(string owner, string path, bool aa, string category, Action<string>? warn = null) where T : UnityEngine.Object
            => ResourceLoader.Load<T>(path);
        public static T[] LoadAll<T>(string owner, string path, string category, Action<string>? warn = null) where T : UnityEngine.Object
            => ResourceLoader.LoadAll<T>(path);
        public static void ClearCategory(string owner, string category) { }
    }
#endif
}
