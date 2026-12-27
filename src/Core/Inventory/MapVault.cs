using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Data.Save;
using HarmonyLib;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using UnityEngine;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Inventory;

internal sealed partial class NativeInventoryHost
{
    private SafeBoxUI? mapVault;
    private ScopeRef? mapVaultScope;
    private MapVaultLifetime? mapVaultLifetime;

    private const string MapVaultPatchId="Aura.Core.Inventory.MapVault";
    private Harmony? vaultPatches;
    private Func<string>? checkVault;
    private int preparedGuards;
    private bool warming,preparationFailed;
    // Only warm a visible map shortcut. A failed warm-up is retried on an
    // explicit open, never on every UI state read.
    internal void PrepareMapVault(SessionAccess access,ScopeRef adventure)
    {
        if(warming||preparationFailed||preparedGuards==3||!FrameWork.Running)return;
        warming=FrameWork.Enqueue(MapVaultPatchId,()=>
        {
            try
            {
                if(!ReferenceEquals(active,this)||!access.CheckRead(adventure).IsSuccess||preparedGuards==3)
                {warming=false;return true;}
                warming=!InstallVaultGuard();
                return !warming;
            }
            catch{warming=false;preparationFailed=true;throw;}
        });
    }
    // ModHookRegistry observes entry, but cannot cancel PutItBack before the original quota write.
    private bool InstallVaultGuard()
    {
        long started=System.Diagnostics.Stopwatch.GetTimestamp();
        var patch=vaultPatches??=new Harmony(MapVaultPatchId);
        try
        {
            if(preparedGuards<2)
            {
                string method=preparedGuards==0?nameof(SafeBoxUI.PutItBack):nameof(SafeBoxUI.PutIntoStore);
                patch.Patch(AccessTools.Method(typeof(SafeBoxUI),method,new[]{typeof(GameObject)}),
                    prefix:new HarmonyMethod(typeof(NativeInventoryHost),method==nameof(SafeBoxUI.PutItBack)?nameof(BeforeWithdrawal):nameof(BeforeDeposit)),
                    postfix:new HarmonyMethod(typeof(NativeInventoryHost),nameof(AfterTransfer)));
            }
            else patch.Patch(AccessTools.Method(typeof(SafeBoxUI),nameof(SafeBoxUI.LoseItem),new[]{typeof(SafeBoxItem)}),
                prefix:new HarmonyMethod(typeof(NativeInventoryHost),nameof(BeforeDiscard)));
            return ++preparedGuards==3;
        }
        catch{preparedGuards=0;vaultPatches=null;patch.UnpatchAll(MapVaultPatchId);throw;}
        finally{Diag.Owner(log)?.Measure("inventory.vault.guard",1,FrameWork.Elapsed(started));}
    }
    private static bool BeforeWithdrawal(SafeBoxUI __instance,GameObject __0)=>AllowTransfer(__instance,__0,true);
    private static bool BeforeDeposit(SafeBoxUI __instance,GameObject __0)=>AllowTransfer(__instance,__0,false);
    private static bool BeforeDiscard(SafeBoxUI __instance,SafeBoxItem __0)=>AllowTransfer(__instance,__0==null?null:__0.gameObject,true,true);
    private static void AfterTransfer(SafeBoxUI __instance)
    {
        if(active is {} host&&ReferenceEquals(host.mapVault,__instance))host.rowsDirty=true;
    }
    private string? transferRefusal;
    private GameObject? programmaticRow;
    private static bool AllowTransfer(SafeBoxUI window,GameObject? target,bool withdraw,bool discard=false)
    {
        if(window==null)return false;
        var host=active;
        if(host==null||!ReferenceEquals(host.mapVault,window))
            return window.GetComponent<MapVaultLifetime>() is not {Retired:true};
        bool direct=target!=null&&ReferenceEquals(target,host.programmaticRow)&&!discard;
        string reason;
        try
        {
            var ui=UIManager.Instance;
            reason=host.sameVaultOwner?.Invoke()==true&&ReferenceEquals(OpenVault(),window)&&ui!=null&&
                NativeMapTopBar.Visible(ui,window)!=null?host.checkVault?.Invoke()??"保险箱已关闭。":"原地图、窗口或玩家已改变。";
            if(reason.Length==0)
            {
                var row=target!=null?target.GetComponent<SafeBoxItem>():null;
                if(row==null||row.safeBoxUI!=window||!row.gameObject.activeSelf||!direct&&!row.gameObject.activeInHierarchy)reason="原物品已不可用。";
                else reason=host.CheckRow(window,row,withdraw,discard);
            }
        }
        catch(Exception e)
        {
            Diag.For(host.log,"inventory.item")?.Write(("action",discard?"discard":withdraw?"withdraw":"deposit"),
                ("status","blocked"),("reason",e.GetBaseException()));
            reason="暂时无法核对物品位置，请重新打开保险箱。";
        }
        if(reason.Length==0)return true;
        if(direct)host.transferRefusal=reason;
        else UIManager.Instance?.ShowTip(reason);
        return false;
    }
    private void AttachMapVault()
    {
        foreach(var method in new[]{"SafeBoxUI.UpdateBackCard","SafeBoxUI.UpdateBackRelic","SafeBoxUI.ShowHadItems"})
            ModHookRegistry.AddAfter(method,input=>
            {
                if(input.Target is SafeBoxUI window&&active is {} host&&ReferenceEquals(host.mapVault,window))host.rowsDirty=true;
            });
        ModHookRegistry.AddBefore("UIBase.Show",input=>
        {
            if(input.Target is not SafeBoxUI window||window==null)return;
            if(active is {} instance&&ReferenceEquals(window,instance.mapVault))instance.ForgetMapVault();
            // A new native show explicitly takes ownership of the same object.
            if(window.GetComponent<MapVaultLifetime>() is {} prior)prior.Retired=false;
        });
    }

