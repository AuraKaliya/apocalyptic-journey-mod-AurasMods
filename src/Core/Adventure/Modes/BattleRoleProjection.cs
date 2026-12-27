using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Aura.Core.Api.Hosting;
using Aura.Core.Networking.Commands;
using HarmonyLib;
using Mirror;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    private void AttachBattleRoles()
    {
        var init=AccessTools.DeclaredMethod(typeof(FightManager),"$Rougamo_Init",
            new[]{typeof(string),typeof(byte[]),typeof(byte[]),typeof(float),typeof(float)});
        patches.Patch(init,transpiler:new HarmonyMethod(typeof(NativeModes),nameof(RouteBattleRoles)));
        patches.Patch(AccessTools.DeclaredMethod(typeof(FightManager),"$Rougamo_RpcFightCheck",Type.EmptyTypes),
            prefix:new HarmonyMethod(typeof(NativeModes),nameof(BattleRosterReady)));
    }

    private (FightManager Fight,ScopeRef Scope,string Level)? waitingBattle;
    private static bool BattleRosterReady(FightManager __instance)
    {
        if(current is not {} modes||!NetworkServer.active||!__instance.isServer||
            __instance.waitCount<NetworkServer.connections.Count)return true;
        foreach(var peer in __instance.netIdentity.observers.Values)
        {
            if(!peer.isReady||ReferenceEquals(peer,NetworkServer.localConnection))continue;
            var player=MirrorCommandDriver.PlayerOf(peer);
            if(player!=null&&GameServer.Instance?.RoleTables?.ContainsKey(player)==true)continue;
            // Wait before RpcFightCheck consumes waitCount or acquires a pooled writer.
            if(modes.waitingBattle==null)
            {
                Diag.For(modes.World.Log,"mode.battle-awaiting-roster")?.Write(("connection",peer.connectionId));
                Witch.UI.UIManager.Instance?.ShowTip("正在等待房间成员与战斗角色同步。");
            }
            modes.waitingBattle=(__instance,modes.World.ActiveScope,__instance.level);
            return false;
        }
        modes.waitingBattle=null;
        return true;
    }

    internal void RetryBattleRoster()
    {
        if(waitingBattle is not {} pending)return;
        var fight=pending.Fight;
        if(!NetworkServer.active||fight==null||!ReferenceEquals(FightManager.Instance,fight)||!fight.isServer||
            !pending.Scope.Equals(World.ActiveScope)||fight.level!=pending.Level||fight.waitCount<NetworkServer.connections.Count)
        {waitingBattle=null;return;}
        if(BattleRosterReady(fight))fight.RpcFightCheck();
    }

    private static IEnumerable<CodeInstruction> RouteBattleRoles(IEnumerable<CodeInstruction> instructions)
    {
        var code=instructions.ToList();
        var send=code.Single(i=>i.operand is MethodInfo m&&m.DeclaringType==typeof(NetworkBehaviour)&&m.Name=="SendRPCInternal");
        int index=code.IndexOf(send);
        send.opcode=OpCodes.Call;
        send.operand=AccessTools.DeclaredMethod(typeof(NativeModes),nameof(SendBattleRoles));
        // Reuse the game's function hash, owner policy, channel and original packed host payload.
        code.InsertRange(index,Enumerable.Range(1,5).Select(n=>new CodeInstruction(OpCodes.Ldarg,(short)n)));
        return code;
    }

    internal static byte[] BattleRoleBytes(Dictionary<string,string> originals,string recipient)
    {
        if(string.IsNullOrEmpty(recipient)||!originals.ContainsKey(recipient))
            throw new InvalidOperationException("等待核对战斗成员与原始角色。");
        // FightInit deserializes all slots in order. Only the player's own slot is
        // used for ResetFight. OtherPlayer reads shared combat data from roleQueue.
        var slots=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var pair in originals)
            slots.Add(pair.Key,pair.Key==recipient?pair.Value:JsonConvert.SerializeObject(new {Id=pair.Key}));
        return GZip.CompressString(JsonConvert.SerializeObject(slots));
    }

    private static void SendBattleRoles(FightManager fight,string function,int hash,NetworkWriter hostPayload,int channel,bool includeOwner,
        string level,byte[] queue,byte[] packed,float positive,float enemyHp)
    {
        if(!NetworkServer.active||!fight.isServer)return;
        var identity=fight.netIdentity;
        if(identity.observers==null||identity.observers.Count==0)return;
        var text=GZip.DecompressToString(packed);
        // An empty string is the game's retry command. Every peer keeps its existing snapshot.
        var originals=text.Length==0?null:JsonConvert.DeserializeObject<Dictionary<string,string>>(text)
            ??throw new InvalidOperationException("战斗角色快照不可读。");
        var targets=new Dictionary<NetworkConnectionToClient,byte[]?>();
        foreach(var peer in identity.observers.Values)
        {
            if(!peer.isReady||!includeOwner&&peer==identity.connectionToClient)continue;
            if(originals==null||ReferenceEquals(peer,NetworkServer.localConnection)){targets.Add(peer,null);continue;}
            string? member=MirrorCommandDriver.PlayerOf(peer);
            if(string.IsNullOrEmpty(member)||!originals.ContainsKey(member))
            {
                Diag.For(current?.World.Log,"mode.battle-role-unresolved")?.Write(("method",function),("connection",peer.connectionId));
                return;
            }
            targets.Add(peer,BattleRoleBytes(originals,member));
        }
        foreach(var target in targets)
        {
            var peer=target.Key;
            void Send(NetworkWriter writer)=>peer.Send(new RpcMessage{netId=fight.netId,componentIndex=fight.ComponentIndex,
                functionHash=unchecked((ushort)hash),payload=writer.ToArraySegment()},channel);
            if(target.Value==null){Send(hostPayload);continue;}
            using var local=NetworkWriterPool.Get();
            local.WriteString(level);
            local.WriteBytesAndSize(queue);
            local.WriteBytesAndSize(target.Value);
            local.WriteFloat(positive);local.WriteFloat(enemyHp);
            Send(local);
        }
    }
}
