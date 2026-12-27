using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.State;
using Aura.Core.Registration;
using Aura.Core.Inventory;
using Aura.Core.Rewards;
using Aura.Core.Shop;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Combat.Cards;
using Aura.Core.Combat.Effects;
using Aura.Core.Simulation;
using Aura.Core.Adventure.Events;
using Aura.Core.Adventure.Map;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.SharedInventory;
using Aura.Core.Companions;
using Aura.Core.Companions.Collection;
using Aura.Core.Api.Adventure.Events;
using Aura.Core.Api.Adventure.Map;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Rewards;
using Aura.Core.Api.Shop;
using Aura.Core.Networking.Commands;
using Aura.Core.Hosting.Bootstrap;
using Aura.Core.Networking.Consistency;
using Aura.Core.Content.Catalog;
using Aura.Core.Settings;
using Aura.Core.Presentation;
using Aura.Core.State.Files;
using Aura.Core.State.Random;
using Aura.Core.State.Tables;
using Aura.Core.State.Transactions;

namespace Aura.Core.Hosting.Modules
{
    internal sealed class RoundServices
    {
        internal readonly Aura.Core.Framework.Capabilities.CapabilityRegistry BusinessCapabilities = new();
        internal readonly RuntimeDiagnostics Diagnostics;
        internal readonly ScopeCatalog Scopes;
        internal readonly RegistrationRegistry Registrations;
        internal readonly OperationCoordinator Operations;
        internal readonly SystemFileStore Files;
        internal readonly TableStore Tables;
        internal readonly RandomStreams Random;
        internal readonly ContentCatalog Content;
        internal readonly Workshop.WorkshopService Workshop;
        internal readonly InventoryService Inventory;
        internal readonly RewardService Rewards;
        internal readonly ShopService Shops;
        internal readonly PersonalMarketService Markets;
        internal readonly Aura.Core.Rewards.CheckedCardRewardService CheckedPrizes;
        internal readonly FamiliarSelectionService Familiars;
        internal readonly Combat.Careers.CareerRuleService Careers;
        internal readonly CombatCardService Cards;
        internal readonly Combat.Tactics.TacticalService Tactics;
        internal readonly CombatEffectsService Effects;
        internal readonly SimulationService Simulation;
        internal readonly Records.AdventureRecordService Records;
        internal readonly Replay.ReplayService Replay;
        internal readonly AdventureEventService Events;
        internal readonly AdventureMapService Map;
        internal readonly AdventureModeService Modes;
        internal readonly SharedInventoryService SharedInventory;
        internal readonly Adventure.Wallets.CardWalletService CardWallets;
        internal readonly CompanionProjectionService Projections;
        internal readonly CompanionCollectionService Collections;
        internal readonly CompanionCaptureService Captures;
        internal readonly NetworkActionService NetworkActions;
        internal readonly ConsistencyService Consistency;
        internal readonly SettingsService Settings;
        internal readonly Presentation.Media.MediaService MediaSignals;
        internal readonly ChoiceRouter Choices;
        internal readonly ViewHost Views;
        internal readonly Adventure.Worlds.WorldCatalog Worlds;
        private readonly SessionAccess host;
        private readonly List<SessionAccess> modules = new List<SessionAccess>();
        private readonly IOperationApi hostOperations;
        internal readonly Action<string> Log;

