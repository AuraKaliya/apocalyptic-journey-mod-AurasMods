using System;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation;
using Aura.Core.Presentation.Media;

namespace Aura.Stage05.Tests;

internal static class MarketPageChecks
{
    internal static void Run()
    {
        static void Check(bool valid,string message)
        {
            if(!valid)throw new InvalidOperationException(message);
        }
        for(int slots=1;slots<=24;slots++)
        {
            int pages=MarketPage.PageCount(slots,MarketPage.Columns);
            var visible=Enumerable.Range(0,pages).SelectMany(page=>
                Enumerable.Range(0,slots).Skip(page*MarketPage.Columns).Take(MarketPage.Columns));
            Check(visible.SequenceEqual(Enumerable.Range(0,slots)),"Stock paging skipped or repeated a slot.");
        }
        Check(MarketPage.PageCount(0,MarketPage.BackpackSize)==1&&MarketPage.PageCount(7,MarketPage.BackpackSize)==2,
            "Empty or paged backpack is inaccessible.");
        var shop=new MarketPage{Title="次元商店"};
        var blocked=shop.Command("Sold","本局已购",false);
        var refresh=shop.Command("Refresh","刷新  1");
        var node=shop.Publish();
        Check(MarketPage.TryGet(node,out var snapshot)&&ReferenceEquals(snapshot,shop)&&
            !MarketPage.TryGet(new ViewComponent(node.Key,ComponentKind.Column),out _),
            "A component name was mistaken for a market instance.");
        Check(node.Children.Contains(blocked)&&!blocked.Enabled&&node.Children.Contains(refresh)&&refresh.Enabled&&
            node.Children.Single(c=>c.Key=="Close").Text=="离开商店","Displayed controls lost their input state.");
        var asking=new MarketPage();
        asking.Command("Buy","8");
        asking.Command("SalePrev","上一页");
        asking.Confirm=asking.Command("SaleYes","确认出售");
        var modal=asking.Publish();
        Check(modal.Children.Select(c=>c.Key).SequenceEqual(new[]{"Close","SaleYes"})&&
            modal.Children.First().Text=="取消","A covered stock or inventory control can still transact.");
        const float center=-15,title=115.7f,lowerExtent=4.81f*10*.5f;
        float height=MapArtworkBounds.BuildingHeight(center,title,lowerExtent);
        Check(height>190&&center+height/2<=title-lowerExtent-7.99f&&
            MapArtworkBounds.BuildingHeight(center,200,lowerExtent)==238,
            "The opaque building image covers the native title or exceeds the native card.");
        Console.WriteLine("market view: paged stock, snapshot identity, disabled prices, modal isolation, map ribbon clearance");
    }
}
