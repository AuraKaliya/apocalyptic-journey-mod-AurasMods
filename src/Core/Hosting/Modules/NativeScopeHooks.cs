using System;
using System.Runtime.CompilerServices;
using System.Linq;
using System.Collections.Generic;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Data.Save;
using Mirror;
using Witch.Core;

namespace Aura.Core.Hosting.Modules
{
    /// <summary>The game's hook registry de-duplicates static callbacks and clears them on a native reload.</summary>
    internal sealed partial class NativeScopeHooks
    {
        private static NativeScopeHooks? current;
        private readonly RoundServices world;
        private ScopeRef? lobby;
        private ScopeRef? adventure;
        private ScopeRef? battle;
        private string? adventureSave;
        private string? adventureCreated;
        private string? level;
        private FightManager? manager;
        private readonly BattleEndTracker endings = new BattleEndTracker();
        private bool previousHost;


        private NativeScopeHooks(RoundServices world) => this.world = world;

        internal static NativeScopeHooks Prepare(RoundServices world)
        {
            var hooks = new NativeScopeHooks(world);
            world.Scopes.Authority = () => !NetworkClient.active || NetworkServer.active;
            world.Scopes.RecoveryAuthority = () => NetworkServer.active;
            world.Scopes.HasTeam = () => NetworkClient.active && PlayerManager.Instance != null;
            world.Scopes.ProfileReady = false;
            hooks.RefreshProfile();
            return hooks;
        }

        internal void Attach()
        {
            current = this;
            world.NetworkActions.Ticked+=ReconcileDeferred;
            UnityEngine.Application.quitting+=world.Replay.Dispose;
            ModHookRegistry.AddAfter("GameRuntimeData.Init", Profile);
            ModHookRegistry.AddAfter("MainMenuUI.Awake", Profile);
            ModHookRegistry.AddAfter("PlayerManager.OnStartClient", Lobby);
            ModHookRegistry.AddBefore("RoleTable.Listen", RestoreInventory);
            ModHookRegistry.AddBefore("GameServer.ReceiveRoleTable", RestoreSubmittedInventory);
            ModHookRegistry.AddAfter("RoleTable.Listen", Adventure);
            ModHookRegistry.AddAfter("Fight_Start.Init", Battle);
            ModHookRegistry.AddBefore("Fight_Win.Init", RememberEnding);
            ModHookRegistry.AddBefore("Fight_Escape.Init", RememberEnding);
            ModHookRegistry.AddAfter("Fight_Win.ResetStates", Terminal);
            ModHookRegistry.AddAfter("Fight_Escape.ResetStates", Terminal);
            ModHookRegistry.AddAfter("Fight_Loss.Init", Loss);
            ModHookRegistry.AddAfter("FightManager.UserCode_ClearFightui", Clear);
            ModHookRegistry.AddBefore("FightManager.OnDisable", Clear);
            ModHookRegistry.AddAfter("GameApp.StartHouse", House);
            ModHookRegistry.AddBefore("LobbyManager.OnClientDisconnect", Disconnect);
            ModHookRegistry.AddBefore("LobbyManager.OnApplicationQuit", Disconnect);
            Dispatch(h => h.RefreshProfile());
            if (NetworkClient.active && PlayerManager.Instance != null) Dispatch(h => h.OpenLobby());
            if (RoleTable.Instance != null) Dispatch(h => {h.OpenAdventure(false);h.ReconcileOrWait(RoleTable.Instance);});
            var fight = FightManager.Instance;
            if (fight != null && (fight.fightType == FightType.Start || fight.fightType == FightType.Player ||
                fight.fightType == FightType.OtherTurn || fight.fightType == FightType.Partner || fight.fightType == FightType.Enemy))
                Dispatch(h => h.OpenBattle(false));
        }

        internal void Detach()
        {
            world.NetworkActions.Ticked-=ReconcileDeferred;
            UnityEngine.Application.quitting-=world.Replay.Dispose;
            deferred.Clear();
            if (ReferenceEquals(current, this)) current = null;
        }

