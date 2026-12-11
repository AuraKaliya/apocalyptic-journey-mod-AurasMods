using System;
using System.Linq;
using Aura.Core.Api.Adventure.Wallets;
using Data.Save;
using HarmonyLib;
using Mirror;

namespace Aura.Core.Adventure.Wallets
{
    internal static class WalletTruthCapture
    {
        [ThreadStatic] private static GameRuntimeData? source;
        [ThreadStatic] private static Action<int>? onWrite;
        [ThreadStatic] private static Exception? failure;
        internal static bool BeforeNotification(GameRuntimeData __instance,string __0)
        {
            if(__0!="Truth"||!ReferenceEquals(source,__instance)||onWrite==null)return true;
            var capture=onWrite;onWrite=null;
            try{capture(__instance.Truth);return true;}catch(Exception error){failure=error;return false;}
        }
        internal static void Apply(GameRuntimeData profile,int after,Action<int> capture)
        {
            if(!WalletGoldCapture.Available)throw new InvalidOperationException("The original profile notification observer is unavailable.");
            var old=source;var callback=onWrite;var priorFailure=failure;source=profile;onWrite=capture;failure=null;
            try
            {
                profile.Truth=after;
                if(failure!=null)throw new InvalidOperationException("The original truth notification could not be sealed.",failure);
                if(onWrite!=null)throw new InvalidOperationException("The native truth setter returned without its original notification.");
            }
            finally{source=old;onWrite=callback;failure=priorFailure;}
        }
    }
    internal static class WalletGoldCapture
    {
        private sealed class Span
        {
            internal RoleTable Role=null!;internal Action<int> Capture=null!;internal bool Seen;internal Exception? Failure;
        }
        [ThreadStatic] private static Span? active;
        internal static bool Available;
        internal static bool BeforeNotification(RoleTable __instance,string __0)
        {
            var span=active;
            if(span==null||span.Seen||__0!="Money"||!ReferenceEquals(__instance,span.Role))return true;
            span.Seen=true;
            try{span.Capture(__instance.Money);return true;}catch(Exception e){span.Failure=e;return false;}
        }
        internal static void Add(RoleTable role,int requested,Action<int> capture)
        {
            if(!Available||(long)(int)role.Money+requested<0)throw new InvalidOperationException("The original native gold observer is unavailable.");
            if(requested==0){capture(role.Money);return;}
            var previous=active;var span=new Span{Role=role,Capture=capture};active=span;
            try
            {
                role.Money=(int)Math.Min(int.MaxValue,(long)(int)role.Money+requested);
                if(span.Failure!=null)throw new InvalidOperationException("The original native gold marker could not be written.",span.Failure);
                if(!span.Seen)throw new InvalidOperationException("The native gold setter produced no attributable original notification.");
            }
            finally{active=previous;}
        }
    }
    internal sealed partial class CardWalletService
    {
        private static CardWalletService? native;
        private const string PatchId="Aura.Core.Adventure.CardWallets";
        private Harmony? hooks;
        [ThreadStatic] private static string? sender;
        internal void AttachNative()
        {
            if(hooks!=null)return;
            var instance=new Harmony(PatchId);
            try
            {
                var notify=new HarmonyMethod(typeof(WalletGoldCapture),nameof(WalletGoldCapture.BeforeNotification)){priority=Priority.First};
                instance.Patch(AccessTools.Method(typeof(RoleTable),"OnPropertyChanged"),prefix:notify);
                instance.Patch(AccessTools.Method(typeof(GameRuntimeData),"OnPropertyChanged"),
                    prefix:new HarmonyMethod(typeof(WalletTruthCapture),nameof(WalletTruthCapture.BeforeNotification)){priority=Priority.First});
                instance.Patch(AccessTools.Method(typeof(PlayerManager),"InvokeUserCode_CmdSyncRoleTable__RoleTable"),
                    prefix:new HarmonyMethod(typeof(CardWalletService),nameof(EnterSender)),finalizer:new HarmonyMethod(typeof(CardWalletService),nameof(ExitSender)));
                var protect=new HarmonyMethod(typeof(CardWalletService),nameof(PreserveRole)){priority=Priority.Last};
                instance.Patch(AccessTools.Method(typeof(GameServer),"ReceiveRoleTable"),prefix:protect);
                instance.Patch(AccessTools.Method(typeof(GameSaveManager),"UpdateRoles"),prefix:protect);
                hooks=instance;native=this;WalletGoldCapture.Available=true;
            }
            catch(Exception e){instance.UnpatchAll(PatchId);Diag.For(log, "wallet.native-unavailable")?.Write(("reason", e.GetBaseException()));}
        }
        private static void EnterSender(NetworkConnectionToClient __2,ref string? __state)
        {__state=sender;sender=__2?.identity?.GetComponent<PlayerManager>()?.PlayerId??"";}
        private static void ExitSender(string? __state)=>sender=__state;
        private static bool PreserveRole(ref RoleTable __0)
        {
            var w=native;if(w==null||!w.Authority||__0==null||w.orders.Count==0)return true;
            var incoming=__0;
            if(sender!=null&&sender!=incoming.Id)return false;
            try
            {
                var save=WalletNative.CurrentSave();if(save==null||WalletNative.SaveId(save)!=w.currentSave)return true;
                foreach(var pending in w.orders.Values.Where(o=>o.Actor==incoming.Id&&o.Proposal>0&&o.GoldSeal.Length==0&&save.GameVars.TryGetValue(o.Field,out var world)&&world==Prepared(o)))
                {
                    if(!incoming.SpecialVarMap.ContainsKey(pending.Field)&&save.roleTable.TryGetValue(incoming.Id,out var prior)&&prior.SpecialVarMap.TryGetValue(pending.Field,out var mark))
                    {
                        if(WalletNative.TryGold(mark,pending,out _)){__0=prior;return true;}
                        if(mark==WalletNative.RoleReservation(pending))incoming.SpecialVarMap[pending.Field]=mark;
                    }
                }
                var seals=w.orders.Values.Where(o=>o.Actor==incoming.Id&&o.GoldSeal.Length>0&&save.GameVars.TryGetValue(o.Field,out var world)&&world==Sealed(o,o.GoldSeal)).ToArray();
                if(seals.Length==0)return true;
                bool Has(RoleTable? role)=>role?.SpecialVarMap!=null&&seals.All(o=>role.SpecialVarMap.TryGetValue(o.Field,out var seal)&&seal==o.GoldSeal);
                if(Has(incoming))return true;
                save.roleTable.TryGetValue(incoming.Id,out var durable);
                if(!Has(durable))return false;
                __0=durable!;return true;
            }
            catch(Exception e){w.Issue("native-role/"+incoming.Id,e.GetBaseException().Message);return false;}
        }
        private void CloseNative(){if(ReferenceEquals(native,this)){native=null;WalletGoldCapture.Available=false;}hooks?.UnpatchAll(PatchId);hooks=null;}
    }
}
