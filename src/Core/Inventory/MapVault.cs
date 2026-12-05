using System;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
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

    private void AttachMapVault()
    {
        ModHookRegistry.AddBefore("UIBase.Show",input=>
        {
            var instance=active;
            if(instance!=null&&instance.mapVault!=null&&ReferenceEquals(input.Target,instance.mapVault))instance.ForgetMapVault();
        });
    }

    internal Result<Unit> OpenOnMap(ScopeRef adventure,string member)
    {
        var ui=UIManager.Instance;
        if(ui==null||NativeMapTopBar.Visible(ui)==null||RoleTable.Instance?.Id!=member)
            return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"当前地图、玩家或原生顶栏已改变。");
        try
        {
            var map=ui.GetUI<MapSelectUI>("MapSelectUI");var bar=ui.GetUI<TopBarUI>("TopBarUI");
            var manager=MapManager.Instance;var role=RoleTable.Instance;
            var existing=OpenVault();
            if(existing!=null)return Result<Unit>.Success(Unit.Value);
            var opened=ui.ShowUI<SafeBoxUI>("SafeBoxUI");
            if(opened==null||!opened.isActiveAndEnabled)
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"原生保险箱未打开。");
            mapVault=opened;mapVaultScope=adventure;
            mapVaultLifetime=opened.gameObject.AddComponent<MapVaultLifetime>();
            mapVaultLifetime.OnRelease=ForgetMapVault;
            mapVaultLifetime.Observe=()=>
            {
                if(!ReferenceEquals(mapVault,opened))return;
                var current=UIManager.Instance;
                if(current==null||!ReferenceEquals(current,ui)||!ReferenceEquals(manager,MapManager.Instance)||
                    !ReferenceEquals(role,RoleTable.Instance)||!ReferenceEquals(map,ui.GetUI<MapSelectUI>("MapSelectUI"))||
                    FightManager.Instance!=null&&FightManager.Instance.fightType!=FightType.None||NativeMapTopBar.Covered(ui,map,bar,opened))
                    CloseMapVault(adventure);
            };
            return Result<Unit>.Success(Unit.Value);
        }
        catch(Exception e){return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
    }
    private void ForgetMapVault()
    {
        mapVault=null;mapVaultScope=null;
        if(mapVaultLifetime!=null)
        {
            mapVaultLifetime.OnRelease=null;mapVaultLifetime.Observe=null;
            UnityEngine.Object.Destroy(mapVaultLifetime);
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


internal sealed class MapVaultLifetime : MonoBehaviour
{
    internal Action? OnRelease,Observe;
    private void LateUpdate()=>Observe?.Invoke();
    private void OnDisable()=>OnRelease?.Invoke();
    private void OnDestroy()=>OnRelease?.Invoke();
}