        internal RoundServices(string runtime, int generation, string dataRoot, Action<string> log, bool profileReady = true, RuntimeDiagnostics? diagnostics = null)
        {
            Diagnostics=diagnostics ?? new RuntimeDiagnostics(dataRoot,runtime,generation,log);
            Log=log=Diagnostics.Write;
            Scopes = new ScopeCatalog(runtime, generation, log) { ProfileReady = profileReady };
            host = new SessionAccess(Scopes, "Core", "Hosting", log);
            Scopes.Changed += Diagnostics.ScopeChanged;
            Operations = new OperationCoordinator(dataRoot, log);
            hostOperations = Operations.Bind(host);
            Files = new SystemFileStore(dataRoot, Operations,log);
            NetworkActions=new NetworkActionService(Scopes,Operations,log);
            var points = new RegistrationPoint[] { CoreLifecyclePoints.BeforeBattleOpen, CoreLifecyclePoints.AfterOpen,
                CoreLifecyclePoints.AfterClose, ShopPoints.BeforeShelf, ShopPoints.BeforeTrade, ShopPoints.AfterTrade, PersonalDicePoints.Adjust,
                CombatEffectPoints.DamageInput, CombatEffectPoints.DamageApplication, CombatEffectPoints.DamageSettled,
                CombatEffectPoints.HealSettled, CombatEffectPoints.BuffSettled, CombatEffectPoints.ActionSettled, CombatEffectPoints.UnitRetired };
            Registrations = new RegistrationRegistry(Scopes.Contains, log, points.Concat(BattleRewardPoints.All).Concat(CombatCardPoints.All)
                .Concat(AdventureModePoints.All).Concat(new RegistrationPoint[]{AdventureEventPoints.BeforeOptions,AdventureEventPoints.AfterChoice,
                    AdventureMapPoints.BeforeNodes,AdventureMapPoints.AfterAdvance}).ToArray());
            Rewards = new RewardService(Scopes, Registrations, Operations, host, log, dataRoot);
            Tables = new TableStore(Operations, log);
            Random = new RandomStreams(Operations, log);
            Cards = new CombatCardService(Scopes, Registrations, Operations, host, dataRoot, log);
            Cards.AttachNetwork(NetworkActions);
            CardWallets=new Adventure.Wallets.CardWalletService(Scopes,Cards,NetworkActions,Operations,dataRoot,log);
            Familiars=new FamiliarSelectionService(Scopes,NetworkActions,Operations,log);
            Careers=new Combat.Careers.CareerRuleService(Scopes,Cards,NetworkActions,Operations,log){DiceRegistrations=Registrations};
            Effects = new CombatEffectsService(Scopes, Operations, Registrations, Random, log);
            Simulation = new SimulationService(Scopes);
            Simulation.SetSampleRoot(dataRoot);
            var combatFacts=Effects.Bind(host);
            Projections=new CompanionProjectionService(Scopes,Operations,combatFacts.GetCombatSnapshot);
            Collections=new CompanionCollectionService(Scopes,Files,Operations,log);
            Projections.Configure(Collections,Cards,NetworkActions,host,log);
            Careers.DrawPlayerSeats=Projections.DrawPlayerSeats;
            Careers.SeatStack=Projections.CaptureSeatStack;
            Projections.CompoundElementBridge=Careers;
            Effects.RecordOutcome+=Projections.CaptureSetHit;
            Collections.PrepareRoster=Projections.PrepareInitialRoster;
            Familiars.ConfigureBattle(Cards,Effects,Projections,Careers);
            Familiars.ConfigureTraining(Files,Operations,Projections,dataRoot);
            Familiars.ConfigureVictoryWallet(CardWallets);
            Captures=new CompanionCaptureService(Scopes,Operations,NetworkActions,Collections,combatFacts,Cards.Bind(host),dataRoot,log);
            Cards.TargetedEffectResolved+=Captures.ObservePlayedCard;
            Cards.CaptureTargetPolicies=Captures.FreezePaidPolicies;
            Projections.RequiresCaptureOwner=Captures.RequiresCaptureOwner;
            Projections.SeatWalletTerms=CardWallets.SeatTerms;
            Cards.IdentifyTargetGeneration=(battle,card,target)=>Projections.IdentifyTargetGeneration(battle,card,target)??Captures.IdentifyTarget(battle,card,target);
            Events = new AdventureEventService(Scopes, Registrations, Operations, NetworkActions, dataRoot, log);
            Map = new AdventureMapService(Scopes, Registrations, Operations, host, NetworkActions, log);
            Modes = new AdventureModeService(Scopes, Registrations, Operations, host, dataRoot, log);
            Familiars.ConfirmedModeChoice=player=>
            {
                var value=Modes.Bind(host).GetStartResult(Modes.ActiveScope,new OwnerRef(OwnerKind.Player,player));
                return value.IsSuccess?value.Value.Familiar:null;
            };
            Modes.AttachNetwork(NetworkActions);
            Modes.AttachEncounterCards(Cards);
            SharedInventory = new SharedInventoryService(Scopes, Operations, NetworkActions, dataRoot, log);
            Inventory = new InventoryService(dataRoot, Operations, log){MapRestriction=Modes.VaultRestriction};
            Content = new ContentCatalog(dataRoot,log);
            Modes.OpeningSource=Content.OpeningSource;
            Modes.OpeningProvider=Content.OpeningProvider;
            Familiars.OriginalRoleAwards=Modes;
            Careers.OriginalBenefitSource=Content.OpeningSource;
            Careers.RoundStatusPublication=id=>Content.OpeningSource(DataType.Buff,id);
            Careers.ConvertedOpponent=Projections.ConvertedToPlayerSide;
            Tactics=new Combat.Tactics.TacticalService(dataRoot,Scopes,Simulation,Content.TacticalAgent);
            Tactics.Knowledge.Holds=Collections.Holds;
            Collections.Withdrawn=Tactics.Knowledge.WithdrawProjection;
            Tactics.CurrentRound=scope=>Cards.Source is Combat.Cards.NativeCombatCards native&&scope.Equals(Cards.Current)
                ?Math.Max(native.NativeTurnNumber,Careers.VisibleRound(scope)):Careers.VisibleRound(scope);
            Tactics.CardIdentity=Cards.GetBattleCardId;
            Tactics.Solo=()=>!NetworkActions.CurrentMembership.Connected||
                NetworkActions.CurrentMembership.IsHost&&NetworkActions.CurrentMembership.Members.Count==1;
            Tactics.SubmitCard=Cards.SubmitAdvisedCard;
            Tactics.EndTurn=Cards.AdvisedTurnEnd;
            Tactics.SelectionFacts=Cards.SelectionFacts;
            Cards.NativeChoice=Tactics.NativeHandPick;
            Tactics.EnsurePickers=Cards.EnsurePickers;
            Cards.OfferReceived=Tactics.ObserveDeck;
            Cards.PlayProgress+=Tactics.ObservePlay;
            Cards.NativeHandEntered+=Tactics.ObserveDraw;
            Effects.RecordOutcome+=Tactics.ObserveOutcome;
            Tactics.Locate=id=>Aura.Core.Presentation.CardPointer.Show(id,Cards.GetBattleCardId);
            Tactics.ContentSource=Content.TacticalSource;
            Tactics.Knowledge.Files=Content.TacticalFiles;
            Tactics.Knowledge.ReadPackage=Content.ResourceStore.ReadPackageOriginal;
            Tactics.SourceProvider=Content.TacticalProvider;
            Projections.Strategies.Tactics=Tactics;
            Projections.Forecasts=Simulation.Forecasts;
            NetworkActions.Ticked+=Tactics.Tick;
            Projections.CarryPublishedSource=Content.OpeningSource;
            Projections.EquipmentResources=Content.BindResources;
            Records = new Records.AdventureRecordService(Scopes,host,Effects,Cards,Projections,Simulation,NetworkActions,Random,Content.ResourceStore.EffectiveManifest,dataRoot,()=>Content.ResourceRevision.Value,log);
            Replay = new Replay.ReplayService(Records,NetworkActions,dataRoot,log){Encoder=Content.ReplayEncoder};
            Consistency = new ConsistencyService(dataRoot, Content.BindResources(host), Scopes.Root, log);
            NetworkActions.Ticked += Consistency.Tick;
            Consistency.InstallVerifiedPackage=VerifiedPackageUpdate.Apply;
            Consistency.AcquirePackage=RoomWorkshopDownload.Acquire;
            NetworkActions.MembershipChanged += membership =>
            {
                Diagnostics.SetRole(!membership.Connected ? "Solo" : membership.IsHost ? "Host" : "Client");
                if (membership.Connected)
                    Consistency.SetRoom(membership.RoomId, membership.Generation, membership.HostMember, membership.LocalMember, membership.Members);
                else Consistency.LeaveRoom();
            };
            NetworkActions.ConsistencyReceived += message => Consistency.Receive(message.PlayerId, message.Payload);
            Consistency.Send += (member, packet) =>
            {
                var sent = NetworkActions.SendConsistency(member, packet);
                if (!sent.IsSuccess)
                {
                    Consistency.NotifySendFailure(member,sent.Error.Message);
                    Diag.For(log, "consistency.send-rejected")?.Write(("member", member), ("reason", sent.Error.Message));
                }
            };
            Content.ResourcesChanged += Consistency.RefreshLocal;
            Consistency.ProjectedResourcesChanged += list => Content.SetRoomResources(list, Consistency.SelectedRoots);
            Workshop = new Workshop.WorkshopService(dataRoot, Scopes, Content, Files, Operations, Simulation, log);
            Settings = new SettingsService(Scopes,Operations,Files,log,()=>Content.ResourceRevision.Value,Content.GetPublishedResource,Content.GetNativeResourceKind);
            using var configBatch=Settings.BatchConfiguration();
            Settings.AttachNetwork(NetworkActions);
            Projections.RosterSettings=Settings.Bind;
            Diagnostics.ConfigurePreferences(host, Settings.Bind(host));
            MediaSignals=new Presentation.Media.MediaService(Scopes,Content,Settings,NetworkActions,Cards,Effects,Careers,Events,Operations,log);
            MediaSignals.TacticalSignalObserved=Tactics.ObserveSignal;
            Captures.HasOriginalFrames=MediaSignals.HasOriginalFrames;
            Modes.RouteMedia=MediaSignals;
            Projections.NeedsVisualBodies=()=>MediaSignals.HasOrbitRules;
            Projections.LeaseIntentIcon=Content.MediaResources.TableSprite;
            Cards.VisualBodyStamp=Projections.OriginalVisualBodyStamp;
            Inventory.CompletedMeal+=MediaSignals.OriginalMeal;
            Records.ConfigurePersonalRecords(Settings.Bind(host));
            Workshop.AttachEmoji(NetworkActions, Settings.Bind(host));
            Content.ResourcesChanged += Settings.ResourcesChanged;
            Choices = new ChoiceRouter(Scopes,log){Cards=Cards,HandSuggestion=Tactics.HandSuggestion};
            MediaSignals.DrawerChoices=Choices.Bind(host);
            Records.BindPresentation(MediaSignals,Choices);
            Records.BindInteractions(Careers,Choices);
            Records.RecordContent=Content;
            Careers.ConfigureBoard(Choices,Random,Operations,Effects);
            Careers.ConfigureDividends(Effects,Projections,CardWallets);
            Shops = new ShopService(Scopes, Operations, Registrations, Choices, dataRoot, log){ChoiceRestriction=Modes.RoleSettlementRestriction};
            Records.BindJourneySettlements(Shops,Rewards);
            Views = new ViewHost(Scopes,log);
            Worlds = new Adventure.Worlds.WorldCatalog(dataRoot,NetworkActions,Content.ReadWorldAsset);
            Rewards.ChoiceChanged=()=>
            {
                Views.RefreshSurface(Aura.Core.Api.Presentation.ViewSurface.RewardChoice);
                Views.RefreshSurface(Aura.Core.Api.Presentation.ViewSurface.BattleRewards);
            };
            Shops.Journal.Changed=()=>Views.RefreshSurface(Aura.Core.Api.Presentation.ViewSurface.Shop);
            SharedInventory.StockChanged=()=>Views.RefreshSurface(Aura.Core.Api.Presentation.ViewSurface.Rest);
            Views.Gui.ToolboxMode=Modes.InWorldSimulation;
            Views.Navigation = new Aura.Core.GUI.GuiNavigation(Views,Scopes,host,Choices.Bind(host));
            CheckedPrizes=new Aura.Core.Rewards.CheckedCardRewardService(Scopes,Cards,NetworkActions,Operations,dataRoot,()=>Modes.CurrentSave,Content.OpeningSource,log);
            Familiars.ConfigureVictoryPrizes(CheckedPrizes);
            Familiars.ConfigureTrainingView(Views.Bind(host));
            Markets = new PersonalMarketService(Scopes,NetworkActions,host,Views.Bind(host),Choices.Bind(host),()=>Modes.CurrentSave,Content.OpeningSource,Operations,log,dataRoot);
            Modes.AttachOpeningPanel(Views.Bind(host),Choices.Bind(host),dataRoot);
            var claims=new Aura.Core.Adventure.MapClaims(Scopes,host,Views.Bind(host),Shops,SharedInventory,NetworkActions.Bind(host),Modes.RoleSettlementRestriction);
            NetworkActions.Ticked+=claims.Tick;
            host.OnClose(()=>{NetworkActions.Ticked-=claims.Tick;claims.Dispose();});
            var roomPanel=new RoomConsistencyPanel(Views.Bind(host),Consistency.Bind(host),host,Consistency,Settings.Bind(host),()=>Content.NativeGame);
            NetworkActions.Ticked+=roomPanel.Tick;
            NetworkActions.Ticked+=Diagnostics.Flush;
            Scopes.Released += scope =>
            {
                Tables.CloseScope(scope);
                Random.CloseScope(scope);
                Registrations.CloseScope(scope);
                Content.CloseScope(scope);
                Inventory.CloseScope(scope);
                Cards.CloseScope(scope);
                Modes.CloseScope(scope);
                Rewards.CloseScope(scope);
            };
            Scopes.Changed += PublishLifecycle;
        }