        private static void Dispatch(Action<NativeScopeHooks> callback)
        {
            var hooks = current;
            if (hooks == null) return;
            try { callback(hooks); }
            catch (Exception ex) { Diag.For(hooks.world.Log, "scope.host-failed")?.Write(("reason", ex.GetBaseException())); }
        }

        private void RefreshProfile()
        {
            string? id = GameRuntimeData.Instance?.PlayerId;
            if (string.IsNullOrWhiteSpace(id)) return;
            var owner = new OwnerRef(OwnerKind.Player, id);
            bool newProfile = !world.Scopes.ProfileReady || !owner.Equals(world.Scopes.LocalPlayer);
            if (world.Scopes.ProfileReady && newProfile)
            {
                CloseConnection();
                world.Scopes.CloseOwner(world.Scopes.LocalPlayer);
            }
            world.Scopes.LocalPlayer = owner;
            world.Scopes.ProfileReady = true;
            bool host = NetworkServer.active;
            if (newProfile || host != previousHost) world.RecoverProfile();
            world.Projections.RefreshInitialRosters();
            previousHost = host;
        }

        internal static bool AwaitingSteamIdentity(bool steam,string? loaded,string? account)=>steam&&loaded!=account;
        private static void Profile(ModHookContext context)
        {
            // Steam replaces the ID loaded by Init before showing the menu. Do not grant an initial
            // roster or recover transactions for the temporary ID in that interval.
            if(context.Target is GameRuntimeData&&AwaitingSteamIdentity(GameApp.STEAMBUILD,
                GameRuntimeData.Instance?.PlayerId,GameConfigManager.Instance?.PlayerId))return;
            Dispatch(h=>h.RefreshProfile());
        }
        private static void Lobby(ModHookContext context) => Dispatch(h =>
        {
            if (ReferenceEquals(context.Target, PlayerManager.Instance) && NetworkClient.active) h.OpenLobby();
        });
        private void OpenLobby()
        {
            RefreshProfile();
            lobby ??= world.Scopes.Open(ScopeKind.Lobby, world.Scopes.Root, OwnerRef.System,
                "connection", "PlayerManager.OnStartClient");
        }

        private readonly HashSet<RoleTable> deferred=new();
        private void ReconcileOrWait(RoleTable role)
        {
            if(NativeModes.InventoryHeld(role.Id)){deferred.Add(role);return;}
            world.Content.AdventureContent.Reconcile(role);
            deferred.Remove(role);
        }
        private void ReconcileDeferred()
        {
            if(deferred.Count==0||current!=this)return;
            Dispatch(h=>{
                foreach(var role in h.deferred.ToArray())
                {
                    bool held=ReferenceEquals(role,RoleTable.Instance)||
                        NetworkServer.active&&GameServer.Instance?.RoleTables?.TryGetValue(role.Id,out var submitted)==true&&ReferenceEquals(role,submitted);
                    if(!held)h.deferred.Remove(role);
                    else h.ReconcileOrWait(role);
                }
            });
        }
        private static void RestoreInventory(ModHookContext c)=>Dispatch(h=>
        {
            if(c.Target is RoleTable role&&ReferenceEquals(role,RoleTable.Instance))
                h.ReconcileOrWait(role);
        });
        private static void RestoreSubmittedInventory(ModHookContext c)=>Dispatch(h=>
        {
            if(NetworkServer.active&&c.Arguments.Length>0&&c.Arguments[0] is RoleTable role)
                h.ReconcileOrWait(role);
        });
        private static void Adventure(ModHookContext context) => Dispatch(h =>
        {
            if (ReferenceEquals(context.Target, RoleTable.Instance)) h.OpenAdventure();
        });
        private void OpenAdventure(bool atNativeEntry=true)
        {
            RefreshProfile();
            if (RoleTable.Instance == null) return;
            var save = GameSaveManager.GetNowSave();
            if (save == null || string.IsNullOrEmpty(save.Name)) return;
            if (adventure.HasValue && adventureSave == save.Name && adventureCreated == save.CreatedTime) return;
            CloseAdventure();
            adventureSave = save.Name;
            adventureCreated = save.CreatedTime;
            adventure = world.Scopes.Open(ScopeKind.Adventure, world.Scopes.Root, OwnerRef.System,
                "adventure", atNativeEntry?"RoleTable.Listen":"Hosting.AttachAdventure");
            world.Projections.PinAdventureTeams(true);
        }