    // A first-map withdrawal is still an original vault asset until the game commits the transfer.
    internal static bool HasWithdrawnOpeningCard(RoleTable role)
    {
        var host=active;
        if(host==null||role==null||!ReferenceEquals(RoleTable.Instance,role))return false;
        var removed=ReadList(host.outgoingCards).Where(c=>c!=null).ToArray();
        return removed.Length!=0&&role.cardList.Concat(role.UnCardList).Any(c=>c!=null&&
            removed.Any(original=>ReferenceEquals(c,original)||!string.IsNullOrEmpty(original.InstanceID)&&c.InstanceID==original.InstanceID));
    }
    // The game removes the object itself. A display ID or a pooled row flag cannot identify its list.
    private string CheckRow(SafeBoxUI window,SafeBoxItem row,bool withdraw,bool discard=false)
    {
        var role=RoleTable.Instance;var item=row.dataConfig;var profile=GameRuntimeData.Instance;
        if(role==null||item==null||profile==null||row.ItemType is not ("Card" or "Relic"))return "原物品已不可用。";
        bool card=row.ItemType=="Card";
        if(row.transform.IsChildOf(card?window.cardBox:window.relicBox)!=withdraw||
            card&&!withdraw&&!row.transform.IsChildOf(window.cardBack))return "原物品位置已改变。";
        int Count(System.Collections.Generic.IEnumerable<DataConfig> list)=>list.Count(c=>ReferenceEquals(c,item));
        int equipped=Count(card?role.cardList:role.relicList),reserve=Count(card?role.UnCardList:role.WithoutArmedRelicList);
        int original=Count(card?profile.CardData:profile.RelicData);
        int outgoing=Count(ReadList(card?outgoingCards:outgoingRelics)),incoming=Count(ReadList(card?incomingCards:incomingRelics));
        bool full=card&&!discard&&role.cardList.Count>=role.CardTopCount&&role.UnCardList.Count>=role.MaxAlCardCount;
        return SetRowFlags(row,withdraw,MapVaultItemRoute.Resolve(withdraw,equipped,reserve,original,incoming,outgoing,full));
    }
    private static string SetRowFlags(SafeBoxItem row,bool withdraw,(string Error,bool Equipped,bool Original) route)
    {
        if(route.Error.Length!=0)return route.Error;
        row.InBackPack=!withdraw;row.hasInBack=route.Original;
        if(!withdraw&&row.ItemType=="Card")row.ifEquipped=route.Equipped;
        return "";
    }
    private bool rowsDirty;
    private readonly List<SafeBoxItem> mapRows=new();
    private void RestoreRows(SafeBoxUI window)
    {
        rowsDirty=false;
        var role=RoleTable.Instance;var profile=GameRuntimeData.Instance;
        if(window.cardBack==null||role==null||profile==null)return;
        long started=System.Diagnostics.Stopwatch.GetTimestamp();
        // Index native references once per refresh. Never use this snapshot to
        // authorize an action: CheckRow re-reads the native lists on every click.
        var cards=new VaultRows<DataConfig>(role.cardList,role.UnCardList,profile.CardData,ReadList(incomingCards),ReadList(outgoingCards));
        var relics=new VaultRows<DataConfig>(role.relicList,role.WithoutArmedRelicList,profile.RelicData,ReadList(incomingRelics),ReadList(outgoingRelics));
        bool full=role.cardList.Count>=role.CardTopCount&&role.UnCardList.Count>=role.MaxAlCardCount;
        // ShowHadItems rebuilds from committed inventory, including originals already withdrawn
        // or discarded in this map. Suppress those rows without changing either native list.
        window.GetComponentsInChildren(true,mapRows);
        foreach(var row in mapRows)
        {
            if(row==null||!row.gameObject.activeSelf||row.safeBoxUI!=window||row.dataConfig==null||row.ItemType is not ("Card" or "Relic"))continue;
            bool card=row.ItemType=="Card",inBox=row.transform.IsChildOf(card?window.cardBox:window.relicBox);
            var index=card?cards:relics;
            if(inBox&&index.Removed(row.dataConfig))
            {row.gameObject.SetActive(false);continue;}
            if(card&&!inBox&&!row.transform.IsChildOf(window.cardBack))continue;
            SetRowFlags(row,inBox,index.Route(row.dataConfig,inBox,card&&full));
        }
        Diag.Owner(log)?.Measure("inventory.vault.rows",mapRows.Count,FrameWork.Elapsed(started));
        mapRows.Clear();
    }
    private Func<bool>? sameVaultOwner;
    internal Result<Unit> OpenOnMap(ScopeRef adventure,string member,Func<ScopeRef,bool,string> restriction)
    {
        try
        {
            var ui=UIManager.Instance;
            string reason=restriction(adventure,true);
            if(reason.Length!=0)return Result<Unit>.Failure(CoreErrorCode.Conflict,reason);
            var existing=OpenVault();
            var own=existing!=null&&ReferenceEquals(existing,mapVault)&&mapVaultScope.Equals(adventure)&&sameVaultOwner?.Invoke()==true?existing:null;
            if(ui==null||NativeMapTopBar.Visible(ui,own)==null||RoleTable.Instance?.Id!=member)
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"当前地图、玩家或原生顶栏已改变。");
            var save=GameSaveManager.GetNowSave();
            if(GameRuntimeData.Instance==null||save==null||string.IsNullOrEmpty(save.Name)||string.IsNullOrEmpty(save.CreatedTime))
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"无法确定当前存档。");
            var map=ui.GetUI<MapSelectUI>("MapSelectUI");var bar=ui.GetUI<TopBarUI>("TopBarUI");
            var manager=MapManager.Instance;var role=RoleTable.Instance;
            if(existing!=null)return Result<Unit>.Success(Unit.Value);
            // The old UI may still be fading after it was removed from the native registry.
            ForgetMapVault();
            while(preparedGuards<3)InstallVaultGuard();
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
            var opened=ui.ShowUI<SafeBoxUI>("SafeBoxUI");
            Diag.Owner(log)?.Measure("inventory.vault.native-open",1,FrameWork.Elapsed(started));
            if(opened==null||!opened.isActiveAndEnabled)
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"原生保险箱未打开。");
            mapVault=opened;mapVaultScope=adventure;checkVault=()=>restriction(adventure,true);
            var lease=opened.GetComponent<MapVaultLifetime>()??opened.gameObject.AddComponent<MapVaultLifetime>();
            mapVaultLifetime=lease;lease.Retired=false;
            lease.OnRelease=()=>{if(ReferenceEquals(mapVaultLifetime,lease)&&ReferenceEquals(mapVault,opened))ForgetMapVault();};
            sameVaultOwner=()=>ReferenceEquals(UIManager.Instance,ui)&&ReferenceEquals(manager,MapManager.Instance)&&
                ReferenceEquals(role,RoleTable.Instance)&&role.Id==member&&ReferenceEquals(map,ui.GetUI<MapSelectUI>("MapSelectUI"))&&
                ReferenceEquals(bar,ui.GetUI<TopBarUI>("TopBarUI"));
            lease.Observe=()=>
            {
                if(!ReferenceEquals(mapVaultLifetime,lease)||!ReferenceEquals(mapVault,opened))return;
                if(!ReferenceEquals(OpenVault(),opened)||sameVaultOwner?.Invoke()!=true||map==null||bar==null||!map.isActiveAndEnabled||!bar.isActiveAndEnabled||
                    FightManager.Instance!=null&&FightManager.Instance.fightType!=FightType.None||NativeMapTopBar.Covered(ui,map,bar,opened)||
                    restriction(adventure,false).Length!=0)CloseMapVault(adventure);
                else if(rowsDirty)RestoreRows(opened);
            };
            RestoreRows(opened);
            return Result<Unit>.Success(Unit.Value);
        }
        catch(Exception e)
        {
            Diag.For(log,"inventory.item")?.Write(("action","open-vault"),("status","blocked"),("reason",e.GetBaseException()));
            CloseMapVault(adventure);
            return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"暂时无法打开保险箱，请回到地图后重试。");
        }
    }
    private void ForgetMapVault()
    {
        rowsDirty=false;mapRows.Clear();
        mapVault=null;mapVaultScope=null;sameVaultOwner=null;checkVault=null;
        if(mapVaultLifetime!=null)
        {
            mapVaultLifetime.OnRelease=null;mapVaultLifetime.Observe=null;
            // A closing UI can remain alive during its fade. Reject delayed input on that exact instance.
            mapVaultLifetime.Retired=true;
            mapVaultLifetime=null;
        }
    }
    internal void CloseMapVault(ScopeRef? released)
    {
        if(!mapVaultScope.HasValue||released.HasValue&&!released.Value.Equals(mapVaultScope.Value))return;
        var original=mapVault;ForgetMapVault();
        if(original!=null&&original.isActiveAndEnabled&&ReferenceEquals(original,OpenVault()))
            UIManager.Instance.CloseUI("SafeBoxUI");
    }
}

