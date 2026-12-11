using System;
using System.Text;
using Aura.Core.Companions;
using Fight.ObjTarget;
using HarmonyLib;

namespace Aura.Core.Records
{
    // Native target commands have no operation identity. A witness travels on the individual command,
    // while a separate Core message authenticates the actual sending endpoint. Neither channel suffices alone.
    internal sealed class NativeRecordTransfers:IDisposable
    {
        private const string HookId="Aura.Core.Records.NativeTransfer",Prefix="Aura.Core.Record/1/";
        private readonly Harmony patches=new Harmony(HookId);
        private readonly AdventureRecordService owner;
        private readonly Action<string> log;
        private static NativeRecordTransfers? current;
        [ThreadStatic] internal static AdventureRecordService.Transfer? Current;
        internal NativeRecordTransfers(AdventureRecordService owner,Action<string> log)
        {
            this.owner=owner;this.log=log;current=this;
            try
            {
                var send=AccessTools.Method(typeof(FightManager),"CmdSendEvent")??throw new MissingMethodException("CmdSendEvent");
                var route=AccessTools.Method(typeof(FightManager),"UserCode_CmdSendEvent__String__String__String__String__Byte[]__String[]")??
                    Array.Find(typeof(FightManager).GetMethods(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic),
                        m=>m.Name.StartsWith("UserCode_CmdSendEvent__",StringComparison.Ordinal));
                var execute=AccessTools.Method(typeof(ObjTargetAction),"InternalExecute")??throw new MissingMethodException("ObjTargetAction.InternalExecute");
                patches.Patch(send,prefix:new HarmonyMethod(typeof(NativeRecordTransfers),nameof(Sending)));
                if(route!=null)patches.Patch(route,postfix:new HarmonyMethod(typeof(NativeRecordTransfers),nameof(Routed)));
                patches.Patch(execute,prefix:new HarmonyMethod(typeof(NativeRecordTransfers),nameof(Entering)),
                    finalizer:new HarmonyMethod(typeof(NativeRecordTransfers),nameof(Leaving)));
            }
            catch(Exception ex){Diag.For(log, "records.native-transfer-unavailable")?.Write(("reason", ex.GetBaseException()));}
        }
        private static void Sending(string __0,string __1,string __2,string __3,ref byte[] __4,string[] __5)
        {
            var hooks=current;var action=CompanionProjectionService.SendingRecordAction(__2);
            if(hooks==null||action==null||__0!="OnlineDamage"||__5?.Length!=4||__5[1]!=__3||__5[2]!=__2)return;
            try
            {
                bool native=GameConfigManager.Instance.NativeIds.Contains(__3);
                int originalLength=__4?.Length??0;
                if(native?originalLength!=0:originalLength==0)return;
                string? id=hooks.owner.ClaimTransfer(action,__1,__5);if(id==null)return;
                // The host ignores the blob for native definitions. For authored definitions its bundled
                // MemoryPackSerializer.Deserialize<T>(ReadOnlySpan) consumes one dictionary and ignores the tail.
                // Preserve the complete native prefix and every script-visible dictionary field.
                var marker=Encoding.ASCII.GetBytes(Prefix+id);
                var tagged=new byte[checked(originalLength+marker.Length)];
                if(originalLength>0)Buffer.BlockCopy(__4!,0,tagged,0,originalLength);
                Buffer.BlockCopy(marker,0,tagged,originalLength,marker.Length);__4=tagged;
            }
            catch(Exception ex){Diag.For(hooks.log, "records.transfer-send-unavailable")?.Write(("reason", ex.GetBaseException()));}
        }
        private static void Routed(string __0,string __1,string __2,string __3)
        {if(__0=="OnlineDamage")current?.owner.Routed(__2,__3,__1);}
        private static void Entering(ObjTargetAction __instance,out AdventureRecordService.Transfer? __state)
        {
            __state=Current;Current=null;var hooks=current;
            if(hooks==null||__instance.ToAction!="OnlineDamage"||__instance.ThisVars?.Length!=4||__instance.theData==null)return;
            try
            {
                int size=Prefix.Length+32,offset=__instance.theData.Length-size;if(offset<0)return;
                string marker=Encoding.ASCII.GetString(__instance.theData,offset,size);
                if(marker.StartsWith(Prefix,StringComparison.Ordinal))Current=hooks.owner.ReceiveNativeTransfer(marker.Substring(Prefix.Length),
                    __instance.SourceInstanceId,__instance.FromDataConfigId,__instance.InstanceId,__instance.ThisVars);
            }
            catch(Exception ex){Diag.For(hooks.log, "records.transfer-read-unavailable")?.Write(("reason", ex.GetBaseException()));}
        }
        private static void Leaving(AdventureRecordService.Transfer? __state){Current=__state;}
        public void Dispose(){if(ReferenceEquals(current,this)){current=null;Current=null;patches.UnpatchAll(HookId);}}
    }
}
