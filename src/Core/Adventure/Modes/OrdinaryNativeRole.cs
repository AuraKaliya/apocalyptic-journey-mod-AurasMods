using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Data.Save;
using HarmonyLib;
using Witch;
using Witch.Core;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        private const string OrdinaryDeck="Aura.Core.Ordinary.Deck";
        private const string OrdinaryRelics="Aura.Core.Ordinary.Relics";
        private const string OrdinaryPartner="Aura.Core.Ordinary.Partner";
        private const string PreparationBless="Aura.Core.Ordinary.PreparationBless";
        private RoleTable? preparingOrdinaryRole;
        private HashSet<DataConfig>? priorBlessings;
        private readonly Dictionary<string,string> readyOrders=new Dictionary<string,string>(StringComparer.Ordinal);
        private static readonly System.Reflection.FieldInfo NativeReady=AccessTools.Field(typeof(GameEntryUI),"Ready"),SelfReady=AccessTools.Field(typeof(GameEntryUI),"selfReady"),
            StartInProgress=AccessTools.Field(typeof(GameEntryUI),"HasStartGame");
        private GameEntryUI? OrdinaryWindow()=>Witch.UI.UIManager.Instance?.GetUI<GameEntryUI>("GameEntryUI");
        private bool ReadyInLobby(string player)
        {
            var ui=OrdinaryWindow();
            return ui!=null&&(NativeReady.GetValue(ui) is Dictionary<string,bool> flags&&flags.TryGetValue(player,out var value)&&value||
                player==World.HostAccess.LocalPlayer.Id&&!Mirror.NetworkServer.active&&SelfReady.GetValue(ui) is true);
        }
        internal bool OrdinaryEditingOpen(string player)=>OrdinaryWindow() is GameEntryUI ui&&ui.isActiveAndEnabled&&
            (checkingDeparture&&player==World.HostAccess.LocalPlayer.Id||StartInProgress.GetValue(ui) is false&&!ReadyInLobby(player));
        internal bool OrdinaryRestored(string player)=>restored.Contains(player)||GameServer.Instance?.RoleTables?.TryGetValue(player,out var role)==true&&role?.IsStarted==true;
        internal bool OrdinaryNewMember(string player)=>freshlyCreated.Contains(player)&&!restored.Contains(player)&&
            GameServer.Instance?.LobbyInfo?.AddedPlayers?.Any(p=>p.Id==player)==true&&
            (!GameServer.Instance.RoleTables.TryGetValue(player,out var role)||role?.IsStarted==false);
        internal bool OrdinaryEditable(string player)=>!collectingForLaunch&&OrdinaryEditingOpen(player)&&OrdinaryNewMember(player);
        private bool OrdinaryLaunchApproved(string player)=>player==World.HostAccess.LocalPlayer.Id||
            ReadyInLobby(player)&&readyOrders.TryGetValue(player,out var accepted)&&accepted==World.OrdinaryStamp(player);
        private static void OrdinaryReadyChanged(ModHookContext c)=>Call(h=>
        {
            if(c.Target is not GameEntryUI ui||!ReferenceEquals(ui,h.OrdinaryWindow())||c.Arguments.Length!=2||
                c.Arguments[0] is not bool ready||c.Arguments[1] is not string player)return;
            if(Mirror.NetworkServer.active)
            {
                if(ready)h.readyOrders[player]=h.World.OrdinaryStamp(player);else h.readyOrders.Remove(player);
                h.World.PublishFinale();
            }
            h.World.NotifyOrdinaryView();
        });
        private void ObserveOrdinaryMembers(IDictionary<string,RoleTable>? known)
        {
            if(!Mirror.NetworkServer.active||known==null||GameServer.Instance?.LobbyInfo?.AddedPlayers==null)return;
            foreach(var member in GameServer.Instance.LobbyInfo.AddedPlayers)
            {
                if(known.TryGetValue(member.Id,out var role)&&role!=null)
                {
                    if(role.IsStarted){restored.Add(member.Id);freshlyCreated.Remove(member.Id);}
                    else{restored.Remove(member.Id);freshlyCreated.Add(member.Id);}
                }
                else{restored.Remove(member.Id);freshlyCreated.Add(member.Id);}
            }
        }
        private void BeforeOrdinaryCareer(RoleTable role)
        {
            preparingOrdinaryRole=null;priorBlessings=null;
            if(!ReferenceEquals(RoleTable.Instance,role)||World.CurrentSave.Length==0)return;
            bool entering=ReferenceEquals(nativeOpening?.Role,role);
            if(role.IsStarted&&!entering)return;
            if(entering&&role.SpecialVarMap.TryGetValue(OrdinaryPartner,out var marked)&&role.SpecialVarMap.TryGetValue(Signature,out var signature)&&
                marked==signature&&role.SpecialVarMap.TryGetValue(Companion,out var familiar)&&Exists(Api.Adventure.Modes.StartSlot.Familiar,familiar))
            {
                var resolved=new DataConfig(familiar,DataType.Partner);RemoveEarlierPreparationBless(role,resolved.data["Bless"]);GameEntryUI.partner=resolved;
            }
            // Even a null UI partner is materialised by the native method. Only the newly added physical blessing receives a source.
            preparingOrdinaryRole=role;priorBlessings=new HashSet<DataConfig>(role.blessingConfigs);
        }
        private static void AfterOrdinaryCareer(ModHookContext c)=>Call(h=>
        {
            var role=h.preparingOrdinaryRole;var before=h.priorBlessings;h.preparingOrdinaryRole=null;h.priorBlessings=null;
            if(role==null||before==null||!ReferenceEquals(RoleTable.Instance,role)||GameEntryUI.partner?.data==null||
                !GameEntryUI.partner.data.TryGetValue("Bless",out var id))return;
            var held=role.blessingConfigs.Where(b=>b?.data?["Id"]==id&&!before.Contains(b)).ToArray();
            if(held.Length==1)held[0].Vars[PreparationBless]=h.PreparationOrigin(role,held[0]);
        });
        private string PreparationOrigin(RoleTable role,DataConfig bless)=>Aura.Foundation.Storage.AtomicFileStore.Key(
            Newtonsoft.Json.JsonConvert.SerializeObject(new[]{World.CurrentSave,role.Id,bless.InstanceID,bless.data["Id"]}));
        private void RemoveEarlierPreparationBless(RoleTable role,string accepted)
        {
            foreach(var value in role.blessingConfigs.Where(b=>b.data["Id"]!=accepted&&b.Vars.TryGetValue(PreparationBless,out var stamp)&&stamp==PreparationOrigin(role,b)).ToArray())role.blessingConfigs.Remove(value);
        }
    }
}
