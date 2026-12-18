using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.State;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Data.Save;
using Mirror;
using Newtonsoft.Json;
using Witch;
using Witch.Core;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class AdventureModeService
{
    private const string RandomProfile="RandomOption";
    // An accepted native/no-profile choice must also survive the ready handshake without a second read.
    internal sealed class OpeningLoadout
    {
        private (ScopeRef Lobby,string Save,string Player,SessionAccess? Owner,string? Id,ConfiguredOpening? Profile)? entry;
        internal bool Frozen(ScopeRef room,string save,string player)=>entry is {} e&&e.Lobby.Equals(room)&&e.Save==save&&e.Player==player;
        internal void Capture(ScopeRef room,string save,string player,SessionAccess? owner,string? id,ConfiguredOpening? profile)=>
            entry=(room,save,player,owner,id,profile);
        internal void Discard()=>entry=null;
        internal void Retire(SessionAccess owner,string id)
        {
            if(entry is {} e&&owner==e.Owner&&id==e.Id)Discard();
        }
        internal OrdinaryStartChoice? Take(ScopeRef? room,string save,string player,string career)
        {
            var snapshot=entry;
            Discard();
            if(snapshot is not {} e||!room.Equals(e.Lobby)||save!=e.Save||player!=e.Player||
               e.Owner?.IsActive!=true||e.Profile==null)return null;
            using var guard=ExecutionGuard.Restrict(e.Owner);
            return e.Profile.ForCareer(career);
        }
    }
    internal readonly OpeningLoadout Loadout=new();
    internal OrdinaryStartChoice? TakeLoadout(RoleTable role)
    {
        if(!host.HasLocalPlayer||host.LocalPlayer.Id!=role.Id||role.Career?.data==null||IsRemote&&replicaWorld==false)
        {Loadout.Discard();return null;}
        return Loadout.Take(ConfigurationLobby,Save,role.Id,role.Career.data["Id"]);
    }
    internal sealed class RandomOption
    {
        internal readonly SessionAccess Owner;
        private readonly Func<ScopeRef,bool> enabled;
        private readonly string[] tokens={"",""};
        // Two independently renewable selections travel as one fixed-size value.
        private readonly bool[] edited=new bool[2];
        internal string Identity=>tokens[0].PadLeft(32,'0')+tokens[1].PadLeft(32,'0');
        internal static string Token(string? selection,int index)
        {
            if(selection?.Length!=64)return "";
            string value=selection.Substring(index*32,32);
            return value==new string('0',32)?"":value;
        }
        internal void Resume(OrdinaryOrder? order)
        {
            if(order?.OwnedBy(OrdinaryOrderSource.From(Owner,RandomProfile))!=true)return;
            for(int i=0;i<2;i++)if(!edited[i])tokens[i]=Token(order.Selection,i);
        }
        internal bool Selected(int index)=>tokens[index].Length!=0;
        internal void Set(int index,bool random){edited[index]=true;tokens[index]=random?Guid.NewGuid().ToString("N"):"";}
        internal void Reset(){tokens[0]=tokens[1]="";edited[0]=edited[1]=false;}
        internal RandomOption(SessionAccess owner,Func<ScopeRef,bool> read){Owner=owner;enabled=read;}
        internal bool Enabled(ScopeRef scope)
        {
            if(!Owner.IsActive)return false;
            try {using(ExecutionGuard.Restrict(Owner))return enabled(scope);}
            catch(Exception ex){Owner.ReportCallback("selection.random",ex);return false;}
        }
        internal OrdinaryStartChoice Choice()=>new(Selected(0)?OrdinaryStartChoice.Random:null,Selected(1)?OrdinaryStartChoice.Random:null);
    }
    internal RandomOption? randomOption;
    internal void ResumeRandomSelection()
    {
        if(randomOption!=null&&host.HasLocalPlayer)randomOption.Resume(OrdinaryFor(host.LocalPlayer.Id));
    }
    private sealed partial class OrdinaryBound:IStartSelectionApi
    {
        public Result<IDisposable> RegisterRandomOption(Func<ScopeRef,bool> enabled)
        {
            var check=access.CheckControl();if(!check.IsSuccess)return Result<IDisposable>.Failure(check.Error);
            if(enabled==null||world.randomOption!=null)return Result<IDisposable>.Failure(CoreErrorCode.Conflict,"随机选择入口不可用。");
            var option=world.randomOption=new RandomOption(access,enabled);
            var lease=new Subscription(()=>{if(world.randomOption==option){world.randomOption=null;}});
            access.OnClose(lease.Dispose);
            return Result<IDisposable>.Success(lease);
        }
    }
    // Host only. Repeated startup attempts reuse the confirmed selections.
    internal bool RevealAtDeparture(string player,out string reason)
    {
        reason="";
        try
        {
            var order=OrdinaryFor(player);
            if(order==null||order.CareerPool==null&&order.PartnerPool==null)return true;
            bool peer=host.IsAuthority&&host.HasLocalPlayer&&player!=host.LocalPlayer.Id&&order.Source?.Profile==RandomProfile;
            var catalog=peer?null:OrdinaryStartCatalog.Read(false);
            string? Pick(StartSlot slot,string[]? roster,string? previous)
            {
                if(roster==null)return previous;
                var live=catalog?[slot].Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
                bool Present(string id)=>peer?OrdinaryStartCatalog.PeerChoiceExists(slot,id):live!.Contains(id);
                if(previous!=null)
                {
                    if(!roster.Contains(previous,StringComparer.Ordinal)||!Present(previous))throw new InvalidOperationException("已揭晓的选择不可用，请重新选择。");
                    return previous;
                }
                return RandomOpeningSlot(Save+"/"+RandomOption.Token(order.Selection,slot==StartSlot.Career?0:1),player,slot,roster.Where(Present).Distinct(StringComparer.Ordinal));
            }
            var career=Pick(StartSlot.Career,order.CareerPool,order.Career);
            var familiar=Pick(StartSlot.Familiar,order.PartnerPool,order.Familiar);
            if(career==order.Career&&familiar==order.Familiar)return true;
            order.Career=career;order.Familiar=familiar;
            if(order.CareerPool!=null)order.RandomCareer=career;
            if(order.PartnerPool!=null)order.RandomFamiliar=familiar;
            order.Digest=order.Identity();
            var save=GameSaveManager.GetNowSave();string key=OrdinaryKey(player);
            var prior=save.GameVars[key];
            save.GameVars[key]=JsonConvert.SerializeObject(order);
            try{NativeAdventureSave.Write(save);}catch{save.GameVars[key]=prior;throw;}
            transport?.ProjectionsChanged();
            return true;
        }
        catch(Exception error){reason=error.GetBaseException().Message;return false;}
    }
}

