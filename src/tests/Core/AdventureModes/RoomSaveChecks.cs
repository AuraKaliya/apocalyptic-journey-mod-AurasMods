using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Adventure.Modes;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Adventure.Tests;

internal static class RoomSaveChecks
{
    private static void Check(bool ok,string message){if(!ok)throw new InvalidDataException(message);}
    internal static void Run()
    {
        var method=typeof(PlayerManager).GetMethod("$Rougamo_UserCode_CmdSendSave",BindingFlags.Instance|BindingFlags.NonPublic);
        var patch=Assembly.Load("0Harmony").GetType("HarmonyLib.PatchProcessor")!;
        var read=patch.GetMethods().Single(m=>m.Name=="GetOriginalInstructions"&&m.GetParameters().Length==2&&m.GetParameters()[1].IsOut);
        MethodInfo[] Calls(string name)
        {
            var endpoint=typeof(NativeModes).GetMethod(name,BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic)!;
            var body=(IEnumerable)read.Invoke(null,new object?[]{endpoint,null})!;
            return body.Cast<object>().Select(i=>i.GetType().GetField("operand")!.GetValue(i)).OfType<MethodInfo>().ToArray();
        }
        foreach(string name in new[]{"CanCopyRoomSave","ReadyToSettle"})
            Check(Calls(name).Any(m=>m.Name=="CanSaveOriginal")&&!Calls(name).Any(m=>m.Name=="RouteSave"),
                "Room sync and settlement need eligibility, not the Harmony writer's skip-original result.");
        var eligibility=Calls("CanSaveOriginal");
        Check(eligibility.Any(m=>m.DeclaringType==typeof(NativeWriteReceipt)&&m.Name=="CanSave")&&
            !eligibility.Any(m=>m.DeclaringType==typeof(NativeAdventureSave)||m.DeclaringType==typeof(SaveInfo)&&m.Name=="Save"||
                m.DeclaringType==typeof(AdventureRunStore)&&m.Name=="Write"||m.Name is "WriteIndexed" or "RouteSave")&&
            Calls("RouteSave").Any(m=>m.DeclaringType==typeof(NativeAdventureSave)&&m.Name=="Write"),
            "Eligibility checks must not write a new generation.");
        var original=read.Invoke(null,new object?[]{method,null});
        var transformed=(IEnumerable)typeof(NativeModes).GetMethod("FilterRoomSerialization",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,new[]{original})!;
        var calls=transformed.Cast<object>().Select(i=>i.GetType().GetField("operand")!.GetValue(i)).OfType<MethodInfo>().ToList();
        var serializer=calls.Single(m=>m.Name=="SerializeRoomCopy");
        Check(calls.FindIndex(m=>m.Name=="DeepCopy")>=0&&calls.FindIndex(m=>m.Name=="DeepCopy")<calls.IndexOf(serializer)&&
            calls.FindIndex(m=>m.Name=="CompressString")>calls.IndexOf(serializer)&&calls.FindIndex(m=>m.Name=="CmdSyncHostSave")>calls.IndexOf(serializer)&&
            !calls.Any(m=>m.DeclaringType==typeof(JsonConvert)&&m.Name=="SerializeObject"),"Room save must be filtered after copying and before compression");
        var init=typeof(FightManager).GetMethod("$Rougamo_Init",BindingFlags.Instance|BindingFlags.NonPublic,null,
            new[]{typeof(string),typeof(byte[]),typeof(byte[]),typeof(float),typeof(float)},null);
        var raw=read.Invoke(null,new object?[]{init,null});
        var routed=(IEnumerable)typeof(NativeModes).GetMethod("RouteBattleRoles",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,new[]{raw})!;
        var writes=routed.Cast<object>().Select(i=>i.GetType().GetField("operand")!.GetValue(i)).OfType<MethodInfo>().ToList();
        Check(writes.Count(m=>m.Name=="SendBattleRoles")==1&&!writes.Any(m=>m.Name=="SendRPCInternal"),"Battle RPC bypassed recipient filtering");
        var bless=typeof(RoleTable).GetMethod("$Rougamo_TryAddBless",BindingFlags.Instance|BindingFlags.NonPublic);
        var schedule=read.Invoke(null,new object?[]{bless,null});
        var guarded=(IEnumerable)typeof(OriginWriteJournal).GetMethod("TrackGrantDelay",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,new[]{schedule})!;
        Check(guarded.Cast<object>().Select(i=>i.GetType().GetField("operand")!.GetValue(i)).OfType<MethodInfo>().Count(m=>m.Name=="CaptureDelay")==1,
            "Missed the host's scheduled threshold closure");
        var originals=new[]{"host","b","a"}.ToDictionary(id=>id,id=>JsonConvert.SerializeObject(new {Id=id,
            SpecialVarMap=new Dictionary<string,string>{{"Aura.Expedition.CardLife/1/x",id+"-life"},{"Aura.Core.Expedition.Decisions.Member.1",id+"-order"}},
            money=100,cardList=new[]{new {InstanceID="card-"+id}}}));
        try{NativeModes.BattleRoleBytes(originals,"not-member");throw new InvalidDataException("Unverified retry can overwrite the player");}
        catch(InvalidOperationException){}
        foreach(string recipient in new[]{"b","a"})
        {
            var slots=JsonConvert.DeserializeObject<Dictionary<string,string>>(GZip.DecompressToString(NativeModes.BattleRoleBytes(originals,recipient)))!;
            Check(slots.Keys.SequenceEqual(originals.Keys),"Battle seating changed");
            foreach(var pair in slots)
                Check(pair.Key==recipient?pair.Value==originals[pair.Key]:
                    JObject.Parse(pair.Value).Count==1&&JsonConvert.DeserializeObject<RoleTable>(pair.Value)!.Id==pair.Key,
                    "Remote battle slot leaked an order or lost the local retry snapshot");
        }

        var host=new Dictionary<string,string>{{"Aura.Core.Mode","Abyss"},{"Aura.Core.Mode.Expedition","floor"},
            {"Aura.Shared.Network.AdventureId","run"},{"ExDeleteCard","1"},{"ThirdParty","preserved"},
            {"Aura.Core.Expedition.Decisions","secret-orders"},{"Aura.Expedition.CardBook/1/a","secret-tags"},
            {"Aura.Market.Shelf/1/b","secret-shelf"},{"Aura.Market.Order/1/id","secret-order"},
            {"Aura.Core.Opening.member","secret-opening"},{"Aura.Core.CardWallet.x","secret-wallet"},
            {"Aura.CareerRank/1/b","secret-career"},{"Aura.Familiar.Loadout/1/member","secret-loadout"}};
        string before=JsonConvert.SerializeObject(host);
        var copy=new SaveInfo{GameVars=host,roleTable=null,ShareCards=null,ShareRelics=null};
        var json=(string)serializer.Invoke(null,new object[]{copy,Formatting.None})!;
        var shared=JObject.Parse(json)["GameVars"]!;
        Check(!json.Contains("secret-")&&before==JsonConvert.SerializeObject(host)&&
            (string?)shared["Aura.Core.Mode.Expedition"]=="floor"&&(string?)shared["Aura.Core.Mode"]=="Abyss"&&
            (string?)shared["Aura.Shared.Network.AdventureId"]=="run"&&(string?)shared["ThirdParty"]=="preserved"&&
            (string?)shared["ExDeleteCard"]=="1"&&(string?)shared["Aura.Core.Expedition.HasDecisions"]=="1","Room serialization changed the host or exposed personal data");

        var order=new ExpeditionDecision{Members=new[]{"host","a","b"},CostKeys=new Dictionary<string,string>{{"a","key"}}};
        order.OriginalRoles["a"]="a-role";order.OriginalRoles["b"]="b-role";
        order.Proofs["host"]="host-proof";order.Missing["a"]=1;order.ExpectedMissing["host"]=2;
        order.Checkpoints["b"]=new ExpeditionCheckpoint();
        foreach(string recipient in new[]{"a","b"})
        {
            var own=NativeModes.MemberDecision(order,recipient);
            Check(own.OriginalRoles.Single().Value==recipient+"-role"&&own.Proofs.Count==0&&own.CostKeys==null&&
                own.ExpectedMissing.Count==0&&own.Missing.Count==(recipient=="a"?1:0)&&own.Checkpoints.Count==(recipient=="b"?1:0),
                "A member received another member's private row");
        }
        Check(order.OriginalRoles.Count==2&&order.CostKeys.Count==1&&order.Proofs.Count==1,"Projection mutated original receipts");
        order.Owner="a";
        try{NativeModes.MemberDecision(order,"b");throw new InvalidDataException("Personal decision visible to second member");}
        catch(InvalidOperationException){}
    }
}