        internal ModuleSession Bind(string provider, string module)
        {
            var access = new SessionAccess(Scopes, provider, module, Log);
            modules.Add(access);
            access.OnClose(() => modules.Remove(access));
            return new ModuleSession(this, access);
        }

        internal void RecoverProfile()
        {
            Diagnostics.ReleasePreviousPlayer();
            Operations.RecoverAuthorized(host);
            NetworkActions.RecoverAuthorized();
            foreach (var module in modules.ToArray()) Operations.RecoverAuthorized(module);
            Settings.RefreshProfile();
            Diagnostics.ObservePreferences();
            Collections.RecoverProfile();
            Workshop.RecoverProfile();
            RecoverMediaPreferences();
        }

        internal void RecoverMediaPreferences() =>
            MediaSignals.RecoverPreferences(ProviderRoles.Tools,ProviderRoles.ThemePackage);

        // A provider can annotate the Core descriptor. The host still owns the actual battle and its level.
        internal string[] BattleTags(ScopeRef adventure, string level)
        {
            var start = hostOperations.BeginOperation(new OperationRequest(adventure, Guid.NewGuid().ToString("N"), Scopes.LocalPlayer, "Hosting.BeforeBattleOpen"));
            if (!start.IsSuccess || !start.Value.IsNew) return Array.Empty<string>();
            var tx = start.Value.Transaction!;
            var frame = Registrations.Capture(adventure, tx.Operation, new Revision(adventure.Generation), "Fight_Start.Init");
            var changes = frame.Transform(CoreLifecyclePoints.BeforeBattleOpen, () => new BattleOpening(level, adventure));
            if (!changes.IsSuccess || changes.Value.Any(c => string.IsNullOrWhiteSpace(c.Tag)))
            {
                hostOperations.Cancel(tx, CancelReason.PrerequisiteLost);
                Diag.For(Log, "scope.annotation-rejected")?.Write(("reason", (changes.IsSuccess ? "InvalidTag" : changes.Error.Message)));
                return Array.Empty<string>();
            }
            var receipt = hostOperations.Commit(tx);
            return receipt.IsSuccess && receipt.Value.Status == OperationStatus.Committed
                ? changes.Value.Select(c => c.Tag).Distinct(StringComparer.Ordinal).ToArray() : Array.Empty<string>();
        }

