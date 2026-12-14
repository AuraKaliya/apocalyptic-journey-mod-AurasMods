using System;
using Aura.Core.GUI;
using Aura.Core.Presentation.Media;

namespace Aura.Content.Tests;

internal static class GuiResourceChecks
{
    private sealed class Picture : IDisposable
    {
        internal int Releases;
        public void Dispose()=>Releases++;
    }

    private static void Check(bool ok,string reason)
    {if(!ok)throw new InvalidOperationException(reason);}

    internal static void Run()
    {
        using var pool=new ResourceLeases<string,Picture>(error=>throw error);
        int created=0;
        ResourceLease<Picture> Load(string key)=>pool.Acquire(key,()=>{created++;return new Picture();});
        using var book=new GuiResourceSet<string,Picture>();
        using var map=new GuiResourceSet<string,Picture>();
        var shared=book.Get("portrait",Load)!;
        Check(ReferenceEquals(shared,map.Replace("slot",Load("portrait")))&&created==1,
            "The archive and toolbar did not share the same image.");
        book.Clear();
        Check(ReferenceEquals(shared,map.Replace("slot",Load("portrait")))&&shared.Releases==0,
            "Refreshing an unchanged toolbar icon dropped its last lease.");
        var changed=map.Replace("slot",Load("override"))!;
        Check(shared.Releases==1&&changed.Releases==0&&pool.Held==1,
            "Replacing a dynamic icon failed to retire only the previous image.");
        map.Replace("slot",null);
        Check(changed.Releases==1&&pool.Held==0,"Falling back to text retained the previous icon.");

        using var shop=new GuiResourceSet<string,Picture>();
        var first=shop.Get("first",Load)!;
        var second=shop.Get("second",Load)!;
        shop.Rebind(()=>
        {
            Check(ReferenceEquals(second,shop.Get("second",Load)),"A retained market item reopened its image.");
            shop.Get("third",Load);
        });
        Check(first.Releases==1&&second.Releases==0&&pool.Held==2,
            "Market pagination failed to release precisely the images that left the page.");
        var held=book.Get("second",Load)!;
        try
        {
            shop.Rebind(()=>{shop.Get("fourth",Load);throw new FormatException("invalid page");});
            throw new InvalidOperationException("A failed paint did not propagate.");
        }
        catch(FormatException) { }
        Check(pool.Held==1&&ReferenceEquals(held,second)&&held.Releases==0,
            "Failed page paint leaked new images or disposed an image still displayed elsewhere.");
        Check(shop.Get("retry",_=>null)==null&&shop.Get("retry",Load)!=null,
            "A missing image remained cached after its provider recovered.");
        book.Dispose();
        shop.Dispose();
        shop.Dispose();
        Check(held.Releases==1&&shop.Replace("late",Load("late"))==null&&pool.Held==0,
            "A repeated teardown or late binding left an owned image alive.");
    }
}
