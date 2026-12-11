using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Shop;
using Michsky.MUIP;
using UnityEngine;
using UnityEngine.Events;
using Witch.Core;
using UIManager = Witch.UI.UIManager;
using Witch.UI.Window;

namespace Aura.Core.Shop
{
    internal sealed class NativeShopHooks : MonoBehaviour
    {
        private static NativeShopHooks? current;
        private ShopService service=null!;
        private Action<string> log=null!;
        private readonly Dictionary<int,NativeShopWindow> windows=new Dictionary<int,NativeShopWindow>();
        private readonly Dictionary<int,Lease> buttons=new Dictionary<int,Lease>();
        private readonly HashSet<int> building=new HashSet<int>();
        private bool binding;
        private float nextPoll;
        private sealed class Lease
        {
            internal readonly ButtonManager Button;
            internal readonly UnityEvent Source,Gate;
            internal readonly Dictionary<int,UnityEventCallState> Disabled;
            internal ShopQuote Quote;
            internal bool Active=true;
            internal Lease(ButtonManager button,UnityEvent source,ShopQuote quote,Dictionary<int,UnityEventCallState> disabled)
            {Button=button;Source=source;Gate=new UnityEvent();Quote=quote;Disabled=disabled;}
        }
        internal static NativeShopHooks Attach(ShopService service,Action<string> log)
        {
            var go=new GameObject("Aura.Core.Shop");DontDestroyOnLoad(go);
            var pump=go.AddComponent<NativeShopHooks>();pump.service=service;pump.log=log;current=pump;
            service.ActiveAccount=NativeShopAccount.Current;
            foreach(string type in new[]{"ShopUI","CardEnchUI","DestinyTreeUI"})
            {
                ModHookRegistry.AddBefore(type+".SetShopItems",Before);
                ModHookRegistry.AddAfter(type+".SetShopItems",Generated);
                ModHookRegistry.AddAfter(type+".Start",Painted);
                ModHookRegistry.AddAfter(type+".Awake",Painted);
                ModHookRegistry.AddBefore(type+".OnDestroy",Removed);
            }
            ModHookRegistry.AddBefore("Item.ShowFloatingWindow",SaleMenu);
            ModHookRegistry.AddAfter("ShopUI.Flushed",Painted);
            ModHookRegistry.AddAfter("ShopItem.DataUpdate",Repriced);
            return pump;
        }
        private static void Safe(Action<NativeShopHooks> action)
        {
            var c=current;if(c==null)return;
            try{action(c);}catch(Exception ex){Diag.For(c.log, "shop.native-error")?.Write(("reason", ex.GetBaseException()));}
        }
        private static void Before(ModHookContext c)=>Safe(h=>{if(c.Target is ShopUI ui){var w=h.Window(ui);if(w!=null){h.building.Add(ui.GetInstanceID());w.BeforeRebuild();}}});
        private static void Generated(ModHookContext c)=>Safe(h=>{if(c.Target is ShopUI ui){h.building.Remove(ui.GetInstanceID());h.Observe(ui,true);}});
        private static void Painted(ModHookContext c)=>Safe(h=>{if(c.Target is ShopUI ui)h.Observe(ui,false);});
        private static void Repriced(ModHookContext c)=>Safe(h=>{
            if(c.Target is ShopItem item&&item.shop!=null&&item.gameObject.activeInHierarchy&&!h.binding&&!h.building.Contains(item.shop.GetInstanceID())&&
                h.windows.TryGetValue(item.shop.GetInstanceID(),out var window)&&window.Active)h.BindButtons(window);
        });
        private static void Removed(ModHookContext c)=>Safe(h=>{if(c.Target is ShopUI ui)h.Forget(ui.GetInstanceID());});
        private static void SaleMenu(ModHookContext c)=>Safe(h=>{
            if(!(c.Target is SellItem sell)||sell.shop==null||sell.floatingWindow==null||sell.floatingWindow.buttons.Count!=1)return;
            var w=h.Window(sell.shop);var line=w?.Lines().FirstOrDefault(l=>ReferenceEquals(l.Subject,sell));
            var quote=line==null?null:h.service.QuoteNative(w!,line.Key);
            if(quote!=null)sell.floatingWindow.buttons[0].action=()=>{h.Click(quote);if(sell!=null)sell.HideFloatingWindow();};
        });
        private NativeShopWindow? Window(ShopUI ui)
        {
            if(ui==null||!ui.gameObject.activeInHierarchy||!(ui.GetType()==typeof(ShopUI)||ui is CardEnchUI||ui is DestinyTreeUI))return null;
            int key=ui.GetInstanceID();
            if(windows.TryGetValue(key,out var stored)){if(stored.Active)return stored;Forget(key);}
            var account=NativeShopAccount.Current();if(account==null)return null;
            var window=new NativeShopWindow(ui,account);windows.Add(key,window);return window;
        }
        private void Observe(ShopUI ui,bool regenerate)
        {
            var w=Window(ui);if(w==null||w.Ui.ShopTran==null||building.Contains(ui.GetInstanceID()))return;
            if(service.Discover(w,regenerate)!=null)BindButtons(w);
        }
        private void Forget(int key)
        {
            if(!windows.TryGetValue(key,out var w))return;
            foreach(var lease in buttons.Values.Where(l=>l.Button==null || (w.Ui!=null&&l.Button.transform.IsChildOf(w.Ui.transform))).ToArray())
            {Release(lease);if(lease.Button!=null)buttons.Remove(lease.Button.GetInstanceID());}
            building.Remove(key);windows.Remove(key);service.End(w);w.Close();
        }
        private static void Release(Lease lease)
        {
            lease.Active=false;
            if(lease.Button==null||!ReferenceEquals(lease.Button.onClick,lease.Gate))return;
            foreach(var pair in lease.Disabled)lease.Source.SetPersistentListenerState(pair.Key,pair.Value);
            lease.Button.onClick=lease.Source;
        }
        private void Click(ShopQuote quote)
        {
            var result=service.Click(quote);
            if(!result.IsSuccess)Diag.For(log, "shop.click-rejected")?.Write(("entry", quote.Entry?.Id), ("reason", result.Error.Message));
        }
        internal void BindButtons(IShopWindow window)
        {
            if(binding||!(window is NativeShopWindow w)||w.Ui==null)return;
            binding=true;
            try
            {
                var lines=service.NativeButtons(w,out var refresh);
                var physical=lines.Where(l=>l.Line.Subject is ShopItem).ToDictionary(l=>((ShopItem)l.Line.Subject).GetInstanceID(),l=>l.Quote);
                foreach(var button in w.Ui.GetComponentsInChildren<ButtonManager>(false))
                {
                    int key=button.GetInstanceID();
                    buttons.TryGetValue(key,out var prior);
                    var source=prior!=null&&ReferenceEquals(button.onClick,prior.Gate)?prior.Source:button.onClick;
                    var slots=new Dictionary<int,UnityEventCallState>();ShopQuote? quote=null;bool ownedButton=false;
                    for(int i=0;i<source.GetPersistentEventCount();i++)
                    {
                        var target=source.GetPersistentTarget(i);var method=source.GetPersistentMethodName(i);
                        if(target is ShopItem item && item.shop==w.Ui && (method=="TryBuy"||method=="EnchTryBuy"))
                        {ownedButton=true;physical.TryGetValue(item.GetInstanceID(),out quote);}
                        else if(target==w.Ui&&method=="Flushed"){ownedButton=true;quote=refresh;}
                        else continue;
                        slots[i]=prior!=null&&ReferenceEquals(prior.Source,source)&&prior.Disabled.TryGetValue(i,out var state)?state:source.GetPersistentListenerState(i);
                    }
                    if(quote==null)
                    {
                        if(prior!=null&&ownedButton)prior.Active=false;
                        else if(prior!=null){Release(prior);buttons.Remove(key);}
                        continue;
                    }
                    if(prior!=null&&prior.Active&&ReferenceEquals(button.onClick,prior.Gate)&&prior.Quote.Shop.Id==quote.Shop.Id&&
                        prior.Quote.Entry?.Id==quote.Entry?.Id&&(!quote.IsRefresh||prior.Quote.ShelfRevision.Value==quote.ShelfRevision.Value))
                    {prior.Quote=quote;continue;}
                    if(prior!=null)Release(prior);
                    foreach(var slot in slots.Keys)source.SetPersistentListenerState(slot,UnityEventCallState.Off);
                    var lease=new Lease(button,source,quote,slots);
                    lease.Gate.AddListener(()=>{
                        if(!lease.Active||!ReferenceEquals(current,this))return;
                        var original=lease.Quote;
                        // Forward independent listeners while the native purchase listener is gated.
                        // If one replaces the shelf, Click still checks the original item.
                        lease.Source.Invoke();
                        try{Click(original);}catch(Exception ex){Diag.For(log, "shop.click-failed")?.Write(("reason", ex.GetBaseException()));}
                    });
                    button.onClick=lease.Gate;buttons[key]=lease;
                }
            }
            finally{binding=false;}
        }
        private void Update()
        {
            if(!ReferenceEquals(current,this))return;
            Safe(h=>h.service.Tick());
            if(Time.unscaledTime<nextPoll)return;nextPoll=Time.unscaledTime+0.25f;
            Safe(h=>{
                foreach(var pair in windows.ToArray())if(!pair.Value.Active)Forget(pair.Key);
                foreach(var dead in buttons.Where(p=>p.Value.Button==null).Select(p=>p.Key).ToArray())buttons.Remove(dead);
                var manager=UIManager.Instance;if(manager==null)return;
                var ordinary=manager.GetUI<ShopUI>("ShopUI");if(ordinary!=null)Observe(ordinary,false);
                var ench=manager.GetUI<CardEnchUI>("CardEnchUI");if(ench!=null)Observe(ench,false);
                var tree=manager.GetUI<DestinyTreeUI>("DestinyTreeUI");if(tree!=null)Observe(tree,false);
                service.RestorePurchasedChoices();
            });
        }
        internal void Dispose()
        {
            if(ReferenceEquals(current,this))current=null;
            foreach(var lease in buttons.Values)Release(lease);buttons.Clear();
            foreach(var w in windows.Values)w.Close();windows.Clear();building.Clear();
            enabled=false;Destroy(gameObject);
        }
    }
}