        private void PublishLifecycle(ScopeChange fact)
        {
            if (fact.Scope.Kind == ScopeKind.Runtime || !Scopes.ProfileReady) return;
            ScopeRef target = fact.Kind == ScopeChangeKind.Opened ? fact.Scope : fact.Parent ?? Scopes.Root;
            var point = fact.Kind == ScopeChangeKind.Opened ? CoreLifecyclePoints.AfterOpen : CoreLifecyclePoints.AfterClose;
            if (!Registrations.HasHook(target, point)) return;
            var start = hostOperations.BeginOperation(new OperationRequest(target, point.Id + "/" + fact.Scope.InstanceId, Scopes.LocalPlayer, point.Id));
            if (!start.IsSuccess) { Diag.For(Log, "scope.fact-rejected")?.Write(("reason", start.Error.Message)); return; }
            if (!start.Value.IsNew) return;
            var frame = Registrations.Capture(target, start.Value.Operation, new Revision(fact.Scope.Generation), fact.Source);
            var receipt = hostOperations.Commit(start.Value.Transaction!);
            if (!receipt.IsSuccess || receipt.Value.Status != OperationStatus.Committed) return;
            var result = frame.Append(point, () => fact, receipt.Value, Operations.RunChild);
            if (!result.IsSuccess) Diag.For(Log, "scope.append-rejected")?.Write(("operation", start.Value.Operation), ("reason", result.Error.Message));
        }

