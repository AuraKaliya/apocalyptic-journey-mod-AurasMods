using System;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Presentation;
using Aura.Core.GUI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private readonly ConditionalWeakTable<Widget,MarketRenderer> marketViews=new();
    private MarketSurface? openMarket;
    private MarketSurface? ActiveMarket=>openMarket!=null&&overlayFocus!=null&&openMarket.isActiveAndEnabled&&
        openMarket.transform.IsChildOf(overlayFocus.transform)?openMarket:null;
    private bool MarketReader(Transform t)=>MarketTools(t)&&views.Gui.Detail?.Browsing==true;

    private bool DrawMarket(Widget widget)
    {
        if(!MarketPage.TryGet(widget.Data,out var page))return false;
        var market=new MarketRenderer(this,widget);
        marketViews.Add(widget,market);openMarket=market.Surface;market.Bind(page);
        nativeChanged=true;
        return true;
    }

    private bool TryPatchMarket(Mounted tree,ViewHost.Instance next)
    {
        if(!MarketPage.TryGet(next.Root,out var page)||tree.Root==null||tree.Instance.Owner!=next.Owner||
            tree.Definition!=next.View.Definition||!tree.Widgets.TryGetValue(next.Root.Key,out var widget)||
            widget.Object==null||widget.Object.transform.parent!=tree.Root.transform||
            !marketViews.TryGetValue(widget,out var market))return false;
        tree.Instance=next;widget.Binding=next;widget.Data=next.Root;
        market.Bind(page);navigationRoot=null;
        return true;
    }

    // Only borrow art and type from the host prefab. Instantiating ShopUI, ShopItem or their
    // listeners would also open the native stock, deduct gold and write the native shop save.
    private sealed partial class MarketRenderer : IMarketSkin
    {
        private readonly UnityViewHost host;
        private readonly Widget widget;
        private readonly Transform? source,template;
        internal readonly MarketSurface Surface;
        public TMP_FontAsset? Font {get;}
        public CommonTheme Theme=>host.common.Theme!;
        public float Height(TMP_Text label,string text,float width)=>label.GetPreferredValues(text,width,10000).y;
        private long revision;
        internal MarketRenderer(UnityViewHost host,Widget widget)
        {
            this.host=host;this.widget=widget;
            try
            {
                var prefab=ResourceLoader.Load<GameObject>("UI/ShopUI");
                if(prefab!=null)
                {
                    source=prefab.transform;
                    template=prefab.GetComponent<ShopUI>()?.ItemPrefab?.transform;
                    Font=source.Find("Content/List View Custom/Title")?.GetComponent<TMP_Text>()?.font;
                }
            }
            catch(Exception error){Unavailable("UI/ShopUI",error);}
            Surface=MarketSurface.Create(widget.Object.transform,this,()=>host.Live(widget),
                key=>host.Result(host.views.Input(widget.Binding,key)),InvalidateMarketTools);
            Surface.OwnsToolFocus=t=>t.GetComponentInParent<FloatingToolbar>() is {} bar&&bar.Source==Surface.ToolHost;
        }
        private void InvalidateMarketTools()
        {
            host.navigationRoot=null;
            host.nativeChanged=true;
            if(Surface!=null&&!Surface.Browsing&&host.toolbox!=null&&host.toolbox.Source==Surface.ToolHost)
                host.toolbox.gameObject.SetActive(false);
        }
        private void Unavailable(string key,Exception error)=>Diag.For(host.log,"gui.market.art-unavailable")?
            .Write(("asset",key),("reason",error.GetBaseException()));
        private static Sprite? Pic(Transform? root,string path)=>root!=null?root.Find(path)?.GetComponent<Image>()?.sprite:null;
        public Sprite? Native(string key)=>key switch
        {
            "BackGround"=>Pic(source,"BackGround"),
            "Merchant"=>Pic(source,"Content/Charactor"),
            "Shelves"=>Pic(source,"Content/List View Custom"),
            "Backpack"=>Pic(source,"Content/Backpack"),
            "Exit"=>Pic(source,"ExitButton/Normal"),
            "Base"=>Pic(template,"Item/background"),
            "Frame"=>Pic(template,"Item/Normal/frame"),
            "Rank"=>Pic(template,"Item/RarityList/1"),
            "@coin"=>Pic(source,"Content/Backpack/Money/icon")??Pic(template,"val/Icon"),
            _=>null
        };
        internal void Bind(MarketPage page)
        {
            revision=host.resourceRevision();
            Surface.Bind(page);
            host.appearances.ObserveMarket(page.MarketKey,Surface.ToolHost.Find("Merchant")?.GetComponent<Image>());
        }
    }
}
