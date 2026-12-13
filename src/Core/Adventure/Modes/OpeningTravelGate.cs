using System;
using System.Linq;
using HarmonyLib;
using Mirror;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        // These operations compare each whole native role across checkpoints. Enrich it only after its own order releases it.
        internal static bool HoldsRoleForOriginalOperation(string player)
        {
            var h = current;
            if (h == null) return false;
            if (MapManager.Instance?.ModeMapManager != null && MapManager.Instance.Level <= 0 &&
                h.World.WantsOpening(h.World.ActiveScope)) return true;
            if (!ReferenceEquals(ActiveExpedition(), h) || h.installedPlan?.Expedition?.Choices == null) return false;
            var floor = h.ReadFloor();
            if (floor == null) return true;
            if (h.World.IsRemote)
                return h.replicaChoices.Any(row => row.Save == h.World.CurrentSave && row.Accepted &&
                    row.Members.Contains(player) && !row.Proofs.ContainsKey(player));
            return h.ChoiceBook(floor).Rows.Values.Any(row => row.Save == h.World.CurrentSave && row.Accepted &&
                row.Members.Contains(player) && !row.Proofs.ContainsKey(player));
        }

        internal static bool InventoryHeld(string player)
        {
            var h=current;
            if(h==null)return false;
            bool recorded=Data.Save.GameSaveManager.GetNowSave()?.GameVars?.ContainsKey(ChoiceColumn)==true;
            if(recorded||h.installedPlan?.Expedition?.Choices!=null)
            {
                // Listen precedes ScopeOpened on the host as well. Never compare a pending
                // original against a role that has already been enriched by this release.
                if(h.installedPlan?.Expedition?.Choices==null||h.lifetime?.Adventure is not {} active||
                    !h.GrantStateReady(active,h.installedPlan.ModeId))return true;
            }
            return HoldsRoleForOriginalOperation(player);
        }

        internal static string? OriginalUploadOwner => reportedOwner;

        internal static bool MayDeliverOriginalThreshold(RoleTable role,string definition) =>
            current?.World.AllowOriginalAwardChild(role,definition) ?? true;

        private void AttachOpeningGates()
        {
            AttachOpeningStoryPages();
            OriginWriteJournal.Attach(patches,World.Log);
            foreach(string method in new[]{"TryContinue","SelectMap"})
                patches.Patch(AccessTools.Method(typeof(MapSelectUI),method),prefix:new HarmonyMethod(typeof(NativeModes),nameof(CanContinueOpening)));
            foreach(string method in new[]{"UserCode_CmdReadyToNextMap__NetworkConnectionToClient","UserCode_CmdNextMap"})
                patches.Patch(AccessTools.Method(typeof(MapManager),method),prefix:new HarmonyMethod(typeof(NativeModes),nameof(CanAdvanceOpening)));
            patches.Patch(AccessTools.Method(typeof(Data.Save.GameSaveManager), "UpdateRoles"),
                prefix: new HarmonyMethod(typeof(NativeModes), nameof(ProtectAwardRole)));
            patches.Patch(AccessTools.Method(typeof(GameServer),"ReceiveRoleTable"),prefix:new HarmonyMethod(typeof(NativeModes),nameof(ProtectOpening)));
            patches.Patch(AccessTools.Method(typeof(PlayerManager),"CmdSyncRoleTable"),prefix:new HarmonyMethod(typeof(NativeModes),nameof(StampOpening)));
            patches.Patch(AccessTools.Method(typeof(PlayerManager),"InvokeUserCode_CmdSyncRoleTable__RoleTable"),
                prefix:new HarmonyMethod(typeof(NativeModes),nameof(RoleSender)),finalizer:new HarmonyMethod(typeof(NativeModes),nameof(LeaveSender)));
            patches.Patch(AccessTools.Method(typeof(ScriptExecutor),"RunScript",new[]{typeof(string)}),
                prefix:new HarmonyMethod(typeof(NativeModes),nameof(BeforeOpeningScript)),postfix:new HarmonyMethod(typeof(NativeModes),nameof(AfterOpeningScript)));
        }
        private static bool CanContinueOpening(MapSelectUI __instance)
        {
            var h=current;if(h==null||!h.World.WantsOpening(h.World.ActiveScope))return true;
            if(!ReferenceEquals(UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI"),__instance))return false;
            if(h.World.CanTravelOpening(true,out var reason))return true;
            if(!h.World.PreparationReady(true,out _))h.World.OpenPreparationPanel();
            UIManager.Instance?.ShowTip(reason);return false;
        }
        private static bool CanAdvanceOpening()
        {
            var h=current;if(h==null||h.World.CanTravelOpening(true,out var reason))return true;
            Diag.For(h.World.Log, "mode.opening-travel-held")?.Write(("reason", reason));return false;
        }
        [ThreadStatic] private static string? reportedOwner;
        private static void RoleSender(NetworkConnectionToClient __2,out string? __state)
        {
            __state=reportedOwner;reportedOwner=__2?.identity?.GetComponent<PlayerManager>()?.PlayerId??"";
        }
        private static void LeaveSender(string? __state)=>reportedOwner=__state;
        private static void StampOpening(RoleTable __0)
        {
            try{Aura.Core.Companions.FamiliarSelectionService.StampCounterUpload(__0);current?.World.StampRoleAward(__0);current?.World.StampOutgoingOpening(__0);}catch(Exception e){Diag.For(current?.World.Log, "mode.opening-role-stamp")?.Write(("reason", e.GetBaseException()));}
        }
        private static void BeforeOpeningScript(ScriptExecutor __instance,string __0,out OpeningNativeRole.NativeBlessing? __state)
        {
            __state=null;
            try
            {
                if(__0!="OwnScript")return;
                var h=current;
                if(ActiveExpedition()==h&&h?.activeGrantOpening is OpeningOrder order&&RoleTable.Instance?.Id==order.Player&&h.World.CurrentSave==order.Save)
                    __state=OpeningNativeRole.BeginMilestone(RoleTable.Instance,order,__instance,__0);
                __state??=h?.World.BeginAwardMilestone(__instance,__0);
                __state??=h?.World.BeginOpeningMilestone(__instance,__0);
            }
            catch(Exception e){Diag.For(current?.World.Log, "mode.opening-milestone-check")?.Write(("reason", e.GetBaseException()));}
        }
        private static void AfterOpeningScript(OpeningNativeRole.NativeBlessing? __state)
        {
            try{if(__state!=null){if(current?.World.CompleteAwardMilestone(__state)==true)return;
                if(ReferenceEquals(current?.activeGrantOpening,__state.Order)&&ReferenceEquals(__state.Role,RoleTable.Instance))OpeningNativeRole.EndMilestone(__state);
                else current?.World.CompleteOpeningMilestone(__state);}}
            catch(Exception e){Diag.For(current?.World.Log, "mode.opening-milestone-unsettled")?.Write(("reason", e.GetBaseException()));}
        }
        private static bool ProtectAwardRole(ref RoleTable __0)
        {
            var world = current?.World;
            if (world == null || __0 == null) return true;
            try{if(!Aura.Core.Companions.FamiliarSelectionService.ProtectCounterUpload(__0,reportedOwner))return false;}
            catch(Exception e){Diag.For(world.Log, "familiar.counter-role-rejected")?.Write(("reason", e.GetBaseException()));return false;}
            if (reportedOwner == null) world.StampRoleAward(__0);
            if (!world.HasOriginalAwards(__0.Id)) return true;
            if (reportedOwner != null && reportedOwner != __0.Id) return false;
            try { __0 = world.PreserveRoleAwards(__0); return true; }
            catch (Exception e) { Diag.For(world.Log, "adventure.origin-role-rejected")?.Write(("reason", e.GetBaseException())); return false; }
        }
        private static bool ProtectOpening(ref RoleTable __0)
        {
            var h=current;if(h==null)return true;
            try{if(!Aura.Core.Companions.FamiliarSelectionService.ProtectCounterUpload(__0,reportedOwner))return false;}
            catch(Exception e){Diag.For(h.World.Log, "familiar.counter-role-rejected")?.Write(("reason", e.GetBaseException()));return false;}
            if(ActiveExpedition()==h&&h.installedPlan?.Expedition?.Choices!=null&&reportedOwner!=null&&
                (reportedOwner.Length==0||__0==null||reportedOwner!=__0.Id))return false;
            if (__0 == null) return false;
            if (reportedOwner != null && reportedOwner != __0.Id && h.World.HasOriginalAwards(__0.Id)) return false;
            if (reportedOwner == null || reportedOwner == __0.Id)
            {
                try { __0 = h.World.PreserveRoleAwards(__0); }
                catch (Exception e) { Diag.For(h.World.Log, "adventure.origin-role-rejected")?.Write(("reason", e.GetBaseException())); return false; }
            }
            if(!h.World.WantsOpening(h.World.ActiveScope))return true;
            if(reportedOwner!=null&&(reportedOwner.Length==0||__0==null||reportedOwner!=__0.Id))return false;
            try{__0=h.World.PreserveOpening(__0);return true;}
            catch(Exception e){Diag.For(h.World.Log, "mode.opening-role-check-failed")?.Write(("reason", e.GetBaseException()));return false;}
        }
    }
}