        internal void AttachCombat()
        {
            Diagnostics.AttachNativeLogs();
            Cards.AttachNative();
            Workshop.AttachNativeEmoji();
            Workshop.AttachBlueprints(Scopes,Cards,Careers,NetworkActions,Choices,Projections);
            Careers.Attach();Familiars.Attach();
            CardWallets.AttachNative();
            CheckedPrizes.AttachNative();
            Effects.AttachNative();
            Simulation.AttachNative(new NativeSimulationSource(Cards, Cards.GetBattleCardId, scope => Registrations.HasHook(scope,
                CombatEffectPoints.DamageInput, CombatEffectPoints.DamageApplication, CombatEffectPoints.DamageSettled,
                CombatEffectPoints.HealSettled, CombatEffectPoints.BuffSettled, CombatEffectPoints.ActionSettled, CombatEffectPoints.UnitRetired,
                CombatCardPoints.PlayInput, CombatCardPoints.Played, CombatCardPoints.EffectStarted, CombatCardPoints.EffectResolved),Careers.CanUseBaseWorkshopPrices));
        }

        internal void Close()
        {
            Scopes.Changed -= PublishLifecycle;
            Content.ResourcesChanged -= Settings.ResourcesChanged;
            Content.ResourcesChanged -= Consistency.RefreshLocal;
            Inventory.CompletedMeal-=MediaSignals.OriginalMeal;MediaSignals.Close();
            Consistency.LeaveRoom();
            Replay.Dispose();
            Records.Close();
            Events.Close();
            Effects.RecordOutcome-=Projections.CaptureSetHit;
            Projections.Close();
            Cards.TargetedEffectResolved-=Captures.ObservePlayedCard;
            Cards.CaptureTargetPolicies=null;
            Cards.IdentifyTargetGeneration=null;
            Captures.Close();
            Collections.Close();
            Map.Close();
            Modes.Close();
            SharedInventory.StockChanged=null;Shops.Journal.Changed=null;
            SharedInventory.Close();
            CardWallets.Close();
            CheckedPrizes.Dispose();
            NetworkActions.Ticked-=Tactics.Tick;
            Cards.PlayProgress-=Tactics.ObservePlay;
            Cards.NativeHandEntered-=Tactics.ObserveDraw;
            Effects.RecordOutcome-=Tactics.ObserveOutcome;
            Tactics.Dispose();
            Simulation.Close();
            Effects.Close();
            Cards.Close();
            Familiars.Dispose();Careers.Close();
            Inventory.Close();
            Markets.Dispose();
            Shops.Close();
            Rewards.ChoiceChanged=null;
            Rewards.Close();
            NetworkActions.Ticked-=Diagnostics.Flush;
            NetworkActions.Close();
            Settings.Close();
            Choices.Close();
            Views.Close();
            Workshop.Close();
            Content.Close();
            host.Close();
            Scopes.Close(Scopes.Root);
            Scopes.Changed -= Diagnostics.ScopeChanged;
            Diag.For(Log,"runtime.deactivated")?.Write();
            Diagnostics.Close();
        }
    }
}