        private static void Battle(ModHookContext context) => Dispatch(h => h.OpenBattle());
        private void OpenBattle(bool atNativeEntry=true)
        {
            var actual = FightManager.Instance;
            if (actual == null || string.IsNullOrEmpty(actual.level)) return;
            if (!adventure.HasValue) OpenAdventure(false);
            if (!adventure.HasValue) return;
            if (battle.HasValue && ReferenceEquals(manager, actual) && level == actual.level) return;
            CloseBattle();
            using var opening=Diag.Time(world.Log,"battle.open");
            manager = actual;
            if(atNativeEntry)WatchFirstHand();
            level = actual.level;
            var tags = world.BattleTags(adventure.Value, level);
            using(Diag.Time(world.Log,"battle.open.listeners"))
                battle = world.Scopes.Open(ScopeKind.Battle, adventure.Value, OwnerRef.System, level, atNativeEntry?"Fight_Start.Init":"Hosting.AttachBattle", tags);
            Diag.For(world.Log, "scope.battle-level")?.Write(("scope", battle.Value.InstanceId), ("adventure", adventure.Value.InstanceId), ("level", level));
        }

        private static void RememberEnding(ModHookContext context) => Dispatch(h =>
        {
            if (!h.battle.HasValue || context.Target == null) return;
            h.endings.Remember(context.Target, h.battle.Value);
        });
        private static void Terminal(ModHookContext context) => Dispatch(h =>
        {
            if (context.Target != null && h.endings.Completes(context.Target, h.battle)) h.CloseBattle(true);
        });
        private static void Loss(ModHookContext context) => Dispatch(h =>
        {
            var fight = FightManager.Instance;
            if (fight != null && !fight.IsFake && fight.fightType != FightType.Win && fight.fightType != FightType.None)
                h.CloseBattle(true);
        });
        private static void Clear(ModHookContext context) => Dispatch(h =>
        {
            if (ReferenceEquals(context.Target, h.manager)) h.CloseBattle();
        });
        private static void House(ModHookContext context) => Dispatch(h =>
        {
            if (!ReferenceEquals(context.Target,GameApp.Instance))return;
            if(RoleTable.Instance==null)h.CloseAdventure();
            h.RefreshProfile();
        });
        private static void Disconnect(ModHookContext context) => Dispatch(h =>
        {
            if (ReferenceEquals(context.Target, LobbyManager.Instance)) h.CloseConnection();
        });
        private void CloseBattle(bool nativeTerminal=false)
        {
            if (battle.HasValue)
            {
                if(nativeTerminal)world.Scopes.ConfirmNativeBattleEnd(battle.Value);
                world.Scopes.Close(battle.Value);
            }
            battle = null;
            watchingHand=false;
            manager = null;
            level = null;
        }
        private void CloseAdventure()
        {
            CloseBattle();
            if (adventure.HasValue) world.Scopes.Close(adventure.Value);
            adventure = null;
            adventureSave = null;
            adventureCreated = null;
        }
        private void CloseConnection()
        {
            CloseAdventure();
            if (lobby.HasValue) world.Scopes.Close(lobby.Value);
            lobby = null;
        }
    }

    // Win and escape reset after the UI animation. A delayed native object can only close the battle it began ending.
    internal sealed class BattleEndTracker
    {
        private sealed class Ending
        {
            internal readonly ScopeRef Battle;
            internal Ending(ScopeRef battle) => Battle = battle;
        }
        private readonly ConditionalWeakTable<object, Ending> endings = new ConditionalWeakTable<object, Ending>();
        internal void Remember(object nativeState, ScopeRef battle)
        {
            endings.Remove(nativeState);
            endings.Add(nativeState, new Ending(battle));
        }
        internal bool Completes(object nativeState, ScopeRef? currentBattle)
        {
            if (!endings.TryGetValue(nativeState, out var ending)) return false;
            endings.Remove(nativeState);
            return currentBattle.Equals(ending.Battle);
        }
    }
}
