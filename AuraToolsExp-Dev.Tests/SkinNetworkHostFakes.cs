using AuraSkin.Shared.Models;
using AuraToolsExp.Dll.Config;
using Witch.Mod;

public static class RoleTable { public static RoleData Instance=new(); }
public sealed class RoleData { public string Career="career_1"; }
namespace Witch.UI.Window {public static class GameEntryUI {public static string career="career_1";}}
namespace Mirror
{
    public static class NetworkClient {public static object connection=new();}
    public static class NetworkServer {public static Dictionary<int,object> connections=new(){{0,new object()},{1,new object()}};}
}
namespace AuraOnline.Shared
{
    public sealed class AuraLobbySnapshot { }
    public static class AuraLobbySnapshotRuntime
    {
        private static event Action<AuraLobbySnapshot>? Changed;
        public static void Publish()=>Changed?.Invoke(new());
        public static IDisposable Register(ModConfig config,string owner,string id,Action<AuraLobbySnapshot> callback,Action<string> info,Action<string> warn)
        {Changed+=callback;return new Lease(callback);}
        private sealed class Lease(Action<AuraLobbySnapshot> callback):IDisposable {public void Dispose()=>Changed-=callback;}
    }
}
namespace AuraSkin.Shared.Mechanics
{
    public static class SkinRuntime
    {
        public static event Action<SkinSelectionSnapshot>? LocalSelectionChanged;
        public static event Action? PresentationChanged;
        public static string LocalSkin="selected";
        public static readonly List<SkinSelectionSnapshot> Received=new();
        public static void NotifyLocal()=>LocalSelectionChanged?.Invoke(new());
        public static void NotifyPresentation()=>PresentationChanged?.Invoke();
        public static void ClearRemoteSelections()=>Received.Clear();
        public static void ApplyRemoteSelection(SkinSelectionSnapshot snapshot){Received.Add(snapshot);NotifyPresentation();}
        public static SkinSelectionSnapshot CreateLocalSelectionSnapshot(string career,string player,string name)=>new()
        {CareerId=career,PlayerId=player,PlayerName=name,SkinId=LocalSkin,QualifiedSkinId=LocalSkin};
    }
}
