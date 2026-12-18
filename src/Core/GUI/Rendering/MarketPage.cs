using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Presentation;

// One snapshot per render. The view owns no game objects, inventory records, payment
// delegates or addresses of network peers. Only the published controls accept input.
internal sealed class MarketPage
{
    internal const int Columns=3,BackpackSize=6;
    internal sealed class Lot
    {
        internal string Name="",Icon="",Description="",Rarity="",Cost="",Location="";
        internal string Card="",Tags="",Summary="";
        internal bool Curse;
        internal ViewComponent? Price,Unequip;
        internal bool Short,HasPrice;
    }
    internal sealed class Currency
    {
        internal string Name="",Icon="",Alternative="";
        internal int Amount;
    }
    private static readonly ConditionalWeakTable<ViewComponent,MarketPage> pages=new();
    private readonly List<ViewComponent> controls=new();
    internal readonly List<Lot> Cards=new(),Relics=new(),Backpack=new();
    internal string Title="商店",Status="",Confirmation="";
    internal readonly Currency Payment=new(),Proceeds=new();
    internal int StockNumber,StockTotal,PackNumber,PackTotal;
    internal ViewComponent? Refresh,PrevStock,NextStock,PrevPack,NextPack,Confirm;
    internal ViewComponent Close=null!;
    internal bool Short,HasBackpack,Busy;
    internal static int PageCount(int count,int size)=>Math.Max(1,(count+size-1)/size);
    internal ViewComponent Command(string key,string text,bool enabled=true,string? accessibleName=null)
    {
        var button=new ViewComponent(key,ComponentKind.Button,text,enabled:enabled,accessibleName:accessibleName);
        controls.Add(button);return button;
    }
    internal ViewComponent Publish()
    {
        Close=Command("Close",Confirm==null?"离开商店":"取消");
        IEnumerable<ViewComponent> visible=Confirm!=null?new[]{Close,Confirm}:controls;
        var root=new ViewComponent("Market",ComponentKind.Column,children:visible,accessibleName:Title);
        pages.Add(root,this);
        return root;
    }
    internal static bool TryGet(ViewComponent root,out MarketPage page)=>pages.TryGetValue(root,out page!);
}
