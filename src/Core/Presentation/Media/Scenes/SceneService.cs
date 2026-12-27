using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using UnityEngine;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    internal Action<ScopeRef,string,string,string>? TacticalSignalObserved;
    private sealed class SceneTools
    {
        internal SessionAccess Owner=null!;
        internal Func<ScopeRef,string,bool> Enabled=null!;
        internal Func<ScopeRef,NativeScene,Result<SettingSnapshot>> Read=null!;
        internal Func<ScopeRef,SettingSnapshot,string?,Result<Unit>> Save=null!;
        internal bool Tactics,Workshop;
        internal bool Dirty=true;
        internal string Player="";
        internal void Refresh(string player)
        {
            if(Player==player&&!Dirty)return;
            Player=player;Dirty=false;
            using var guard=ExecutionGuard.Restrict(Owner);
            Tactics=Enabled(Owner.Runtime,"TacticalSignals");Workshop=Enabled(Owner.Runtime,"SceneWorkshop");
        }
    }
    private SceneTools? sceneTools;
    private SessionAccess? presetOwner;
    private PublishedResourceRef presetReference;
    private TacticalSignal[] presetSignals=Array.Empty<TacticalSignal>();
    private Dictionary<NativeScene,SceneTemplate> presets=new();
    private bool hasPresets;
    private void CheckPresets()
    {
        var current=content.ResourceStore.Active(presetReference.Id);
        bool valid=presetOwner?.IsActive==true && current.IsSuccess && current.Value.Identity.Equals(presetReference);
        if (hasPresets==valid) return;
        hasPresets=valid;
        tactics?.Dispose();tactics=null;editor?.Dispose();editor=null;
    }
    private void ClearPresets()
    {
        content.ResourcesChanged-=CheckPresets;
        presetOwner=null;
        CheckPresets();
        presets.Clear();presetSignals=Array.Empty<TacticalSignal>();
    }
    private TacticalPanel? tactics;
    private SceneEditor? editor;
    private float sceneRetry;
    internal bool InBattle=>signals?.CurrentBattle!=null;
    private float nextScenePoll;
    private GameEntryUI? lobbyPage;
    private FightUI? battlePage;
    private ShopUI? shopPage;
    private MapSelectUI? mapPage;
    private SettingUI? settingsPage;

    private sealed partial class Api
    {
        public Result<Unit> RegisterScenePresets(PublishedResourceRef definition)
        {
            var ok=actor.CheckContentControl();
            if (!ok.IsSuccess) return ok;
            var current=world.content.ResourceStore.Active(definition.Id);
            if(!actor.Provider.Equals(definition.Id.Provider)||!current.IsSuccess||
                !current.Value.Identity.Equals(definition)||current.Value.Descriptor.Kind!=ResourceKind.Text||
                current.Value.ByteLength>65536||current.Value.Descriptor.Policy!=ResourceSyncPolicy.SyncFromHost)
                return Fail<Unit>(CoreErrorCode.NotAuthorized,"请选择本模块提供的当前场景配置。");
            if(world.presetOwner!=null)
                return world.presetOwner==actor&&world.presetReference.Equals(definition)?Ok():
                    Fail<Unit>(CoreErrorCode.Conflict,"已有场景配置来源。");
            var read=world.content.BindResources(actor).ReadPublished(definition,actor.Runtime);
            if(!read.IsSuccess)return Result<Unit>.Failure(read.Error);
            try
            {
                var data=JObject.Parse(AtomicFileStore.ReadUtf8(read.Value));
                var signals=data["signals"]?.ToObject<TacticalSignal[]>();
                var templates=data["templates"]?.ToObject<SceneTemplate[]>();
                if ((int?)data["schema"]!=1||signals==null||signals.Length is <1 or >8||
                    signals.Any(s=>s==null||!Name(s.Id,36)||!Name(s.Title,12)||!Enum.IsDefined(typeof(SignalTarget),s.Target))||
                    signals.Select(s=>s.Id).Distinct().Count()!=signals.Length||templates==null||templates.Length!=3||
                    templates.Any(t=>!SceneLayout.Valid(t)||!SceneLayout.Complete(t))||
                    templates.Select(t=>t.Scene).Distinct().Count()!=templates.Length)
                    return Fail<Unit>(CoreErrorCode.InvalidInput,"战术信号或场景模板无效。");
                world.presets=templates.ToDictionary(t=>t.Scene);
                world.presetSignals=signals;
            }
            catch(Exception ex) when (ex is Newtonsoft.Json.JsonException or ArgumentException or FormatException or OverflowException or InvalidCastException)
            {return Fail<Unit>(CoreErrorCode.InvalidInput,ex.GetBaseException().Message);}
            world.presetOwner=actor;world.presetReference=definition;
            world.content.ResourcesChanged+=world.CheckPresets;
            actor.OnClose(world.ClearPresets);
            world.CheckPresets();
            return Ok();
        }

        public Result<Unit> BindSceneEditor(Func<ScopeRef,string,bool> enabled,
            Func<ScopeRef,NativeScene,Result<SettingSnapshot>> read,
            Func<ScopeRef,SettingSnapshot,string?,Result<Unit>> save)
        {
            var ok=actor.CheckControl();
            if(!ok.IsSuccess)return ok;
            if(!actor.ToolRuntime())return Fail<Unit>(CoreErrorCode.NotAuthorized,"场景设置只能由工具会话绑定。");
            if(enabled==null||read==null||save==null)return Fail<Unit>(CoreErrorCode.InvalidInput,"缺少布局读写入口。");
            if(world.sceneTools is {} prior)
                return prior.Owner==actor&&prior.Enabled==enabled&&prior.Save==save&&prior.Read==read?Ok():
                    Fail<Unit>(CoreErrorCode.Conflict,"本会话已有场景工具。");
            world.sceneTools=new SceneTools{Owner=actor,Enabled=enabled,Read=read,Save=save};
            world.settings.Changed+=world.SceneSettingsChanged;
            actor.OnClose(world.CloseSceneTools);
            return Ok();
        }
    }
    internal bool SceneCaptures=>editor?.Editing==true||tactics?.Captures==true;
    private void SceneSettingsChanged()
    {
        if(sceneTools!=null)sceneTools.Dirty=true;
        editor?.Invalidate();
    }
    private void CloseSceneTools()
    {
        settings.Changed-=SceneSettingsChanged;
        tactics?.Dispose();tactics=null;editor?.Dispose();editor=null;sceneTools=null;
    }
    private void CloseScenes()
    {
        CloseSceneTools();merchant.Clear();companion.Clear();cast.Clear();shopCounter=null;shopKey="";
    }
    internal void TickScenes(BreaksUI? rest,bool busy,bool battleBlocked)
    {
        if(closed||signals==null||Time.unscaledTime<sceneRetry)return;
        try
        {
            TickMerchant();
            var ui=UIManager.Instance;
            if(ui==null||!owner.HasLocalPlayer)
            {
                companion.Clear();tactics?.Dispose();tactics=null;editor?.Dispose();editor=null;return;
            }
            var playerId=owner.LocalPlayer.Id;
            if(Time.unscaledTime>=nextScenePoll)
            {
                nextScenePoll=Time.unscaledTime+.16f;
                lobbyPage=ui.GetUI<GameEntryUI>("GameEntryUI");
                battlePage=ui.GetUI<FightUI>("FightUI");
                mapPage=ui.GetUI<MapSelectUI>("MapSelectUI");
                shopPage=ui.GetUI<ShopUI>("ShopUI");
                settingsPage=ui.GetUI<SettingUI>("SettingUI");
            }
            var lobby=lobbyPage;
            if(lobby==null||!lobby.isActiveAndEnabled)lobby=null;
            var fight=battlePage;
            if(fight==null||!fight.isActiveAndEnabled||FightUI.IsReset||FightManager.Instance==null||FightManager.Instance.IsFake)fight=null;
            if(rest==null||!rest.isActiveAndEnabled)rest=null;
            if(cast.Count>0)TickCompanion(lobby,rest,playerId);
            var tools=sceneTools;
            if(tools==null||!tools.Owner.IsActive)return;
            tools.Refresh(playerId);
            busy|=ui.InputObj!=null||ui.WindowObj!=null||settingsPage!=null&&settingsPage.isActiveAndEnabled;
            var scope=signals.CurrentBattle;
            var emoji=fight!=null&&scope.HasValue&&hasPresets&&tools.Tactics&&!busy&&!battleBlocked?
                fight.transform.Find("EmojiPanelUI/Button") as RectTransform:null;
            if(emoji==null||!emoji.gameObject.activeInHierarchy||tactics?.Matches(emoji,playerId)!=true||!scope.Equals(tactics.Scope))
            {
                tactics?.Dispose();tactics=null;
                if(emoji!=null&&emoji.gameObject.activeInHierarchy&&FightPlayer.Instance?.Status?.InstanceId==playerId)
                    tactics=new TacticalPanel(network,presetSignals,emoji,(RectTransform)fight!.transform,playerId,scope!.Value)
                        {Observed=TacticalSignalObserved};
            }
            tactics?.Tick();

            var shop=shopPage;
            if(shop==null||!shop.isActiveAndEnabled||shop.GetType()!=typeof(ShopUI))shop=null;
            var scene=shop!=null?NativeScene.Shop:rest!=null?NativeScene.Rest:NativeScene.Preparation;
            Transform? target=shop!=null?shop.transform:rest!=null?rest.transform:lobby!=null?lobby.transform:null;
            if(!tools.Workshop||fight!=null)target=null;
            if(target==null||editor?.Matches(target,playerId)!=true)
            {
                editor?.Dispose();editor=null;
                if(target is RectTransform root)editor=new SceneEditor(root,tools,hasPresets?presets[scene]:SceneLayout.Native(scene),playerId);
            }
            editor?.Tick(busy);
        }
        catch(Exception e)
        {
            sceneRetry=Time.unscaledTime+2;
            tactics?.Dispose();tactics=null;editor?.Dispose();editor=null;companion.Clear();merchant.Clear();
            Diag.For(log,"presentation.scene-unavailable")?.Write(("reason",e.GetBaseException()));
        }
    }
}