internal sealed partial class NativeModes
{
    private const string LoadoutApplied="Aura.Core.Opening.Equipment";
    private void ApplyLoadout(RoleTable? role)
    {
        if(role==null||role.SpecialVarMap.ContainsKey(LoadoutApplied)||role.SpecialVarMap.ContainsKey(OrdinaryDeck)||
            role.SpecialVarMap.ContainsKey(OrdinaryRelics)||!IsRemote&&!ConfirmedWorld||
            role.SpecialVarMap.TryGetValue("Aura.Core.StartReused",out var reused)&&reused=="1")
        {World.Loadout.Discard();return;}
        var selected=World.TakeLoadout(role);
        if(selected==null)return;
        var table=OrdinaryStartCatalog.Read(false);
        IReadOnlyList<string>? Resolve(StartSlot slot,IReadOnlyList<string>? requested)
        {
            if(requested==null||requested.Count>150)return null;
            var known=table[slot].Select(row=>row.Id).ToHashSet(StringComparer.Ordinal);
            var result=OpeningEquipment.Resolve(requested,slot==StartSlot.Relics,known.Contains);
            return result.Fallback?null:result.Items;
        }
        var cards=Resolve(StartSlot.Deck,selected.Deck)?.Select(id=>new DataConfig(id,DataType.Card)).ToArray();
        var relics=Resolve(StartSlot.Relics,selected.Relics);
        if(cards==null&&relics==null)return;
        string stamp=AtomicFileStore.Key(World.CurrentSave+"/opening/"+role.Id);
        // Late joins reach NormalGame before the host installs inventory observers.
        role.Listen();
        role.SpecialVarMap[LoadoutApplied]=stamp;
        if(cards!=null)
        {
            role.cardList.Clear();
            foreach(var card in cards)role.cardList.Add(card);
        }
        if(relics!=null)
        {
            SetPersonalRelics(role,stamp,relics);
            foreach(var item in role.relicList.Concat(role.WithoutArmedRelicList))
                if(item.Vars.TryGetValue(PendingGrant,out var grant)&&grant==stamp)item.Vars.Remove(PendingGrant);
        }
        if(NetworkServer.active)GameSaveManager.UpdateRoles(role);
        if(NetworkClient.active&&NetworkClient.isConnected&&PlayerManager.Instance!=null)PlayerManager.Instance.CmdSyncRoleTable(role);
    }

    // The host owns both question marks, their private provisional selection and lobby masks.
    // Only explicit changes create a new host-draw token. ShowCareer also calls ShowDetail
    // while it populates the list, including a default companion selection.
    private bool buildingChoices;
    private void ObserveSelection(ModHookContext call)
    {
        if(buildingChoices||call.Arguments.Length<2||call.Arguments[0] is not ShowCareer choice||
            call.Arguments.Length>2&&call.Arguments[2] is false||World.randomOption is not {} option||
            World.ConfigurationLobby is not {} room||!option.Enabled(room)||RoleTable.Instance?.IsStarted==true)return;
        var plan=World.Plan(World.HostAccess,room);
        if(!plan.IsSuccess||!World.OrdinaryMode(plan.Value))return;
        int slot=(call.Arguments[1] as string) switch{"职业选择"=>0,"战备"=>1,_=>-1};
        if(slot<0||option.Selected(slot)==choice.IsRandom)return;
        option.Set(slot,choice.IsRandom);
        RecheckOwnReady("备战选择已修改。");
    }
}
