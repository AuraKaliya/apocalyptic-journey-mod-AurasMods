#nullable enable
using System;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class AdventureModeService
    {
        internal sealed class ModeLifetime
        {
            internal readonly long Epoch;
            internal readonly ScopeRef? Lobby,Adventure;
            internal ModeLifetime(long epoch,ScopeRef? lobby,ScopeRef? adventure){Epoch=epoch;Lobby=lobby;Adventure=adventure;}
        }
        private long modeEpoch;
        private ScopeRef? leavingLobby,leavingAdventure,replicaLobby,replicaAdventure;
        private string replicaRoom="";
        private ScopeRef? LiveScope(ScopeKind kind)
        {var live=scopes.OfKind(kind);return live.Count==1?live[0]:(ScopeRef?)null;}
        private bool Leaving => (leavingLobby.HasValue&&scopes.IsLive(leavingLobby.Value))||(leavingAdventure.HasValue&&scopes.IsLive(leavingAdventure.Value));
        internal bool IsRemote=>native?.IsRemote==true||transport?.CurrentMembership.Connected==true&&!transport.CurrentMembership.IsHost;
        internal ModeLifetime? CaptureLifetime()
        {
            var lobby=LiveScope(ScopeKind.Lobby);var adventure=LiveScope(ScopeKind.Adventure);
            return Leaving||!lobby.HasValue&&!adventure.HasValue?null:new ModeLifetime(modeEpoch,lobby,adventure);
        }
        internal bool Owns(ModeLifetime life)=>life.Epoch==modeEpoch&&!Leaving&&
            (!life.Lobby.HasValue||scopes.IsLive(life.Lobby.Value))&&(!life.Adventure.HasValue||scopes.IsLive(life.Adventure.Value));
        private bool HasRemoteMode=>!Leaving&&transport?.CurrentMembership.Connected==true&&replicaRoom==transport.CurrentMembership.RoomId&&
            !string.IsNullOrEmpty(replicaIdentity.Mode)&&((replicaLobby.HasValue&&scopes.IsLive(replicaLobby.Value))||
            (replicaAdventure.HasValue&&scopes.IsLive(replicaAdventure.Value)));
        private void ClearReplica(){EndPanelWait();ClearOrdinaryRoom();replicaIdentity=default;replicaSave="";replicaRoom="";replicaLobby=null;replicaAdventure=null;}
        internal void LeavingRoom()
        {
            leavingLobby=LiveScope(ScopeKind.Lobby);leavingAdventure=LiveScope(ScopeKind.Adventure);
            InvalidateMode();
        }
        private void InvalidateMode(){modeEpoch++;ClearOpening();ClearReplica();native?.ReleaseSelection();}
        private void ReleaseModeScope(ScopeRef closed)
        {
            if(closed.Kind==ScopeKind.Adventure){leavingAdventure=closed;leavingLobby=LiveScope(ScopeKind.Lobby);}
            else if(closed.Kind!=ScopeKind.Lobby)return;
            InvalidateMode();
        }
        internal void NewSelection(){leavingLobby=null;leavingAdventure=null;}
        private void ObserveModeScope(ScopeChange change)
        {
            if(change.Kind==ScopeChangeKind.Opened&&change.Scope.Kind==ScopeKind.Battle)native?.BindEncounterBattle(change.Scope);
            if(change.Kind!=ScopeChangeKind.Opened||change.Scope.Kind!=ScopeKind.Adventure)return;
            if(!Leaving)native?.ScopeOpened();
        }
        private bool BindRemote(ScopeRef scope,NativeModes.SaveIdentityResult identity,string save)
        {
            var membership=transport?.CurrentMembership;
            if(membership==null||!membership.Connected||membership.IsHost||!scopes.IsLive(scope)||
                scope.Kind!=ScopeKind.Lobby&&scope.Kind!=ScopeKind.Adventure||string.IsNullOrWhiteSpace(identity.Mode)||string.IsNullOrWhiteSpace(save))return false;
            if(Leaving)
            {
                if(scope.Kind!=ScopeKind.Adventure||leavingAdventure.Equals(scope)||!leavingAdventure.HasValue||scopes.IsLive(leavingAdventure.Value))return false;
                NewSelection();
            }
            if(!replicaIdentity.Equals(identity)||replicaSave!=save||replicaRoom!=membership.RoomId)
            {EndPanelWait();modeEpoch++;native?.ReleaseDispatcher();replicaLobby=null;replicaAdventure=null;}
            replicaIdentity=identity;replicaSave=save;replicaRoom=membership.RoomId;
            if(scope.Kind==ScopeKind.Lobby)replicaLobby=scope;else replicaAdventure=scope;
            return true;
        }
    }
}
