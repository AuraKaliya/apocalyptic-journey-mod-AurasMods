using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Shop;
using Aura.Core.Presentation.Media;
using Data.Save;
using HarmonyLib;
using Witch;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Shop;

internal sealed class NativeMarketRoute : IDisposable
{
    private const string PatchId="Aura.Core.Shop.PersonalMarket";
    private readonly Harmony patches=new Harmony(PatchId);
    private static PersonalMarketService? service;
    private static UnityEngine.Texture2D? nativeTexture;
    private static string visualId="",visualKey="";
    private static string? Picture()
    {
        if(nativeTexture!=null&&NativeMediaSource.Canonical(visualKey))return visualId;
        foreach(var art in new[]{("shop","旅行商人"),("tree","天界赐福"),("ench","血脉铭刻"),("Breaks","建筑  一息安隅")})
        {
            visualKey="Icon/Map/"+art.Item2;
            nativeTexture=NativeMediaSource.Texture(visualKey);
            if(nativeTexture!=null){visualId=art.Item1;return visualId;}
        }
        return null;
    }

    internal NativeMarketRoute(PersonalMarketService owner)
    {
        service=owner;
        void Patch(Type type,string method,string handler,bool after=false)
        {
            var target=AccessTools.Method(type,method)??throw new MissingMethodException(type.Name,method);
            var hook=new HarmonyMethod(typeof(NativeMarketRoute),handler);
            patches.Patch(target,prefix:after?null:hook,postfix:after?hook:null);
        }
        try
        {
            Patch(typeof(NormalMapManager),"RandomGenerate",nameof(Generated),true);
            Patch(typeof(MapSelectUI),"ReadyToSelect",nameof(BeforeSelection));
            Patch(typeof(MapSelectUI),"ApplySyncedNodeData",nameof(CopyMapRow));
            patches.Patch(AccessTools.DeclaredMethod(typeof(MapItem), nameof(MapItem.Init), new[] { typeof(MapTree.Node) }),prefix:new HarmonyMethod(typeof(NativeMarketRoute),nameof(ShowBuilding)),
                postfix:new HarmonyMethod(typeof(NativeMarketRoute),nameof(RestoreBuilding)));
            Patch(typeof(MapManager),"RpcLoadMap",nameof(HostLoad));
            Patch(typeof(NormalMapManager),"UserCode_RpcLoadMap__String__String",nameof(LocalLoad));
            Patch(typeof(MapManager),"ReadyToChangeMap",nameof(AllowReturn));
            patches.Patch(AccessTools.Method(typeof(PlayerManager),"InvokeUserCode_CmdSyncRoleTable__RoleTable"),
                prefix:new HarmonyMethod(typeof(NativeMarketRoute),nameof(EnterRoleSender)),finalizer:new HarmonyMethod(typeof(NativeMarketRoute),nameof(ExitRoleSender)));
            Patch(typeof(GameServer),"ReceiveRoleTable",nameof(CheckRole));
            Patch(typeof(GameSaveManager),"UpdateRoles",nameof(CheckLocalSale));
        }
        catch{Dispose();throw;}
    }
    private static void BeforeSelection(MapSelectUI __instance)
    {
        if(ReferenceEquals(UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI"),__instance) &&
            MapManager.Instance?.ModeMapManager is NormalMapManager manager)Generated(manager);
    }
    private static void Generated(NormalMapManager __instance)
    {
        var world=service;if(world==null)return;
        try
        {
            var rules=world.Candidates(__instance).ToArray();
            if(rules.Length==0 || Picture()==null)return;
            var tree=__instance.MapTree;var nodes=tree?.SelectNode;
            if(nodes==null)return;
            int length=Math.Min(nodes.Count,Math.Max(0,8-GameSaveManager.GetValue<int>(GameVar.ExDeleteDes)));
            var occupied=new HashSet<string>(rules.Select(p=>p.Value.Destination),StringComparer.Ordinal);
            foreach(var pair in rules)
            {
                var spec=pair.Value;
                var row=GameConfigManager.Instance.GetTable(DataType.Map).GetOneById(spec.MapRow);
                if(row==null || MarketCatalog.Read(row,"Type")!="Build")continue;
                if(nodes.Take(length).Any(n=>n?.data!=null && MarketCatalog.Read(n.data,"NodeId")==spec.Destination))continue;
                var chosen=nodes.Take(length).LastOrDefault(n=>n?.data!=null && n.NodeDice!=null &&
                    MarketCatalog.Read(n.data,"NodeId").IndexOf("Breaks",StringComparison.OrdinalIgnoreCase)<0 &&
                    !occupied.Contains(MarketCatalog.Read(n.data,"NodeId")));
                if(chosen==null)continue;
                world.EnsureCatalog(pair.Key,spec);
                int position=nodes.IndexOf(chosen);
                nodes[position]=new MapTree.Node("建筑"){NodeDice=chosen.NodeDice,
                    data=new Dictionary<string,string>(row){["Type"]="Build",["NodeId"]=spec.Destination,["Note"]="建筑"}};
            }
        }
        catch(Exception error){world.Log(error);}
    }
    private static void CopyMapRow(MapTree.Node __0)
    {
        if(__0?.data!=null && service?.MarketRow(MarketCatalog.Read(__0.data,"Id"))==true)
            __0.data=new Dictionary<string,string>(__0.data,StringComparer.Ordinal);
    }
    private static void ShowBuilding(ref MapTree.Node __0,out MapTree.Node? __state)
    {
        __state=null;
        if(__0?.data==null || service?.MarketRow(MarketCatalog.Read(__0.data,"Id"))!=true || Picture() is not string presentation)return;
        __state=__0;
        __0=new MapTree.Node(__state.type){NodeDice=__state.NodeDice,data=new Dictionary<string,string>(__state.data){["NodeId"]=presentation}};
    }
    private static void RestoreBuilding(MapItem __instance,MapTree.Node __0,MapTree.Node? __state)
    {
        if(__state!=null && ReferenceEquals(__instance.node,__0))__instance.node=__state;
    }
    private static void HostLoad(MapManager __instance,string __0,string __1)
    {
        try{service?.HostRoute(__instance,__0,__1);}catch(Exception error){service?.Log(error);}
    }
    private static bool LocalLoad(NormalMapManager __instance,string __0,string __1)
    {
        try
        {
            return service?.OpenLocal(__instance,__0,__1,open=>{
                var ui=UIManager.Instance;
                if(ui.GetUI<CurtainTurnUI>("CurtainTurnUI")==null)ui.ShowUI<CurtainTurnUI>("CurtainTurnUI").Play(()=>open());
                else open();
            })!=true;
        }
        catch(Exception error){service?.Log(error);return true;}
    }
    [ThreadStatic] private static string? uploader;
    private static void EnterRoleSender(Mirror.NetworkConnectionToClient __2,out string? __state)
    {__state=uploader;uploader=__2?.identity?.GetComponent<PlayerManager>()?.PlayerId??"";}
    private static void ExitRoleSender(string? __state)=>uploader=__state;
    private static bool CheckRole(RoleTable __0)=>service?.AcceptRole(__0,uploader)!=false;
    private static bool CheckLocalSale(RoleTable __0)=>__0==null||service?.AcceptLocalSaleRole(__0)!=false;
    private static bool AllowReturn()=>service?.Waiting!=true;
    public void Dispose(){patches.UnpatchAll(PatchId);service=null;nativeTexture=null;visualId=visualKey="";}
}