internal static class UnitScreen
{
    internal static Vector2 Local(RectTransform page,Vector2 screen)
    {
        var canvas=page.GetComponentInParent<Canvas>();
        var camera=canvas!=null&&canvas.rootCanvas.renderMode!=RenderMode.ScreenSpaceOverlay?canvas.rootCanvas.worldCamera??Camera.main:null;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(page,screen,camera,out var point);
        return point;
    }
    internal static bool TryRect(StatusManager body,out Rect rect)
    {
        rect=default;
        var camera=Camera.main;
        if(body==null||body.CurHp<=0||body.state==IStatusManager.State.Dead||!body.gameObject.activeInHierarchy||camera==null)return false;
        var collider=body.GetComponent<BoxCollider>();
        var box=collider!=null&&collider.enabled?collider.bounds:body.transform.Find("body")?.GetComponent<SpriteRenderer>()?.bounds??default;
        if(box.size.y<=0)return false;
        var a=camera.WorldToScreenPoint(box.min);
        var b=camera.WorldToScreenPoint(box.max);
        if(a.z<=0||b.z<=0)return false;
        rect=Rect.MinMaxRect(Mathf.Min(a.x,b.x),Mathf.Min(a.y,b.y),Mathf.Max(a.x,b.x),Mathf.Max(a.y,b.y));
        return rect.width>0&&rect.height>0;
    }
}
