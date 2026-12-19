#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.Presentation.Media;

namespace Aura.Content.Tests;

internal static partial class MediaRestorationChecks
{
    private static void CheckBattlePresentation(string root)
    {
        var scopes=new ScopeCatalog("scene-test",1,_=>{});
        int ignored=0,invalidated=0;
        scopes.Changed+=change=>{if(MediaChanges.OwnsScene(change.Scope.Kind))invalidated++;else ignored++;};
        for(int i=0;i<100;i++)
            foreach(var kind in new[]{ScopeKind.SystemFile,ScopeKind.Interaction})
                scopes.Close(scopes.Open(kind,scopes.Root,scopes.LocalPlayer,"temp-"+i));
        Check(ignored==400&&invalidated==0,"Transient operations requested a scene refresh");
        var baseline=new PublicPlayBaseline();
        var battle=new ScopeRef(ScopeKind.Battle,"battle",1,OwnerRef.System);
        var otherBattle=new ScopeRef(ScopeKind.Battle,"battle",2,OwnerRef.System);
        baseline.Reset(battle);
        baseline.Confirm(battle,scopes.LocalPlayer,"first");
        baseline.Confirm(otherBattle,scopes.LocalPlayer,"other");
        Check(baseline.Take(otherBattle)==null,"Other battle consumed pending snapshot");
        var confirmed=baseline.Take(battle);
        Check(confirmed!=null&&confirmed.SetEquals(new[]{(scopes.LocalPlayer,"first")})&&baseline.Take(battle)==null,
            "First live play mixed with the late baseline or an earlier generation");
        baseline.Reset(battle);
        Check(baseline.Take(battle)?.Count==0,"Profile switch replayed a confirmed play");
        Console.WriteLine($"Presentation scopes ignored={ignored} scene-invalidations={invalidated}");
        foreach(var kind in new[]{ScopeKind.Runtime,ScopeKind.Lobby,ScopeKind.Adventure,ScopeKind.Battle})
            Check(MediaChanges.OwnsScene(kind),"Missed native scope "+kind);

        var changes=new MediaChanges();
        static SettingSnapshot Input(string key,string value="true",bool available=true,string? personal=null)=>
            new(key,key,default,default,default,personal,null,value,default,true,available,true);
        var frame=Input("Core/Media.CardFrame.Enabled");
        var field=Input("Core/Media.Scenery.Background");
        var art=Input("Core/Media.Subjects.CardArtwork");
        var unrelated=Input("AuraTools/Tools.DressingRoom");
        Check(changes.Read(new[]{frame,field,art,unrelated})==(MediaRefresh.Cards|MediaRefresh.Field),"First scene inputs");
        Check(changes.Read(new[]{field,art,frame,Input(unrelated.Key,"false")})==MediaRefresh.None,"Unrelated change or reorder");
        Check(changes.Read(new[]{frame,field,Input(art.Key,personal:"{}")})==MediaRefresh.Artwork,"Personal override");
        Check(changes.Read(new[]{frame,field,Input(art.Key,available:false,personal:"{}")})==MediaRefresh.Artwork,"Source unavailable");
        Check(changes.Read(new[]{frame,field})==MediaRefresh.Artwork,"Source removed");
        Check(changes.Read(new[]{frame})==MediaRefresh.Field,"Scenery setting withdrawn");
        Check(changes.Read(new[]{Input(frame.Key,"false")})==MediaRefresh.Cards,"Card master switch");
        Check(MediaChanges.ForSetting("Core/Media.CardMaterial.Parameters")==MediaRefresh.Material&&
              MediaChanges.ForSetting("Core/Media.Subjects.RoleSkin")==MediaRefresh.Roles&&
              MediaChanges.ForSetting("Core/Media.Icons.Animate")==MediaRefresh.Icons&&
              MediaChanges.For(PresentationSlot.MapNodeArtwork)==MediaRefresh.Map&&
              MediaChanges.For(PresentationSlot.BattlefieldBackdrop)==MediaRefresh.Field,"Slot isolation");

        var swap=new BattlefieldTransition<object>();
        object a=new(),b=new(),c=new(),d=new();
        var released=new HashSet<object>();
        void Release(object item)
        {
            Check(!swap.Owns(item)&&released.Add(item),"Released a live or already retired field");
            if(item==a)Check(swap.Visible==c,"Retired old view before new frame was published");
        }
        bool Publish(object item)=>swap.Present(item,()=>true,_=>{},Release);
        swap.Start(a,Release);
        Check(Publish(a)&&swap.Visible==a,"First cached field");
        swap.Start(b,Release);
        for(int i=0;i<120;i++)Check(swap.Visible==a&&swap.Loading==b,"Gap before first frame");
        swap.Start(c,Release);
        Check(!Publish(b)&&released.SetEquals(new[]{b})&&swap.Visible==a,"Late superseded field");
        Check(Publish(c)&&!Publish(c)&&released.Count==2,"Duplicate callback");
        swap.Start(d,Release);
        Check(!swap.Present(d,()=>false,_=>throw new Exception("Invalid first frame shown"),Release)&&
            swap.Loading==d&&swap.Visible==c&&!released.Contains(d),"Temporary camera failure discarded a valid lease");
        swap.Cancel(Release);
        Check(swap.Visible==c&&!Publish(d),"Cancelled field replaced live view");
        var e=new object();
        swap.Start(e,Release);swap.Clear(Release);swap.Clear(Release);
        Check(!Publish(e)&&swap.Visible==null&&swap.Loading==null&&released.Count==5,"Close during loading");

        var asset=new MediaService.Asset{Resource="test/frame",Version="1",Digest="a",Kind="Image"};
        var id=asset.Identity;
        Check(ReferenceEquals(id,asset.Identity),"Asset identity recalculated on reuse");
        asset.Digest="b";Check(asset.Identity!=id,"Content change reused old key");
        asset.Digest="a";asset.Version="2";Check(asset.Identity!=id,"Version change reused old key");
        asset.Version="1";asset.Kind="Audio";Check(asset.Identity!=id,"Kind change reused old key");
        asset.Kind="Image";asset.Resource="test/paper";Check(asset.Identity!=id,"Address change reused old key");

        var world=new RoundServices("frame-order",1,Path.Combine(root,"ticks"),_=>{});
        try
        {
            var network=world.NetworkActions;
            string trace="";
            void Second()=>trace+="b";
            void Next()=>trace+="c";
            void First(){trace+="a";network.Ticked-=First;network.Ticked-=Second;network.Ticked+=Next;}
            network.Ticked+=First;network.Ticked+=Second;
            network.FrameTick();network.FrameTick();network.FrameTick();
            network.Ticked-=Next;network.FrameTick();
            Check(trace=="abcc","A subscription mutation rewrote the running frame or kept a stale listener");
            var isolated=new NetworkActionService(world.Scopes,world.Operations,_=>{});
            try
            {
                int calls=0;
                Action? original=null;
                void Tick()=>calls++;
                for(int i=0;i<16;i++){isolated.Ticked+=Tick;original+=Tick;}
                void Prior(){foreach(Action listener in original!.GetInvocationList())listener();}
                long Bytes(Action step)
                {
                    for(int i=0;i<100;i++)step();
                    calls=0;
                    long start=GC.GetAllocatedBytesForCurrentThread();
                    for(int i=0;i<5000;i++)step();
                    long bytes=GC.GetAllocatedBytesForCurrentThread()-start;
                    Check(calls==80000,"Lost listeners during sampling");
                    return bytes;
                }
                long prior=Bytes(Prior),now=Bytes(isolated.FrameTick);
                Console.WriteLine($"Frame dispatch 5000x16, repeated invocation list={prior} bytes, Core={now} bytes");
                Check(now<prior||prior==0,"Stable frame listeners should reuse the original snapshot");
            }
            finally{isolated.Close();}
        }
        finally{world.Close();}
    }
}
