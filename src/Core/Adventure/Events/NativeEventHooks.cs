using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Adventure.Events;
using Aura.Core.Api.Hosting;
using Data.Save;
using HarmonyLib;
using Michsky.MUIP;
using Mirror;
using UnityEngine;
using UnityEngine.Events;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Events
{
    internal sealed class NativeEventHooks:IDisposable
    {
        private const string PatchId="Aura.Core.Adventure.Events";
        private static NativeEventHooks? live;
        private readonly Harmony patches=new Harmony(PatchId);
        private readonly MethodInfo serverReset=AccessTools.DeclaredMethod(typeof(MapManager),"UserCode_ResetEvent",Type.EmptyTypes)
            ??throw new MissingMethodException(nameof(MapManager),"UserCode_ResetEvent");
        private readonly AdventureEventService service;
        private readonly Action<string> log;
        private NativeEventWindow? current;
        // Each actual server broadcast starts a new event, including revisits to the same
        // node. Its wait belongs to the adventure, not the first player's short-lived UI.
        private sealed class EventWait
        {
            internal readonly MapManager Map;
            internal readonly object Mode;
            internal readonly ScopeRef Adventure;
            internal readonly long Visit;
            internal EventWait(MapManager map,ScopeRef adventure,long visit)
            {Map=map;Mode=map.ModeMapManager;Adventure=adventure;Visit=visit;}
        }
        private EventWait? wait;
        private long visit;
        private readonly ConditionalWeakTable<EventUI,object> returned=new ConditionalWeakTable<EventUI,object>();
        private readonly ConditionalWeakTable<EventUI,object> retired=new ConditionalWeakTable<EventUI,object>();
        private sealed class ShopOrigin
        {
            internal readonly EventUI? View;internal readonly NativeEventWindow? Page;
            internal ShopOrigin(EventUI? view,NativeEventWindow? page){View=view;Page=page;}
        }
        private readonly ConditionalWeakTable<ShopUI,ShopOrigin> shopOwners=new ConditionalWeakTable<ShopUI,ShopOrigin>();
        private ShopUI? closingShop;
        internal NativeEventHooks(AdventureEventService service,Action<string> log)
        {this.service=service;this.log=log;live=this;
            void Patch(string method,string? before,string? after)
            {var target=AccessTools.Method(typeof(EventUI),method)??throw new MissingMethodException(typeof(EventUI).Name,method);
                patches.Patch(target,before==null?null:new HarmonyMethod(typeof(NativeEventHooks),before),after==null?null:new HarmonyMethod(typeof(NativeEventHooks),after));}
            try
            {
                // 25641160: these are the three Mirror broadcast bodies, after any mode
                // routing. SlotMachineManager's local-only load is intentionally left alone.
                foreach(var type in new[]{typeof(Witch.NormalMapManager),typeof(Witch.TeachMapManager),typeof(Witch.SublimationManager)})
                    patches.Patch(AccessTools.DeclaredMethod(type,"$Rougamo_RpcLoadMap",new[]{typeof(string),typeof(string)}),
                        prefix:new HarmonyMethod(typeof(NativeEventHooks),nameof(BeforeBroadcast)));
                patches.Patch(serverReset,
                    prefix:new HarmonyMethod(typeof(NativeEventHooks),nameof(BeforeServerReset)));
                patches.Patch(AccessTools.DeclaredMethod(typeof(MapManager),nameof(MapManager.RpcTryChange),Type.EmptyTypes),
                    prefix:new HarmonyMethod(typeof(NativeEventHooks),nameof(FinishWait)));
                Patch("ShowChoices",nameof(BeforeOptions),nameof(AfterOptions));Patch("TryChangeMap",nameof(BeforeMapReturn),null);Patch("OnDestroy",nameof(BeforeDestroy),null);
                patches.Patch(AccessTools.Method(typeof(Witch.UI.UIBase),"Close"),prefix:new HarmonyMethod(typeof(NativeEventHooks),nameof(ClosingWindow)));
                patches.Patch(AccessTools.Method(typeof(Witch.UI.UIBase),"OnEnable"),postfix:new HarmonyMethod(typeof(NativeEventHooks),nameof(OpenedWindow)));
                patches.Patch(AccessTools.Method(typeof(ShopUI),"OnDestroy"),prefix:new HarmonyMethod(typeof(NativeEventHooks),nameof(BeforeShopClose)),
                    finalizer:new HarmonyMethod(typeof(NativeEventHooks),nameof(AfterShopClose)));
            }
            catch{Dispose();throw;}
        }
        private static void BeforeBroadcast(NetworkBehaviour __instance,string __0)
        {
            var owner=live;
            if(owner==null||!NetworkServer.active||!__instance.isServer)return;
            var map=MapManager.Instance;
            if(map==null||!map.isServer)return;
            var route=map.ModeMapManager is Modes.ModeManagerProxy proxy?proxy.Base:map.ModeMapManager;
            if(!ReferenceEquals(route,__instance))return;
            owner.wait=null;
            if(__0!="event"||NetworkServer.connections.Count<2||owner.service.HostedAdventure() is not ScopeRef scope)return;
            // ShowEventUI also sends CmdEventWait when ShowUI fails before Awake.
            // Initialize through the server body before dispatch, while no visit is guarded.
            try{owner.serverReset.Invoke(map,null);}
            catch(Exception ex)
            {Diag.For(owner.log, "event.wait-init-failed")?.Write(("reason", ex.GetBaseException()));return;}
            if(map.eventWait!=0||map.eventDone!=0)
            {Diag.For(owner.log, "event.wait-init-failed")?.Write(("reason", "native-counters-not-reset"));return;}
            owner.wait=new EventWait(map,scope,++owner.visit);
            Diag.For(owner.log, "event.wait-open")?.Write(("adventure", scope.InstanceId), ("visit", owner.visit), ("mode", __instance.GetType().Name));
        }
        private static bool BeforeServerReset(MapManager __instance)
        {
            var owner=live;
            if(owner?.wait is not EventWait w||!NetworkServer.active||!__instance.isServer||
                !ReferenceEquals(__instance,w.Map)||!ReferenceEquals(MapManager.Instance,w.Map)||
                !ReferenceEquals(__instance.ModeMapManager,w.Mode)||!w.Adventure.Equals(owner.service.HostedAdventure()))return true;
            // Every EventUI.Awake sends ResetEvent. The broadcast already initialized
            // the counters. Keep all native completion, announcement and quorum checks.
            Diag.For(owner.log, "event.wait-preserved")?.Write(
                ("adventure", w.Adventure.InstanceId), ("visit", w.Visit), ("waiting", __instance.eventWait),
                ("done", __instance.eventDone), ("members", NetworkServer.connections.Count));
            return false;
        }
        private static void FinishWait(MapManager __instance)
        {
            var owner=live;
            if(owner?.wait is EventWait w&&ReferenceEquals(w.Map,__instance))owner.wait=null;
        }
        internal void ReleaseWait(ScopeRef scope){if(wait?.Adventure.Equals(scope)==true)wait=null;}
        private static bool BeforeOptions(EventUI __instance,ref bool __state)
        {
            var owner=live;if(owner==null)return true;
            try
            {
                owner.service.End();var next=new NativeEventWindow(__instance,owner.service);owner.current=next;
                __state=owner.service.Open(next);
                if(!owner.service.OwnsWindow(next)&&ReferenceEquals(owner.current,next)){owner.current=null;next.Release();}
                return !__state;
            }
            catch(Exception ex){owner.current?.Release();owner.current=null;owner.service.End();Diag.For(owner.log, "event.native-read-failed")?.Write(("reason", ex.GetBaseException()));return true;}
        }
        private static void AfterOptions(EventUI __instance,bool __state)
        {var owner=live;if(owner?.current?.Matches(__instance)!=true||__state)return;owner.service.BindOriginal(owner.current);}
        private static bool BeforeMapReturn(EventUI __instance)
        {var owner=live;if(owner==null)return true;
            var window=owner.current;
            if(owner.closingShop!=null&&owner.shopOwners.TryGetValue(owner.closingShop,out var shop)&&
               (!ReferenceEquals(shop.View,__instance)||shop.Page!=null&&(!ReferenceEquals(shop.Page,window)||!owner.service.OwnsWindow(shop.Page))))return false;
            if(owner.retired.TryGetValue(__instance,out _)||owner.returned.TryGetValue(__instance,out _))return false;
            if(window==null||!window.Matches(__instance)||!owner.service.OwnsWindow(window))return true;
            owner.returned.Add(__instance,new object());window.Leaving=true;return true;}
        internal void AcceptWindow(NativeEventWindow next)
        {if(ReferenceEquals(current,next)){retired.Remove(next.View);returned.Remove(next.View);}}
        internal void ReleaseWindow(NativeEventWindow previous)
        {
            previous.Release();
            if(ReferenceEquals(current,previous))current=null;
            if(current==null||!current.Matches(previous.View))retired.GetValue(previous.View,_=>new object());
        }
        private static void ClosingWindow(Witch.UI.UIBase __instance)
        {
            var owner=live;if(owner==null||!(__instance is EventUI view))return;
            if(owner.current?.Matches(view)!=true)return;
            owner.service.End();
        }
        private static void OpenedWindow(Witch.UI.UIBase __instance)
        {
            if(live==null)return;
            if(__instance is ShopUI shop)live.shopOwners.GetValue(shop,_=>
            {
                var source=Witch.UI.UIManager.Instance?.GetUI<EventUI>("EventUI");var page=live.current;
                return new ShopOrigin(source,page!=null&&ReferenceEquals(source,page.View)&&live.service.OwnsWindow(page)?page:null);
            });
        }
        private static void BeforeShopClose(ShopUI __instance,ref ShopUI? __state)
        {if(live!=null){__state=live.closingShop;live.closingShop=__instance;}}
        private static void AfterShopClose(ShopUI? __state){if(live!=null)live.closingShop=__state;}
        private static void BeforeDestroy(EventUI __instance)
        {var owner=live;if(owner?.current?.Matches(__instance)==true)owner.service.End();}
        public void Dispose(){if(live==this)live=null;wait=null;patches.UnpatchAll(PatchId);current?.Release();current=null;}
    }

    internal sealed class NativeEventWindow:IEventWindow
    {
        private static readonly FieldInfo Config=AccessTools.Field(typeof(EventUI),"dataConfig");
        private static readonly FieldInfo NativeChoices=AccessTools.Field(typeof(EventUI),"choiceList");
        private static readonly MethodInfo Click=AccessTools.Method(typeof(EventUI),"Chicked");
        private static readonly MethodInfo SetText=AccessTools.Method(typeof(EventUI),"SetAllText");
        private static readonly MethodInfo Reveal=AccessTools.Method(typeof(EventUI),"RevealChoices");
        private static readonly MethodInfo ClickFx=AccessTools.Method(typeof(EventUI),"ButtonClickEffect");
        private readonly EventUI view;private readonly DataConfig data;private readonly AdventureEventService owner;
        private readonly List<ButtonManager> touched=new List<ButtonManager>();private readonly List<GameObject> extras=new List<GameObject>();
        private GameObject? trigger;private bool released;
        internal bool Leaving;
        internal NativeEventWindow(EventUI view,AdventureEventService owner)
        {this.view=view;this.owner=owner;data=(DataConfig)Config.GetValue(view);}
        internal bool Matches(EventUI target)=>ReferenceEquals(view,target);
        internal EventUI View=>view;
        public string Definition=>data.data["Id"];
        public string Node=>"map/"+MapManager.Instance.Level;
        public string Save=>owner.SaveIdentity();
        public int Wallet=>RoleTable.Instance.Money;
        private Transform Selector=>view.transform.Find("Windows/Map0/Content/Selector");
        public IEnumerable<int> NativeBranches()=>Enumerable.Range(1,10).Where(i=>data.data.TryGetValue(i+"Script",out var script)&&!string.IsNullOrEmpty(script));
        public EventOption[] Options()=>Enumerable.Range(1,10).Where(i=>data.Vars.TryGetValue("Choice"+i,out var value)&&value!="0").Take(4).Select(i=>
            new EventOption("Game/"+i,data.data.Localize(i+"Describe"),disabledReason:data.Vars["Choice"+i]=="2"?"原生选项已锁定":null,nativeIndex:i)).ToArray();
        public bool HasBranch(string definition)=>Singleton<GameConfigManager>.Instance.GetTable(DataType.Event)?.GetOneById(definition)!=null;
        public void Enter()=>view.Entry();
        public void FinishTeam()=>view.TryChangeMap();
        public void Notify(string message)=>Witch.UI.UIManager.Instance?.GetUI<CaptionUI>("CaptionUI")?.ShowCaption(message,CaptionStyle.Top,1f,1.5f,3);
        public void Run(EventOption option)
        {
            if(released||Leaving)throw new InvalidOperationException("Event window has closed.");
            if(option.Gold>0){if(Wallet<option.Gold)throw new InvalidOperationException("Insufficient native wallet.");RoleTable.Instance.Money-=option.Gold;}
            if(option.NativeIndex.HasValue){var button=trigger??ButtonFor(option.Id)?.gameObject??Selector.Find("option1").gameObject;
                ClickFx.Invoke(view,new object[]{button.transform});Click.Invoke(view,new object[]{button,option.NativeIndex.Value.ToString()});}
            else view.Init(option.Branch);
        }
        private readonly Dictionary<string,ButtonManager> buttons=new Dictionary<string,ButtonManager>(StringComparer.Ordinal);
        private ButtonManager? ButtonFor(string id)=>buttons.TryGetValue(id,out var button)?button:null;
        internal void BindOriginal(EventPageModel model,Action<string> choose)
        {
            for(int i=0;i<model.Options.Count;i++)
            {var option=model.Options[i];var button=Selector.Find("option"+(i+1)).GetComponent<ButtonManager>();buttons[option.Id]=button;
                if(option.DisabledReason==null)Bind(button,()=>{trigger=button.gameObject;try{choose(option.Id);}finally{trigger=null;}});}
        }
        private void Bind(ButtonManager button,Action action)
        {button.onClick.RemoveAllListeners();button.onClick=new UnityEvent();button.onClick.AddListener(()=>{if(!released)action();});touched.Add(button);}
        internal void Release(){if(released)return;released=true;foreach(var button in touched)if(button!=null)button.onClick.RemoveAllListeners();foreach(var item in extras)if(item!=null)UnityEngine.Object.Destroy(item);extras.Clear();touched.Clear();buttons.Clear();}
        public void Show(EventPageModel model,Action<string> choose)
        {
            var selector=Selector;var native=(List<Tuple<string,string>>)NativeChoices.GetValue(view);
            ButtonManager? previous=null,next=null;
            void Draw(int page)
            {
                if(released)return;native.Clear();buttons.Clear();
                for(int i=0;i<4;i++)
                {
                    var control=selector.Find("option"+(i+1)).GetComponent<ButtonManager>();int pos=4*page+i;
                    control.onClick.RemoveAllListeners();control.gameObject.SetActive(pos<model.Options.Count);
                    if(pos>=model.Options.Count)continue;
                    var o=model.Options[pos];native.Add(Tuple.Create((o.NativeIndex??(i+1)).ToString(),o.DisabledReason==null?"1":"2"));buttons[o.Id]=control;
                    SetText.Invoke(view,new object[]{control.transform,"Description",o.Label+(o.Gold>0?"　"+o.Gold+" 金币":"")+(o.DisabledReason==null?"":"　"+o.DisabledReason)});
                    control.Interactable(o.DisabledReason==null);
                    Bind(control,()=>{if(o.DisabledReason!=null)return;trigger=control.gameObject;try{choose(o.Id);}finally{trigger=null;}});
                }
                if(previous!=null){previous.Interactable(page>0);Bind(previous,()=>{if(page>0)Draw(page-1);});}
                if(next!=null){next.Interactable((page+1)*4<model.Options.Count);Bind(next,()=>{if((page+1)*4<model.Options.Count)Draw(page+1);});}
                if(page>0)Reveal.Invoke(view,null);
            }
            ButtonManager Extra(string id,string label)
            {
                var go=UnityEngine.Object.Instantiate(selector.Find("option1").gameObject,selector);go.name="Aura."+id;go.SetActive(true);extras.Add(go);
                SetText.Invoke(view,new object[]{go.transform,"Description",label});return go.GetComponent<ButtonManager>();
            }
            if(model.Options.Count>4){previous=Extra("Previous","上一页");next=Extra("Next","下一页");}
            Draw(0);
            if(model.Options.Count==0 && model.OnEmpty==EmptyEventAction.Block){var reason=Extra("Blocked",model.EmptyArgument!);reason.Interactable(false);}
        }
    }
}
