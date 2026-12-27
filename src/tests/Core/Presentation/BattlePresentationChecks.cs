#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Aura.Core.Api.Content;
using Newtonsoft.Json;
using Aura.Core.Combat.Careers;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.Presentation.Media;

namespace Aura.Content.Tests;

internal static partial class MediaRestorationChecks
{
    internal static void CheckPublishedFields(ModuleRound round,ScopeRef scope)
    {
        const string subject="Terrias_terrias_scorching_canopy";
        var world=(RoundServices)typeof(ModuleRound).GetField("services",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(round)!;
        var media=world.MediaSignals;
        var session=world.Bind("FieldTests","Preview");
        var api=Ok(session.GetService<IPresentationApi>());
        void Inspect(string target,MediaService.Asset primary,MediaService.Asset? sheet)
        {
            var choices=Ok(api.GetPresentationChoices(scope,PresentationSlot.BattlefieldBackdrop,target));
            var option=choices.Options.Single(o=>o.Id==primary.Id);
            var pose=VisualPose.Battlefield(scope,target,option);
            var loaded=media.PreviewField(scope,pose);
            Check(loaded.Sky.Identity==primary.Identity&&loaded.Sheet!=null&&loaded.Sheet.Identity==sheet?.Identity&&
                choices.Options.Count==1&&media.FieldGuard(scope,pose,loaded.Sky,loaded.Sheet)(),"Preview leaked internal atlas or selected an incorrect source "+target);
        }
        var field=world.Careers.FieldDisplay(subject);
        Check(field.Provider=="Terrias"&&field.Maximum==9,"Canopy provider or maximum");
        var root=media.PersonalAssets(scope,PresentationSlot.BattlefieldBackdrop,subject).Single(a=>a.Id=="Terrias/World.scorching_canopy");
        var layers=media.Atmosphere(root)!.Layers!;
        var atlas=media.SceneryAtlas(scope,root,layers);
        Inspect(subject,root,atlas);
        var badge=media.FieldEmblem(scope,subject,field.Provider);
        Check(atlas!=null&&badge!=null&&File.Exists(atlas.Path)&&File.Exists(badge.Path)&&File.Exists(root.Path)&&
              layers.MarkCenters.Count==9&&layers.GroundRow==555&&layers.Glow?.Peak==9&&
              layers.Atlas.Sha256==atlas.Digest&&media.FieldStatus(subject,field.Provider)?.Emblem.Sha256==badge.Digest&&
              media.FieldEmblem(scope,subject,"Other")==null&&media.FieldEmblem(scope,"Terrias_terrias_unknown",field.Provider)==null,
              "Canopy layer ownership, private dependencies or independent status");
        foreach(var (id,maximum,title) in new[]{("samsara_garden",5,"轮回花庭"),("moon_domain",1,"月之领域")})
        {
            string key="Terrias_terrias_"+id;
            var item=media.PersonalAssets(scope,PresentationSlot.BattlefieldBackdrop,key).Single(a=>a.Id=="Terrias/World."+id);
            var style=media.Atmosphere(item)!;
            var sheet=style.Layers!;
            var privateAtlas=media.SceneryAtlas(scope,item,sheet);
            Inspect(key,item,privateAtlas);
            Check(item.Version=="1.0.1"&&style.Motif==(maximum==5?BattlefieldMotif.Petals:BattlefieldMotif.Stars)&&
                sheet.ReflectiveFloor&&sheet.MarkCenters.Count==0&&sheet.GroundRow==555&&sheet.Details.Count==5&&
                privateAtlas!=null&&privateAtlas.Digest==sheet.Atlas.Sha256&&File.Exists(privateAtlas.Path)&&
                media.SceneryAtlas(scope,item,layers)==null&&media.SceneryAtlas(scope,root,sheet)==null,"Cross-field water atlas "+id);
            var numbers=world.Careers.FieldDisplay(key);
            var status=media.FieldStatus(key,"Terrias");
            var emblem=media.FieldEmblem(scope,key,"Terrias");
            Check(numbers.Provider=="Terrias"&&numbers.Maximum==maximum&&numbers.Valid(maximum)&&!numbers.Valid(maximum+1)&&
                status!=null&&status.Title.Chinese==title&&emblem!=null&&File.Exists(emblem.Path)&&status.Emblem.Sha256==emblem.Digest&&
                media.FieldStatus(key,"Other")==null&&media.FieldEmblem(scope,key,"Other")==null,"Shared field display "+key);
            if(maximum==5)Check(numbers.Percent*4==20&&numbers.Percent*5==25&&numbers.Bonus==30&&
                status!.MaximumDescription!.Chinese.Contains("已满层"),"Garden effective rule and cap");
            else Check(status!.Reactions?.Charged.Chinese=="月感电"&&status.Reactions.Bloom.Chinese=="月绽放"&&
                status.Reactions.Crystal.Chinese=="月结晶","Moon reactions");
        }
        var altered=new MediaService.Asset{Id=root.Id,Resource=root.Resource,Version="0.0.1",Digest=root.Digest};
        Check(media.SceneryAtlas(scope,altered,layers)==null,"Borrowed another revision's atlas");
        Console.WriteLine("Three field declarations, pinned sheet, private emblems, reactions and shared values verified");
    }

    private static void CheckFieldProjection()
    {
        // Round-trip the service's actual wire object, including nested value types and a same-turn replacement.
        var slotType=typeof(CareerRuleService).GetNestedType("Slot",BindingFlags.NonPublic)!;
        var change=slotType.GetMethod("Change",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var original=new
        {
            Room="current",Membership=4L,Nonce=Guid.NewGuid().ToString("N"),Activation=1L,
            State=new BattleFieldSnapshot("garden","difficulty",4,2),
            Display=new FieldDisplayValues{Provider="Terrias",Maximum=5,Percent=5,Bonus=30},
            Feedback=new FieldFeedback{Revision=2,Round=1,Sequence=1,Settlement=1,Effects=FieldCue.Healing}
        };
        object Copy(object value)=>JsonConvert.DeserializeObject(JsonConvert.SerializeObject(value),slotType)!;
        T Read<T>(object value,string key)=>(T)slotType.GetField(key)!.GetValue(value)!;
        var wire=Copy(original);
        var guest=Copy(wire);
        var numbers=Read<FieldDisplayValues>(guest,"Display");
        var state=Read<BattleFieldSnapshot>(guest,"State");
        Check(CareerRuleService.ValidFieldProjection(state)&&
            CareerRuleService.ValidFieldProjection(new BattleFieldSnapshot("","",0,7))&&
            !CareerRuleService.ValidFieldProjection(null)&&
            !CareerRuleService.ValidFieldProjection(JsonConvert.DeserializeObject<BattleFieldSnapshot>("{\"Stacks\":2}"))&&
            !CareerRuleService.ValidFieldProjection(new BattleFieldSnapshot("garden","difficulty",0,4))&&
            !CareerRuleService.ValidFieldProjection(new BattleFieldSnapshot("","",1,4)),"incomplete or inconsistent host snapshot");
        Check(state.Field=="garden"&&state.Source=="difficulty"&&state.Revision==2&&numbers.Valid(state.Stacks)&&numbers.Maximum==5&&numbers.Bonus==30&&numbers.Percent*state.Stacks==20&&
            numbers.Provider=="Terrias"&&Read<FieldFeedback>(guest,"Feedback").Since(2,0)==FieldCue.Healing,"projected values or receipt lost: "+JsonConvert.SerializeObject(guest));
        var same=new BattleFieldSnapshot("garden","added",5,3);
        change.Invoke(wire,new object[]{same});
        guest=Copy(wire);
        Check(Read<long>(guest,"Activation")==1&&Read<FieldFeedback>(guest,"Feedback").Since(3,0)==0&&
            Read<BattleFieldSnapshot>(guest,"State").Stacks==5,"increase replayed opening or receipt");
        change.Invoke(wire,new object[]{new BattleFieldSnapshot("moon","source",1,4)});
        var feedback=Read<FieldFeedback>(wire,"Feedback");
        feedback.React(4,"charged");feedback.React(4,"bloom");feedback.React(4,"crystal");
        slotType.GetField("Feedback")!.SetValue(wire,feedback);
        guest=Copy(wire);
        var cursor=new FieldCursor();cursor.Reset(true);
        FieldCue Observe()=>cursor.Observe(Read<string>(guest,"Nonce"),Read<BattleFieldSnapshot>(guest,"State"),
            Read<long>(guest,"Activation"),Read<FieldFeedback>(guest,"Feedback"));
        Check(Read<long>(guest,"Activation")==4&&Observe()==(FieldCue.Enter|FieldCue.Charged|FieldCue.Bloom|FieldCue.Crystal)&&
            Observe()==FieldCue.None,"same-frame coalesced projection or duplicate");
        cursor.Reset();
        Check(Observe()==FieldCue.None,"guest attachment replayed history");
        Console.WriteLine("Field projection wire round-trip, rule values, revision switch, coalesced delivery and reconnect passed");
    }

    private static void CheckFieldFeedback()
    {
        var cursor=new FieldCursor();
        var none=new BattleFieldSnapshot("","",0,0);
        var burn=new BattleFieldSnapshot("sky","difficulty",5,2);
        var full=new BattleFieldSnapshot("sky","relic",9,3);
        var moon=new BattleFieldSnapshot("moon","action",1,4);
        var feed=new FieldFeedback();
        Check(cursor.Observe("first",burn,1,feed)==FieldCue.None,"mid-battle attachment replayed entry");
        cursor.Reset(true);
        Check(cursor.Observe("start",none,0,feed)==FieldCue.None,"empty battle produced a cue");
        var enter=cursor.Observe("start",burn,1,feed);
        Check(enter==FieldCue.Enter,"opening sources did not coalesce");
        var hud=new BattlefieldNotice();
        var art=new BattlefieldNotice();
        hud.Record(cursor,enter,0);art.RecordScenery(cursor,enter,0);
        Check(art.Take(cursor,2,.1f)==enter&&art.Take(cursor,2,.2f)==FieldCue.None,"scenery replay");
        var more=cursor.Observe("start",full,1,feed);
        Check(more==FieldCue.Increase&&cursor.Observe("start",full,1,feed)==0,"stack/cap or observe replay");
        hud.Record(cursor,more,.3f);
        Check(hud.Take(cursor,2,.4f)==0&&hud.Take(cursor,3,.4f)==(enter|more),"late status or same-field increase lost entry");
        Check(FieldFeedback.Confirmed("Protected",0,4,false,0,0,false,0,0)==0&&
            FieldFeedback.Confirmed("NativeReturned",4,4,false,0,0,false,0,0)==0&&
            FieldFeedback.Confirmed("NativeReturned",0,2,false,0,0,false,0,0)==FieldCue.Applied,"ward/cap/overflow");
        Check(FieldFeedback.Confirmed("HealingObserved",0,0,true,50,50,false,0,0)==0&&
            FieldFeedback.Confirmed("HealingObserved",0,0,true,50,50,true,0,30)==FieldCue.Bonus&&
            FieldFeedback.Confirmed("HealingObserved",0,0,false,30,50,true,0,30)==0&&
            FieldFeedback.Confirmed("HealingObserved",0,0,true,30,50,true,0,30)==(FieldCue.Healing|FieldCue.Bonus),"healing readback");
        Check(!feed.Settle(3,1,0)&&feed.Settle(3,1,FieldCue.Applied)&&!feed.Settle(3,1,FieldCue.Applied)&&
            cursor.Observe("start",full,1,feed)==FieldCue.Applied&&cursor.Observe("start",full,1,feed)==0,"one actual round, one acknowledgement");
        Check(feed.Settle(3,2,FieldCue.Applied)&&cursor.Observe("start",full,1,feed)==FieldCue.Applied,"unchanged stack next round");
        feed=default;
        Check(!feed.React(4,"other")&&feed.React(4,"charged")&&feed.React(4,"bloom")&&feed.React(4,"crystal"),"reaction classes");
        var combined=cursor.Observe("start",moon,4,feed);
        Check(combined==(FieldCue.Enter|FieldCue.Charged|FieldCue.Bloom|FieldCue.Crystal)&&
            cursor.Observe("start",moon,4,feed)==0,"coalesced reaction on field switch");
        art.RecordScenery(cursor,combined,0);
        Check(art.Take(cursor,4,.01f)==FieldCue.Enter,"Moon reactions leaked into the entry scene");
        foreach(var reaction in new[]{FieldCue.Charged,FieldCue.Bloom,FieldCue.Crystal,FieldBadgeSchedule.Reactions})
        {
            art.RecordScenery(cursor,reaction,.1f);
            Check(art.Take(cursor,4,.2f)==FieldCue.None,"Reaction entered scenery queue "+reaction);
        }
        var sequence=new FieldBadgeSchedule();
        Check(sequence.Dispatch(combined,0)==FieldCue.Enter&&!sequence.Due(.69f)&&
            sequence.Dispatch(FieldCue.Bloom,.71f)==FieldCue.Charged&&sequence.Dispatch(FieldCue.Charged,.81f)==0&&
            sequence.Dispatch(FieldCue.None,1.42f)==FieldCue.Bloom&&sequence.Dispatch(FieldCue.None,2.13f)==FieldCue.Crystal&&
            !sequence.Due(3),"Same-frame reactions should reach the badge once, in order");
        Check(sequence.Dispatch(combined,4)==FieldCue.Enter&&sequence.Dispatch(FieldCue.Enter,4.1f)==FieldCue.Enter&&
            sequence.Dispatch(FieldCue.None,5)==0,"Replacement inherited queued reactions");
        hud.Record(cursor,combined,2);
        Check(hud.Take(cursor,4,4)==0,"expired cue replay");
        feed.React(4,"bloom");
        Check(cursor.Observe("start",moon,4,feed)==FieldCue.Bloom,"wrong repeated reaction");
        Check(cursor.Observe("start",full,1,default)==0&&cursor.Observe("new",moon,4,feed)==0,"old field/reconnect replay");
        Check(cursor.Observe("new",new BattleFieldSnapshot("moon","return",1,6),6,default)==FieldCue.Enter,"field left and returned");
        Check(cursor.Observe("new",new BattleFieldSnapshot("","",0,7),7,default)==0,"withdrawal produced feedback");
        Console.WriteLine("Field opening, cap, receipts, reactions, expiry and reconnection verified");
    }

    private static void CheckBattlePresentation(string root)
    {
        CheckFieldProjection();
        CheckFieldFeedback();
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

        var glyph=new GuiText("天幕","天幕","Canopy","天幕");
        PublishedResourceRef Pin(string owner,string part)=>new(new ResourceId(new ProviderId(owner),part),new Version(1,0,0),new string('a',64));
        bool Valid(string owner="Terrias",int ground=555,int[]? marks=null,string name="sheet",BattlefieldGlow? glow=null)
        {
            var layers=new BattlefieldLayers(Pin(owner,name),ground,marks??new[]{111,788},glow);
            var status=new BattlefieldStatus(Pin("Terrias","badge"),glyph,glyph,"#AAF1F1");
            var option=new PresentationDefinition("scene","Canopy",PresentationSlot.BattlefieldBackdrop,"canopy","Terrias/scene",true,100);
            return MediaService.ValidScenery(option.WithAtmosphere(new BattlefieldAtmosphere(BattlefieldMotif.Embers,"#FF0000","#AABBCC",32).WithStatus(status).WithLayers(layers)),"Terrias");
        }
        Check(Valid()&&!Valid("Other")&&!Valid(ground:539)&&!Valid(marks:new[]{44})&&!Valid(marks:new[]{300,300})&&
            !Valid(name:"badge")&&!Valid(name:"scene")&&!Valid(glow:new BattlefieldGlow(600,200,7,4,9)),"Scenery layout and provider boundaries");

        bool Water(BattlefieldMotif motif,int x=300,int y=632,int size=90)
        {
            var sheet=BattlefieldLayers.Water(Pin("Terrias","sheet"),555,new[]{new BattlefieldDetail(x,y,size)});
            var style=new BattlefieldAtmosphere(motif,"#AABBFF","#FCEACC",21).WithLayers(sheet);
            return MediaService.ValidScenery(new PresentationDefinition("scene","Water",PresentationSlot.BattlefieldBackdrop,
                "water","Terrias/scene",true,100).WithAtmosphere(style),"Terrias");
        }
        Check(Water(BattlefieldMotif.Petals)&&Water(BattlefieldMotif.Stars,y:280)&&!Water(BattlefieldMotif.Embers)&&
            !Water(BattlefieldMotif.Petals,y:500)&&!Water(BattlefieldMotif.Stars,size:0)&&!Water(BattlefieldMotif.Stars,x:1601),"Water placement bounds");
        bool rejected=false;
        try{BattlefieldLayers.Water(Pin("Terrias","sheet"),555,Array.Empty<BattlefieldDetail>());}
        catch(ArgumentException){rejected=true;}
        Check(rejected,"Empty water layout passed as a dry floor");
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
        var nextSource=new[]{"Garden/layers-v1"};
        var nextField=new BattleFieldSnapshot("Garden","incoming",3,2);
        bool KeepsLoading(bool enabled,bool backdrop,bool reduced,float strength)=>
            MediaService.SameScenery("Garden",true,nextSource,nextField,(enabled,backdrop,reduced,strength),nextSource);
        Check(KeepsLoading(true,true,true,0)&&KeepsLoading(true,true,false,.42f)&&
            !KeepsLoading(false,true,false,.8f)&&!KeepsLoading(true,false,false,.8f),
            "Only a compatible background may keep a pending request");
        Check(!MediaService.SameScenery("Garden",true,nextSource,new BattleFieldSnapshot("Canopy","return",1,3),
                (true,true,false,.8f),nextSource)&&
            !MediaService.SameScenery("Garden",true,nextSource,nextField,(true,true,false,.8f),new[]{"Garden/layers-v2"}),
            "A superseded atlas failure could discard the current field");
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
