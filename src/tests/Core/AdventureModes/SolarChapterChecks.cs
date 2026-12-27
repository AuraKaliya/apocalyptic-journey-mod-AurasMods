using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Adventure.Tests;

internal static class SolarChapterChecks
{
    private const BindingFlags Static=BindingFlags.Static|BindingFlags.NonPublic;
    private static void Check(bool value,string error){if(!value)throw new InvalidDataException(error);}
    internal static void Run(string repository,Assembly assembly,OpeningPreparation preparation)
    {
        var actual=(ModeRoute)assembly.GetType("Terrias.Adventure.SolarMemoryModule",true)!
            .GetMethod("CreateRoute",Static)!.Invoke(null,null)!;
        ModeSpec Mode(ModeRoute r)=>new ModeSpec("SolarMemory","日耀回忆","Normal",Array.Empty<ModeSectionSpec>(),null,r).WithPreparation(preparation);
        var mode=ModeSnapshotChecks.RoundTrip(Mode(actual));
        var route=mode.Route!;
        Check(ModeRouteRules.Validate(mode).IsSuccess&&preparation.Story==null,"Preparation must end at map selection");
        Check(route.ChapterNames.Select(t=>t.Resolve("zh-CN")).SequenceEqual(new[]{"特瑞厄斯","白曜圣庭","圣轮"}),"Chapter titles");
        string[] expected={"black_sun_after,-,-,-,-,second_sun","saint_daily,-,-,polluted_light,-,boss_orbit_mirror_array",
            "grief_struggle,-,-,above_sacred_wheel,boss_second_sun_last_day,seal"};
        for(int chapter=0;chapter<3;chapter++)
        {
            var plan=new ChapterLayout(route,chapter,0,0,false);
            plan.CheckSources(2*(chapter+1),8*(chapter+1));
            Check(string.Join(",",plan.Cells.Select(c=>c.Visible?.Map.Replace("Terrias_terrias_solar_memory_","")??"-"))==expected[chapter],
                "Unexpected destinations on chapter "+chapter);
            Check(plan.Cells[0].DefaultIndex==2*chapter&&plan.Cells[5].DefaultIndex==2*chapter+1&&
                plan.EmptyCount==4-chapter&&plan.HandStart==8*chapter,"Wrong hand range or native dice source");
        }
        var extra=new ChapterLayout(route,1,1,1,false);
        Check(extra.Cells[4].DefaultIndex==5&&extra.EmptyCount==2&&extra.HandStart==7&&extra.HandSize==7,"Extra native lock disappeared");
        var third=new ChapterLayout(route,2,0,0,false);
        bool rejected=false;
        try{third.CheckSources(4,16);}catch(InvalidOperationException){rejected=true;}
        Check(rejected,"A chapter-2 source list was reused without generating chapter 3");
        var tail=third.Cells[5];
        var maps=third.Cells.Select(c=>c.Visible?.Map??"random").ToArray();
        var data=third.Cells.Select(c=>c.Visible?.Content??"random").ToArray();
        Check(ChapterLayout.MatchesWire(route,maps,data),"An early sealed peer map could bypass the dispatcher");
        maps[5]=tail.Declared!.Map;
        Check(!ChapterLayout.MatchesWire(route,maps,data),"Mixed sealed and revealed identities");
        data[5]=tail.Declared.Content;
        Check(ChapterLayout.MatchesWire(route,maps,data)&&!ChapterLayout.MatchesWire(route,maps.Take(5).ToArray(),data),"Peer hidden or incomplete map");
        Check(tail.Sealed&&tail.Visible!.Kind==RouteNodeKind.Story&&tail.Visible.Content!=route.Finale!.HiddenLevel&&
            !tail.Visible.Map.Contains("wuna")&&!tail.Visible.Content.Contains("wuna"),"Hidden boss leaked into sealed slot");
        foreach(var stage in new[]{null,"StandardDialogue","HiddenPrelude","MainRetry","Settlement","Settled","unknown"})
            Check(!ChapterLayout.CanReveal(stage),"Premature admission "+stage);
        foreach(var stage in new[]{"HiddenReady","HiddenRetry","HiddenLive"})
            Check(new ChapterLayout(route,2,0,0,ChapterLayout.CanReveal(stage)).Cells[5].Visible==tail.Declared,"Hidden admission "+stage);
        var seal=tail.Declared!.Seal!;
        var invalid=new FixedRouteNode(2,4,RouteNodeKind.Encounter,"bad",route.Finale!.MainLevel,null,null,null,seal);
        Check(!ModeRouteRules.Validate(Mode(new ModeRoute(new[]{invalid,tail.Declared},route.Encounters,route.Finale))).IsSuccess,"Seal allowed on main battle");
        var first=route.Nodes.Single(s=>s.BeforeDialogue!=null);
        var visit=new NativeModes.StoryBinding(new AdventureModeService.ModeLifetime(1,null,null),null!){Waiting=true};
        Check(!visit.Choose("Deck")&&!visit.Choose("Continue"),"Event body accepted input during the introduction");
        visit.Waiting=false;
        Check(visit.Choose("Deck")&&visit.Choose("Deck")&&visit.Choose("Continue")&&!visit.Choose("Continue")&&!visit.Choose("Deck"),
            "Reviewing the deck committed the event, or Continue was accepted twice");
        Check(first.Chapter==0&&first.Position==0&&first.Content.EndsWith("black_sun_after")&&
            EndingDefinition.Pages(first.BeforeDialogue!.Pages)!.Length==4&&route.Nodes.All(n=>n.AfterDialogue==null),"Opening trigger");
        var planId=new ModePlan("Terrias.SolarMemory","Terrias",mode,new Revision(1));
        var pending=NativeModes.EventIdentity("save",planId.ModeId,first);
        Check(NativeModes.PendingSlot(planId,"save",1,pending)==first&&NativeModes.PendingSlot(planId,"save",1,null)==null&&
            NativeModes.PendingSlot(planId,"save",12,pending)==null&&NativeModes.PendingSlot(planId,"other",1,pending)==null,
            "Only the matching unfinished event can resume at the advanced cursor");
        var validate=typeof(AdventureModeService).GetMethod("ValidateSpec",Static)!;
        Check(((Result<Unit>)validate.Invoke(null,new object[]{mode,"Terrias"})!).IsSuccess&&
            !((Result<Unit>)validate.Invoke(null,new object[]{mode,"Other"})!).IsSuccess,"Dialogue owner validation");
        string scene=AdventureModeService.CueScene(planId,first,false);
        var old=new{Save="save",Mode=planId.ModeId,Player="p",Preparation="order",First=first.BeforeDialogue!.Pages.First,
            Last=first.BeforeDialogue.Pages.Last,Source="files",Outcome="Seen"};
        var seen=JsonConvert.DeserializeObject<AdventureModeService.StorySession>(JsonConvert.SerializeObject(old))!;
        Check(seen.Finished&&scene==seen.Scene&&seen.Key=="Aura.OpeningStory/1/"+OpeningOrder.Hash(new[]{old.Mode,old.Player})&&
            seen.Identity()==OpeningOrder.Hash(new[]{old.Save,old.Mode,old.Player,old.Preparation,old.First,old.Last,old.Source}),"Old opening receipt lost");
        Check(AdventureModeService.StorySession.KeyOf(old.Mode,old.Player,AdventureModeService.CueScene(planId,first,true))!=seen.Key,
            "Exit stage aliased the opening");
        var nodes=Enumerable.Range(12,6).Select(depth=>new MapTree.Node("null"){depth=depth}).ToArray();
        var offers=Enumerable.Range(0,24).Select(i=>new MapTree.Node("地图")
            {data=new Dictionary<string,string>{{"Id","map"},{"NodeId","choice"}},NodeDice=Dice.Default.WithType("d"+i)}).ToList();
        nodes[1].data=offers[18].data;nodes[1].NodeDice=JsonConvert.DeserializeObject<Dice>(JsonConvert.SerializeObject(offers[18].NodeDice))!;
        var remainder=NativeModes.RemainingHand(third,nodes,offers);
        Check(remainder.Count==7&&!remainder.Contains(offers[18])&&remainder.Contains(offers[17])&&offers.Count==24,"Saved hand was duplicated or redrawn");
        nodes[2].data=nodes[1].data;nodes[2].NodeDice=nodes[1].NodeDice;
        rejected=false;
        try{NativeModes.RemainingHand(third,nodes,offers);}catch(InvalidOperationException){rejected=true;}
        Check(rejected,"Same map card restored twice");
        for(int i=1;i<6;i++)nodes[i-1].SetChild(0,nodes[i]);
        Check(NativeModes.SavedCell(nodes[0],16)==nodes[4]&&NativeModes.SavedCell(nodes[0],17)==nodes[5],"Retry overwrote seal");
        nodes[4].depth=17;rejected=false;
        try{NativeModes.SavedCell(nodes[0],16);}catch(InvalidOperationException){rejected=true;}
        Check(rejected,"Non-contiguous saved chain was accepted");
        var root=Path.Combine(repository,"src/resource/Terrias/ModResource");
        var catalog=new ContentCatalog(Path.Combine(repository,"build","gui","SolarPreparationLive"),_=>{});
        var files=new Dictionary<string,PublishedFile>();
        void Publish(string path)
        {
            string file=Path.Combine(root,path);
            var bytes=File.ReadAllBytes(file);
            files.Add("ModResource/"+path,new PublishedFile(file,"resource",bytes.Length,AtomicFileStore.Digest(bytes)));
        }
        Publish("Images/MapNode/SolarMemory.png");
        Publish("Images/Relic/Terrias/solar_phase_dial.png");
        foreach(var id in new[]{"SecondSunWeel_e","WuNa_e"})
            foreach(var file in Directory.EnumerateFiles(Path.Combine(root,"AnimationLib",id),"*.png",SearchOption.AllDirectories))
                Publish(Path.GetRelativePath(root,file).Replace('\\','/'));
        catalog.AddPackage("Terrias",new Version(1,0),Path.GetDirectoryName(root)!,files);
        Check(catalog.OriginalSprite(seal.Icon)?.Read().Length>0&&route.Nodes.Where(n=>n.Kind==RouteNodeKind.Story)
            .All(n=>n.MapArt!=null&&catalog.OriginalSprite(n.MapArt)?.Read().Length>0),"Published story card or seal cannot be resolved");
        foreach(var id in new[]{"SecondSunWeel_e","WuNa_e"})
        {
            var folder=Path.Combine(root,"AnimationLib",id,"Map");
            Check(File.Exists(Path.Combine(folder,"Map_00.png")),"Missing boss frame");
            string key="Mods/Terrias/ModResource/AnimationLib/"+id;
            Check(catalog.OriginalFrames(key+"/Map").Single().Read().Length>0&&catalog.OriginalFrames(key+"/Idle").Any(),
                "Published boss frames or fallback missing");
            var texture=Assembly.Load("UnityEngine.CoreModule").GetType("UnityEngine.Texture2D",true)!;
            var read=typeof(ResourceLoader).GetMethod("LoadAll")!.MakeGenericMethod(texture);
            Check(((Array)read.Invoke(null,new object[]{"Raw:"+folder})!).Length==0,"Recheck native custom Texture2D loader");
        }
        CheckMapRead();
        Console.WriteLine("PASS fixed event opening and legacy receipt, six-slot maps, seal, retry, native map read");
    }

    private static void CheckMapRead()
    {
        var game=typeof(MapTree).Assembly;
        var init=game.GetType("MapItem",true)!.GetMethod("$Rougamo_Init",BindingFlags.Instance|BindingFlags.NonPublic,null,new[]{typeof(MapTree.Node)},null);
        var harmony=Assembly.Load("0Harmony").GetType("HarmonyLib.PatchProcessor")!;
        var read=harmony.GetMethods().Single(m=>m.Name=="GetOriginalInstructions"&&m.GetParameters().Length==2&&m.GetParameters()[1].IsOut);
        var code=read.Invoke(null,new object?[]{init,null});
        var updated=(IEnumerable)typeof(NativeModes).GetMethod("MapFrameRead",Static)!.Invoke(null,new[]{code})!;
        var calls=updated.Cast<object>().Select(i=>i.GetType().GetField("operand")!.GetValue(i)).OfType<MethodInfo>().ToArray();
        Check(calls.Count(m=>m.Name=="ReadChapterFrame")==1&&calls.Count(m=>m.Name=="LoadAll"&&m.ReturnType.Name=="Texture2D[]")==2,
            "Only the MapItem fight /Map read may change");
    }
}
