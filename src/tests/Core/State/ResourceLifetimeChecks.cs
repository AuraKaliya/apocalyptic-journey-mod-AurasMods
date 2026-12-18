using System;
using System.Linq;
using Aura.Core.GUI;
using Aura.Core.Presentation.Media;
using static Aura.Runtime.Tests.StateContractChecks;

namespace Aura.Runtime.Tests;

internal static class ResourceLifetimeChecks
{
    private sealed class Source : IDisposable
    {
        internal int Disposals;
        internal bool Pending,FailOnClose;
        public void Dispose()
        {
            ++Disposals;
            if(FailOnClose)throw new InvalidOperationException("simulated decoder shutdown");
        }
    }

    internal static void Run()
    {
        DisplayReuse();
        int loads=0,errors=0;
        var table=new ResourceLeases<string,Source>(_=>errors++);
        Source Load(){loads++;return new Source{Pending=true};}
        var preview=table.Acquire("first",Load);
        var audition=table.Acquire("first",Load);
        var first=preview.Value;
        Require(ReferenceEquals(first,audition.Value)&&loads==1,"two consumers must share the pending source");
        preview.Dispose();preview.Dispose();
        Require(first.Disposals==0&&audition.Active&&!preview.Active,"first owner prematurely disposed a live clip");
        audition.Value.Pending=false;
        var icon=table.Acquire("first",Load).Select(_=>"bound");
        var second=table.Acquire("replacement",Load);
        Require(icon.Value=="bound"&&loads==2&&!first.Pending,"new release aliased an old source");
        audition.Dispose();
        Require(first.Disposals==0&&icon.Active,"a derived image must retain its source");
        icon.Dispose();icon.Dispose();
        Require(first.Disposals==1&&table.Held==1,"last reference did not clean up exactly once");
        var prior=second.Value;
        var replacement=table.Acquire("replacement",Load,_=>false);
        Require(!ReferenceEquals(prior,replacement.Value)&&second.Active&&table.Held==2,"replacement discarded the in-flight owner");
        second.Dispose();
        Require(prior.Disposals==1&&replacement.Active&&table.Contains("replacement"),"old release stole new ownership");
        var current=replacement.Value;
        using(var again=table.Acquire("replacement",Load))
            Require(ReferenceEquals(again.Value,current)&&loads==3,"rebind did not share replacement");
        try {table.Acquire("missing",()=>throw new FormatException());throw new Exception("failure swallowed");}
        catch(FormatException){}
        Require(!table.Contains("missing"),"a failed creation blocked retry");
        var retry=table.Acquire("missing",Load);
        var cancelled=retry.Value;retry.Dispose();
        Require(cancelled.Pending&&cancelled.Disposals==1,"last pending subscriber did not cancel");
        try {table.Acquire("project",Load).Select<string>(_=>throw new FormatException());throw new Exception("projection error swallowed");}
        catch(FormatException){}
        Require(!table.Contains("project"),"failed projection leaked a source");
        try {table.Acquire("cycle",()=>table.Acquire("cycle",Load).Value);throw new Exception("recursive load accepted");}
        catch(InvalidOperationException){}
        Require(!table.Contains("cycle"),"recursive load poisoned the directory");
        var bad=table.Acquire("broken",Load);
        var broken=bad.Value;broken.FailOnClose=true;
        table.Dispose();table.Dispose();
        replacement.Dispose();bad.Dispose();
        Require(current.Disposals==1&&broken.Disposals==1&&errors==1&&table.Held==0&&!replacement.Active,
            "runtime close did not drain all entries despite a release exception");
        try {table.Acquire("again",Load);throw new Exception("runtime reopened");}
        catch(ObjectDisposedException){}
        try {_=replacement.Value;throw new Exception("stale handle returned a dead asset");}
        catch(ObjectDisposedException){}
        string png=new string('a',64);
        string root=System.IO.Path.GetFullPath(".");
        string File(string name)=>System.IO.Path.Combine(root,name);
        Require(MediaResourcePool.FileIdentity(File(png+".wav"),true)!=MediaResourcePool.FileIdentity(File(png+".ogg"),true)
            &&MediaResourcePool.FileIdentity(File(png+".png"),false)!=MediaResourcePool.FileIdentity(File(png+".png"),true),
            "image, sound and format keys collided");
        try{MediaResourcePool.FileIdentity(File("selected.png"),false);throw new Exception("unverified image path");}
        catch(System.IO.InvalidDataException){}
        var header=new byte[]{137,80,78,71,13,10,26,10,0,0,0,13,73,72,68,82,0,0,2,0,0,0,0,1};
        Require(MediaFile.SmallMapPng(header,384*1024)&&!MediaFile.SmallMapPng(header,384*1024+1),"synchronous file budget");
        header[19]=1;
        Require(!MediaFile.SmallMapPng(header,248)&&!MediaFile.SmallMapPng(Array.Empty<byte>(),24),"oversized or truncated PNG on fast path");
        Console.WriteLine("Resource leases passed. Shared loads, cancellation, replacement, lifetime, decode failure and bounded fallback.");
    }
    private static void DisplayReuse()
    {
        int loads=0;
        using var pool=new ResourceLeases<string,Source>(error=>throw error);
        ResourceLease<Source> Load(string key)=>pool.Acquire(key,()=>{loads++;return new Source();});
        using var history=new ArtworkHistory<string,Source>(10,16*1024*1024);
        const int bytes=256*256*4;
        string[] Page(string page)=>Enumerable.Range(0,10).Select(i=>page+i).ToArray();
        var shown=Page("a");
        var leases=shown.Select(Load).ToArray();
        void Flip(string page)
        {
            var next=Page(page);
            history.Prepare(next);
            for(int i=0;i<shown.Length;i++)history.Retain(shown[i],shown[i],leases[i],bytes);
            for(int i=0;i<next.Length;i++)
            {
                var key=next[i];
                leases[i]=Load(key);
                history.InUse(key);
                history.Complete(key);
            }
            shown=next;
            Require(history.Pending==0&&history.Count==10&&pool.Held==20,"a full page evicted the incoming page");
        }
        foreach(var item in Page("b"))history.Retain(item,item,Load(item),bytes,true);
        for(int i=0;i<50;i++){Flip("b");Flip("a");}
        Require(loads==20&&history.Bytes==bytes*10,"warm full-page round trips decoded again");
        history.Prepare(Page("b"));
        Require(history.Pending==10,"visible transfer");
        history.Prepare(new[]{"other"});
        Require(history.Pending==0&&pool.Held==10,"skipped page still pinned");
        foreach(var lease in leases)lease.Dispose();
        Require(pool.Held==0,"close visible");

        using var limited=new ArtworkHistory<string,Source>(2,8);
        void Keep(string key,long size=4,bool predict=false)=>limited.Retain(key,key,Load(key),size,predict);
        Keep("a");Keep("b");Keep("a");Keep("c");
        Require(pool.Contains("a")&&!pool.Contains("b")&&pool.Contains("c"),"recently touched item evicted");
        Keep("huge",9);Keep("spec",4,true);
        Require(limited.Bytes==8&&pool.Held==2,"over-budget or speculative admission evicted active history");
        using var visible=Load("a");
        limited.Prepare(new[]{"a"});
        using var replacement=Load("a.v2");
        limited.Complete("a");
        Require(!ReferenceEquals(visible.Value,replacement.Value),"definition name bypassed new version lookup");
        Keep("d",4,true);
        limited.CancelPrediction();
        Require(!pool.Contains("d")&&visible.Active&&replacement.Active,"prediction cancellation invalidated a viewer");
        limited.Dispose();
        Require(limited.Bytes==0&&limited.Count==0&&visible.Active&&replacement.Active,"closing one view dropped other leases");

        int discarded=0;
        var slots=new DisplayPool<string,object>(10,_=>discarded++);
        var ten=Enumerable.Range(0,10).Select(_=>new object()).ToArray();
        foreach(var slot in ten)slots.Return("card",slot);
        Require(slots.Rent("mini")==null,"different shape was reused");
        slots.Return("card",new object());
        Require(slots.Count==10&&discarded==1,"hidden cap");
        for(int i=0;i<100;i++)
        {
            var item=slots.Rent("card");
            Require(ReferenceEquals(item,ten[9]),"rent allocated or crossed pools");
            slots.Return("card",item!);
        }
        slots.Dispose();slots.Dispose();
        Require(discarded==11&&slots.Count==0,"pool was not drained exactly once");
    }
}
