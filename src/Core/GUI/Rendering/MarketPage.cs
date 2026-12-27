using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Presentation;

// One snapshot per render. The view owns no game objects, inventory records, payment
// delegates or addresses of network peers. Only the published controls accept input.
internal sealed class MarketPage : MarketSheet
{
    internal string MarketKey="";
    private static readonly ConditionalWeakTable<ViewComponent,MarketPage> pages=new();
    private readonly List<ViewComponent> controls=new();
    internal static int PageCount(int count,int size)=>Math.Max(1,(count+size-1)/size);
    internal CommandSpec Command(string key,string text,bool enabled=true,string? accessibleName=null)
    {
        var button=new ViewComponent(key,ComponentKind.Button,text,enabled:enabled,accessibleName:accessibleName);
        controls.Add(button);return new CommandSpec(key,text,enabled);
    }
    internal ViewComponent Publish()
    {
        Close=Command("Close",Confirm==null?"离开商店":"取消");
        Organize();
        IEnumerable<ViewComponent> visible=Confirm!=null?
            new[]{controls[controls.Count-1],controls.Find(c=>c.Key==Confirm.Key)!}:controls;
        var root=new ViewComponent("Market",ComponentKind.Column,children:visible,accessibleName:Title);
        pages.Add(root,this);
        return root;
    }
    internal static bool TryGet(ViewComponent root,out MarketPage page)=>pages.TryGetValue(root,out page!);
}