internal sealed class VaultRows<T> where T:class
{
    private sealed class ByReference:IEqualityComparer<T>
    {
        public bool Equals(T? x,T? y)=>ReferenceEquals(x,y);
        public int GetHashCode(T item)=>RuntimeHelpers.GetHashCode(item);
    }
    private struct Counts {internal int Equipped,Reserve,Original,Incoming,Outgoing;}
    private readonly Dictionary<T,Counts> rows=new(new ByReference());
    internal VaultRows(IEnumerable<T> equipped,IEnumerable<T> reserve,IEnumerable<T> original,IEnumerable<T> incoming,IEnumerable<T> outgoing)
    {
        foreach(var item in equipped)if(item!=null){rows.TryGetValue(item,out var counts);counts.Equipped++;rows[item]=counts;}
        foreach(var item in reserve)if(item!=null){rows.TryGetValue(item,out var counts);counts.Reserve++;rows[item]=counts;}
        foreach(var item in original)if(item!=null){rows.TryGetValue(item,out var counts);counts.Original++;rows[item]=counts;}
        foreach(var item in incoming)if(item!=null){rows.TryGetValue(item,out var counts);counts.Incoming++;rows[item]=counts;}
        foreach(var item in outgoing)if(item!=null){rows.TryGetValue(item,out var counts);counts.Outgoing++;rows[item]=counts;}
    }
    internal bool Removed(T item)=>rows.TryGetValue(item,out var counts)&&counts.Outgoing>0;
    internal (string Error,bool Equipped,bool Original) Route(T item,bool withdraw,bool full)
    {
        rows.TryGetValue(item,out var c);
        return MapVaultItemRoute.Resolve(withdraw,c.Equipped,c.Reserve,c.Original,c.Incoming,c.Outgoing,full);
    }
}


internal static class MapVaultItemRoute
{
    internal static (string Error,bool Equipped,bool Original) Resolve(bool withdraw,int equipped,int reserve,int original,int incoming,int outgoing,bool full)
    {
        if(original>1||incoming>1||outgoing>1)return ("暂存记录重复，请先核对原物品。",false,false);
        if(withdraw)
        {
            if(equipped+reserve!=0||original+incoming!=1||outgoing!=0)return ("物品已离开原保险箱位置。",false,false);
            if(full)return ("主牌组和备用牌组均已满。",false,false);
        }
        else if(equipped+reserve!=1||incoming!=0||original==1&&outgoing!=1)return ("无法核实物品的唯一来源，请重新打开保险箱。",false,false);
        return ("",equipped==1,original==1);
    }
}

internal sealed class MapVaultLifetime : MonoBehaviour
{
    internal bool Retired;
    internal Action? OnRelease,Observe;
    private void LateUpdate()=>Observe?.Invoke();
    private void OnDisable()=>OnRelease?.Invoke();
    private void OnDestroy()=>OnRelease?.Invoke();
}
