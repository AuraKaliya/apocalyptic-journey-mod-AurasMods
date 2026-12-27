using System;
using Aura.Core.Api.Capabilities;
using Aura.Core.Framework.Capabilities;
using Aura.Core.Api.Diagnostics;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.State;
using Aura.Core.Api.Content;
using Aura.Core.Api.Workshop;
using Aura.Core.Api.Inventory;
using Aura.Core.Api.Rewards;
using Aura.Core.Api.Shop;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Adventure.Events;
using Aura.Core.Api.Adventure.Map;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Adventure.SharedInventory;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Settings;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Networking.Consistency;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Hosting.Modules
{
    internal sealed class ModuleSession : ICoreSession, IModuleLifecycle
    {
        internal const string LifecycleCapability = "Hosting.ModuleLifecycle";
        private static readonly Dictionary<string, Type> Capabilities = new Dictionary<string, Type>(StringComparer.Ordinal)
        {
            [LifecycleCapability] = typeof(IModuleLifecycle),
            ["Framework.BusinessCapabilities"] = typeof(IBusinessCapabilities),
            ["Hosting.Diagnostics"] = typeof(IRuntimeDiagnosticsApi),
            ["Diagnostics.Logging"] = typeof(ILoggingApi),
            ["Diagnostics.ModuleLogger"] = typeof(IModuleLogger),
            ["Diagnostics.LogEventRegistry"] = typeof(ILogEventRegistry),
            ["Diagnostics.Trace"] = typeof(ITraceApi),
            ["Diagnostics.Performance"] = typeof(IPerformanceApi),
            ["Diagnostics.DiagnosticQuery"] = typeof(IDiagnosticQueryApi),
            ["Diagnostics.DiagnosticSettings"] = typeof(IDiagnosticSettingsApi),
            ["Hosting.Scopes"] = typeof(IScopeLifecycle),
            ["Operations.Transactions"] = typeof(IOperationApi),
            ["Registration.BusinessHooks"] = typeof(IRegistrationApi),
            ["Framework.Rules"] = typeof(IRuleApi),
            ["Combat.CardRules"] = typeof(ICardRuleApi),
            ["Combat.CardInstances"] = typeof(ICardInstanceApi),
            ["State.Tables"] = typeof(IStateApi),
            ["State.SystemFiles"] = typeof(ISystemFileApi),
            [SystemFileCapabilities.Management] = typeof(ISystemFileManagementApi),
            ["Content.Catalog"] = typeof(IContentApi),
            ["Content.Resources"] = typeof(IResourceApi),
            ["Workshop.Works"] = typeof(IWorkshopApi),
            ["Adventure.Inventory"] = typeof(IInventoryApi),
            ["Rewards.Battle"] = typeof(IRewardApi),
            ["Adventure.Shop"] = typeof(IShopApi),
            ["Adventure.PersonalMarkets"] = typeof(IPersonalMarketApi),
            ["Content.CareerRules"] = typeof(Aura.Core.Api.Combat.Careers.ICareerRuleApi),
            ["Combat.Difficulties"] = typeof(Aura.Core.Api.Combat.Difficulties.IDifficultyApi),
            ["Combat.HolderRoundStatuses"] = typeof(Aura.Core.Api.Combat.Effects.IHolderRoundStatusApi),
            ["Content.CareerBoard"] = typeof(Aura.Core.Api.Combat.Careers.ICareerBoardApi),
            ["Combat.BattleFields"] = typeof(Aura.Core.Api.Combat.Careers.ICareerWorldApi),
            ["Companions.FamiliarBattle"] = typeof(Aura.Core.Api.Companions.IFamiliarBattleApi),
            ["Companions.FamiliarTraining"] = typeof(Aura.Core.Api.Companions.IFamiliarTrainingApi),
            ["Companions.Familiars"] = typeof(Aura.Core.Api.Companions.IFamiliarSelectionApi),
            ["Combat.CareerReactions"] = typeof(Aura.Core.Api.Combat.Careers.ICareerReactionApi),
            ["Adventure.CareerProgression"] = typeof(Aura.Core.Api.Combat.Careers.ICareerProgressionApi),
            ["Combat.Cards"] = typeof(ICombatCardApi),
            ["Combat.AutoBattle"] = typeof(Aura.Core.Api.Combat.IAutoBattleApi),
            ["Combat.Tactics"] = typeof(Aura.Core.Api.Combat.ITacticalApi),
            ["Combat.TacticalKnowledge"] = typeof(Aura.Core.Api.Combat.ITacticalKnowledgeApi),
            ["Combat.Effects"] = typeof(ICombatEffectsApi),
            ["Combat.Simulation"] = typeof(ISimulationApi),
            ["Combat.CardForecasts"] = typeof(ICardForecastApi),
            ["Adventure.Events"] = typeof(IEventApi),
            ["Adventure.Map"] = typeof(IMapApi),
            ["Adventure.Modes"] = typeof(IAdventureModeApi),
            ["Adventure.Saves"] = typeof(IAdventureSaveApi),
            ["Adventure.WorldJourney"] = typeof(Aura.Core.Api.Adventure.Worlds.IWorldJourneyApi),
            ["Adventure.OrdinaryStart"] = typeof(IOrdinaryStartApi),
            ["Adventure.OpeningPreparation"] = typeof(IOpeningPreparationApi),
            ["Adventure.ModeSettlement"] = typeof(IModeSettlementApi),
            ["Adventure.SharedInventory"] = typeof(ISharedInventoryApi),
            ["Rewards.CheckedCardPrizes"] = typeof(Aura.Core.Api.Rewards.ICheckedCardRewardApi),
            ["Adventure.CardWalletRewards"] = typeof(Aura.Core.Api.Adventure.Wallets.ICardWalletRewardApi),
            ["Companions.Projection"] = typeof(ICompanionProjectionApi),
            ["Companions.Collection"] = typeof(ICompanionCollectionApi),
            ["Companions.Carry"] = typeof(ICompanionCarryApi),
            ["Companions.RosterBootstrap"] = typeof(ICompanionRosterBootstrapApi),
            ["Companions.Growth"] = typeof(ICompanionGrowthApi),
            ["Companions.EntryCards"] = typeof(ICompanionEntryCardApi),
            ["Companions.Capture"] = typeof(ICompanionCaptureApi),
            ["Companions.Development"] = typeof(ICompanionDevelopmentApi),
            ["Companions.Equipment"] = typeof(ICompanionEquipmentApi),
            ["Companions.EquipmentDraw"] = typeof(ICompanionEquipmentDrawApi),
            ["Companions.IntentCatalog"] = typeof(ICompanionIntentApi),
            ["Companions.Training"] = typeof(ICompanionTrainingApi),
            ["Companions.Ascension"] = typeof(ICompanionAscensionApi),
            ["Companions.Battle"] = typeof(ICompanionBattleApi),
            ["Networking.Actions"] = typeof(INetworkActionApi),
            ["Networking.Consistency"] = typeof(IRoomConsistencyApi),
            ["Settings.Personal"] = typeof(ISettingsApi),
            ["GUI.Components"] = typeof(Aura.Core.Api.GUI.IGuiApi),
            ["Presentation.Views"] = typeof(IViewApi),
            ["Presentation.LibraryArchives"] = typeof(ILibraryArchiveApi),
            ["Companions.Index"] = typeof(ICompanionIndexApi),
            ["Presentation.Signals"] = typeof(IPresentationApi),
            ["Presentation.Choices"] = typeof(IChoiceApi),
            ["Operations.Random"] = typeof(IRandomApi),
            ["Records.Adventure"] = typeof(Aura.Core.Api.Records.IRecordApi),
            ["Records.Replay"] = typeof(Aura.Core.Api.Records.IReplayApi),
        };
        private readonly SessionAccess access;
        private readonly CapabilityRegistry business;
        private readonly Aura.Core.Presentation.ChoiceRouter choices;
        private readonly Dictionary<Type, object> services;
        public string RuntimeId => access.Runtime.InstanceId;
        public int Generation => access.Runtime.Generation;
        public ProviderId Provider => access.Provider;
        public ModuleId Module => access.Module;
        public bool IsActive => access.IsActive;
        internal ModuleSession(RoundServices world, SessionAccess access)
        {
            this.access = access;
            business = world.BusinessCapabilities;
            choices = world.Choices;
            var diagnostics = world.Diagnostics.Bind(access,world);
            var systemFiles = world.Files.Bind(access);
            services = new Dictionary<Type, object>
            {
                [typeof(IModuleLifecycle)] = this,
                [typeof(IRuntimeDiagnosticsApi)] = diagnostics,
                [typeof(INetworkActionApi)] = world.NetworkActions.Bind(access),
                [typeof(IRoomConsistencyApi)] = world.Consistency.Bind(access),
                [typeof(ILoggingApi)] = diagnostics,
                [typeof(IModuleLogger)] = diagnostics,
                [typeof(ILogEventRegistry)] = diagnostics,
                [typeof(ITraceApi)] = diagnostics,
                [typeof(IPerformanceApi)] = diagnostics,
                [typeof(IDiagnosticQueryApi)] = diagnostics,
                [typeof(IDiagnosticSettingsApi)] = diagnostics,
                [typeof(IScopeLifecycle)] = access,
                [typeof(IOperationApi)] = world.Operations.Bind(access),
                [typeof(IRegistrationApi)] = world.Registrations.Bind(access),
                [typeof(IRuleApi)] = world.Registrations.BindRules(access),
                [typeof(IStateApi)] = world.Tables.Bind(access),
                [typeof(ISystemFileApi)] = systemFiles,
                [typeof(ISystemFileManagementApi)] = (ISystemFileManagementApi)systemFiles,
                [typeof(IContentApi)] = world.Content.Bind(access),
                [typeof(IResourceApi)] = world.Content.BindResources(access),
                [typeof(IWorkshopApi)] = world.Workshop.Bind(access),
                [typeof(IInventoryApi)] = world.Inventory.Bind(access),
                [typeof(IRewardApi)] = world.Rewards.Bind(access),
                [typeof(IShopApi)] = world.Shops.Bind(access),
                [typeof(IPersonalMarketApi)] = world.Markets.Bind(access),
                [typeof(Aura.Core.Api.Combat.Careers.ICareerRuleApi)] = world.Careers.Bind(access),
                [typeof(Aura.Core.Api.Combat.Difficulties.IDifficultyApi)] = world.Careers.BindDifficulties(access),
                [typeof(Aura.Core.Api.Combat.Effects.IHolderRoundStatusApi)] = world.Careers.BindHolderStatuses(access),
                [typeof(Aura.Core.Api.Combat.Careers.ICareerBoardApi)] = world.Careers.BindBoard(access),
                [typeof(Aura.Core.Api.Combat.Careers.ICareerWorldApi)] = world.Careers.BindWorld(access),
                [typeof(Aura.Core.Api.Companions.IFamiliarBattleApi)] = world.Familiars.BindBattle(access),
                [typeof(Aura.Core.Api.Companions.IFamiliarTrainingApi)] = world.Familiars.BindTraining(access),
                [typeof(Aura.Core.Api.Companions.IFamiliarSelectionApi)] = world.Familiars.Bind(access),
                [typeof(Aura.Core.Api.Combat.Careers.ICareerReactionApi)] = world.Careers.BindReactions(access),
                [typeof(Aura.Core.Api.Combat.Careers.ICareerProgressionApi)] = world.Careers.BindProgressions(access),
                [typeof(ICombatCardApi)] = world.Cards.Bind(access),
                [typeof(Aura.Core.Api.Combat.IAutoBattleApi)] = world.Projections.Strategies.Bind(access),
                [typeof(Aura.Core.Api.Combat.ITacticalApi)] = world.Tactics.Bind(access),
                [typeof(Aura.Core.Api.Combat.ITacticalKnowledgeApi)] = world.Tactics.Knowledge.Bind(access),
                [typeof(ICardInstanceApi)] = (ICardInstanceApi)world.Cards.Bind(access),
                [typeof(ICombatEffectsApi)] = world.Effects.Bind(access),
                [typeof(ISimulationApi)] = world.Simulation.Bind(access),
                [typeof(ICardForecastApi)] = world.Simulation.Forecasts.Bind(access),
                [typeof(IEventApi)] = world.Events.Bind(access),
                [typeof(IMapApi)] = world.Map.Bind(access),
                [typeof(IAdventureModeApi)] = world.Modes.Bind(access),
                [typeof(IAdventureSaveApi)] = world.Modes.BindSaves(access,world.Worlds),
                [typeof(Aura.Core.Api.Adventure.Worlds.IWorldJourneyApi)] = world.Worlds.Bind(access),
                [typeof(IOrdinaryStartApi)] = world.Modes.Ordinary(access),
                [typeof(IOpeningPreparationApi)] = world.Modes.BindOpening(access,world.Views),
                [typeof(IModeSettlementApi)] = world.Modes.BindSettlement(access),
                [typeof(ISharedInventoryApi)] = world.SharedInventory.Bind(access),
                [typeof(Aura.Core.Api.Rewards.ICheckedCardRewardApi)] = world.CheckedPrizes.Bind(access),
                [typeof(Aura.Core.Api.Adventure.Wallets.ICardWalletRewardApi)] = world.CardWallets.Bind(access),
                [typeof(ICompanionProjectionApi)] = world.Projections.Bind(access),
                [typeof(ICompanionCollectionApi)] = world.Collections.Bind(access),
                [typeof(ICompanionCarryApi)] = world.Projections.BindCarry(access),
                [typeof(ICompanionCaptureApi)] = world.Captures.Bind(access),
                [typeof(ICompanionDevelopmentApi)] = world.Projections.BindDevelopment(access),
                [typeof(ICompanionRosterBootstrapApi)] = world.Projections.BindRosterBootstrap(access),
                [typeof(ICompanionGrowthApi)] = world.Projections.BindGrowth(access),
                [typeof(ICompanionEquipmentApi)] = world.Projections.BindEquipment(access),
                [typeof(ICompanionEquipmentDrawApi)] = world.Projections.BindDraws(access),
                [typeof(ICompanionIntentApi)] = world.Projections.BindIntents(access),
                [typeof(ICompanionTrainingApi)] = world.Projections.BindTraining(access),
                [typeof(ICompanionAscensionApi)] = world.Projections.BindAscension(access),
                [typeof(ICompanionBattleApi)] = world.Projections.BindBattle(access),
                [typeof(ICompanionEntryCardApi)] = world.Projections.BindBattle(access),
                [typeof(ISettingsApi)] = world.Settings.Bind(access),
                [typeof(IChoiceApi)] = world.Choices.Bind(access),
                [typeof(IViewApi)] = world.Views.Bind(access),
                [typeof(Aura.Core.Api.GUI.IGuiApi)] = world.Views.Gui.Bind(access),
                [typeof(ILibraryArchiveApi)] = world.Views.Archives.Bind(access),
                [typeof(ICompanionIndexApi)] = world.Projections.BindIndex(access),
                [typeof(IPresentationApi)] = world.MediaSignals.Bind(access),
                [typeof(IRandomApi)] = world.Random.Bind(access),
                [typeof(Aura.Core.Api.Records.IRecordApi)] = world.Records.Bind(access),
                [typeof(Aura.Core.Api.Records.IReplayApi)] = world.Replay.Bind(access),
            };
        }
        public bool HasCapability(string capability) => IsActive && capability != null && Capabilities.ContainsKey(capability);
        public Result<TService> GetService<TService>() where TService : class
        {
            var health = access.CheckRead(access.Runtime);
            if (!health.IsSuccess) return Result<TService>.Failure(health.Error);
            if(typeof(TService)==typeof(ICardRuleApi) && !services.ContainsKey(typeof(ICardRuleApi)))
                services.Add(typeof(ICardRuleApi),new Aura.Core.Combat.Cards.CardRuleCompiler(
                    (IRuleApi)services[typeof(IRuleApi)],(ICombatCardApi)services[typeof(ICombatCardApi)],access,choices.RequestCards));
            if(typeof(TService)==typeof(IBusinessCapabilities) && !services.ContainsKey(typeof(TService)))
                services.Add(typeof(TService),business.Bind(access,new GameBindings(
                    (ICombatCardApi)services[typeof(ICombatCardApi)],(ICombatEffectsApi)services[typeof(ICombatEffectsApi)],
                    (IShopApi)services[typeof(IShopApi)],(IRegistrationApi)services[typeof(IRegistrationApi)],
                    (IContentApi)services[typeof(IContentApi)],choices.RequestCards,(ICardSelectionApi)services[typeof(IChoiceApi)])));
            return services.TryGetValue(typeof(TService), out var value) ? Result<TService>.Success((TService)value)
                : Result<TService>.Failure(CoreErrorCode.CapabilityUnavailable, typeof(TService).FullName ?? typeof(TService).Name);
        }
        public Result<ScopeRef> GetScope(ScopeKind kind, ScopeRef? parent, OwnerRef owner) => access.Resolve(kind, parent, owner);
        internal void Close() => access.Close();
    }
}
