using System;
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
}
