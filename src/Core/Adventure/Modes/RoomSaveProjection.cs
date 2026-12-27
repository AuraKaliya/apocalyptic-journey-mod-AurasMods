using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Data.Save;
using HarmonyLib;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    // The native RPC is one broadcast for every client. Individual orders travel only
    // via the corresponding authenticated member projection.
    private const string RoomChoiceFlag="Aura.Core.Expedition.HasDecisions";
    private static readonly string[] PrivateSavePrefixes={
        "Aura.Core.","Aura.Expedition.","Aura.Market.","Aura.OpeningStory/","Aura.CheckedPrize.",
        "Aura.Career.","Aura.CareerRank.","Aura.CareerRank/","Aura.Familiar.","Aura.OriginMilestone/"
    };

    private void AttachRoomSaveProjection()
    {
        var send=AccessTools.DeclaredMethod(typeof(PlayerManager),"$Rougamo_UserCode_CmdSendSave",Type.EmptyTypes);
        patches.Patch(send,prefix:new HarmonyMethod(typeof(NativeModes),nameof(CanCopyRoomSave)),
            transpiler:new HarmonyMethod(typeof(NativeModes),nameof(FilterRoomSerialization)));
        AttachBattleRoles();
    }

    // Receipts belong to the original. The native RPC strips fields from a deep
    // copy, which would otherwise bypass the pending floor and map checks.
    private static bool CanCopyRoomSave()=>GameSaveManager.GetNowSave() is {} original&&CanSaveOriginal(original);

    private static IEnumerable<CodeInstruction> FilterRoomSerialization(IEnumerable<CodeInstruction> instructions)
    {
        var code=instructions.ToList();
        var serialize=typeof(JsonConvert).GetMethod(nameof(JsonConvert.SerializeObject),new[]{typeof(object),typeof(Formatting)});
        var call=code.Single(i=>i.opcode==OpCodes.Call&&Equals(i.operand,serialize));
        call.operand=AccessTools.DeclaredMethod(typeof(NativeModes),nameof(SerializeRoomCopy));
        return code;
    }

    private static string SerializeRoomCopy(object value,Formatting formatting)
    {
        if(value is not SaveInfo copy||ReferenceEquals(copy,GameSaveManager.GetNowSave())||
            copy.roleTable!=null||copy.ShareCards!=null||copy.ShareRelics!=null)
            throw new InvalidOperationException("缺少已移除角色和共享物品的存档副本，已停止房间同步。");
        if(copy.GameVars!=null)copy.GameVars=RoomVariables(copy.GameVars);
        return JsonConvert.SerializeObject(copy,formatting);
    }

    internal static Dictionary<string,string> RoomVariables(Dictionary<string,string> original)
    {
        var result=new Dictionary<string,string>(original.Comparer);
        foreach(var pair in original)
        {
            var key=pair.Key;
            if(key==AdventureModeService.Marker||key==ExpeditionKey||key.StartsWith("Aura.Core.ModeCounters.",StringComparison.Ordinal)||
                !PrivateSavePrefixes.Any(prefix=>key.StartsWith(prefix,StringComparison.Ordinal)))
                result.Add(key,pair.Value);
        }
        // Client inventory protection also runs before the member channel is ready.
        if(original.ContainsKey(ChoiceColumn))result.Add(RoomChoiceFlag,"1");
        return result;
    }
}
