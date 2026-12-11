using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Capabilities;

public static partial class GameCapabilities
{
    public static partial class Cards
    {
        public static readonly CapabilityKey<AdventureDeckInput,AdventureDeckSnapshot> GetAdventureDeck = new("Core",CapabilityKind.Query,"Cards.GetAdventureDeck");
        public static readonly CapabilityKey<CardZoneInput,CardSelectionSnapshot> GetPendingCards = new("Core",CapabilityKind.Query,"Cards.GetPendingCards");
        public static readonly CapabilityKey<CardZoneInput,CardSelectionSnapshot> GetQueuedCards = new("Core",CapabilityKind.Query,"Cards.GetQueuedCards");
        public static readonly CapabilityKey<CardZoneInput,CardSelectionSnapshot> GetResolvingCards = new("Core",CapabilityKind.Query,"Cards.GetResolvingCards");
        public static readonly CapabilityKey<CardZoneInput,CardSelectionSnapshot> GetPreemptiveCards = new("Core",CapabilityKind.Query,"Cards.GetPreemptiveCards");
        public static readonly CapabilityKey<CardZoneInput,CardSelectionSnapshot> GetBetweenZones = new("Core",CapabilityKind.Query,"Cards.GetBetweenZones");
        public static readonly CapabilityKey<CardZoneInput,CardSelectionSnapshot> GetRemovedCards = new("Core",CapabilityKind.Query,"Cards.GetRemovedCards");
        public static readonly CapabilityKey<CardRefInput,CombatCardView> GetCard = new("Core",CapabilityKind.Query,"Cards.GetCard");
        public static readonly CapabilityKey<CardRefInput,string> GetDefinitionRef = new("Core",CapabilityKind.Query,"Cards.GetDefinitionRef");
        public static readonly CapabilityKey<CardRefInput,CardZone> GetZone = new("Core",CapabilityKind.Query,"Cards.GetZone");
        public static readonly CapabilityKey<CardTagInput,bool> HasTag = new("Core",CapabilityKind.Condition,"Cards.HasTag");
        public static readonly CapabilityKey<CardRefInput,bool?> IsInBattleDeck = new("Core",CapabilityKind.Condition,"Cards.IsInBattleDeck");
        public static readonly CapabilityKey<CardDefinitionInput,int> GetBaseCost = new("Core",CapabilityKind.Query,"Cards.GetBaseCost");
        public static readonly CapabilityKey<CardPriceInput,CardCostQuote> GetCostQuote = new("Core",CapabilityKind.Query,"Cards.GetCostQuote");
        public static readonly CapabilityKey<LegalPlaysInput,IReadOnlyList<LegalCardAction>> ListLegalPlays = new("Core",CapabilityKind.Query,"Cards.ListLegalPlays");
        public static readonly CapabilityKey<CardZoneInput,IReadOnlyList<CardCostContribution>> ListCostModifiers = new("Core",CapabilityKind.Query,"Cards.ListCostModifiers");
        public static readonly CapabilityKey<CardZoneInput,IReadOnlyList<CostConsumption>> GetCostConsumption = new("Core",CapabilityKind.Query,"Cards.GetCostConsumption");
        public static readonly CapabilityKey<CardStage<CostModifierSpec>,StepId> ApplyCostModifier = new("Core",CapabilityKind.Action,"Cards.ApplyCostModifier");
        public static readonly CapabilityKey<CardStage<CostUpdate>,StepId> UpdateCostModifier = new("Core",CapabilityKind.Action,"Cards.UpdateCostModifier");
        public static readonly CapabilityKey<CardStage<CostRemoval>,StepId> RemoveCostModifier = new("Core",CapabilityKind.Action,"Cards.RemoveCostModifier");
        public static readonly CapabilityKey<HandPreviewInput,HandEntryPreview> PreviewHandEntry = new("Core",CapabilityKind.Query,"Cards.PreviewHandEntry");
        public static readonly CapabilityKey<CardStage<HandPlan>,StepId> RequestHandEntry = new("Core",CapabilityKind.Action,"Cards.RequestHandEntry");
        public static readonly CapabilityKey<CardStage<ReplacementDecision>,StepId> ResolveHandReplacement = new("Core",CapabilityKind.Action,"Cards.ResolveHandReplacement");
        public static readonly CapabilityKey<CardReceiptInput,HandEntryReceipt> GetHandEntryReceipt = new("Core",CapabilityKind.Query,"Cards.GetHandEntryReceipt");
        public static readonly CapabilityKey<CardCommand<HandPlan>,CardSubmission<HandEntryReceipt>> Draw = new("Core",CapabilityKind.Action,"Cards.Draw");
        public static readonly CapabilityKey<CardCommand<HandPlan>,CardSubmission<HandEntryReceipt>> Acquire = new("Core",CapabilityKind.Action,"Cards.Acquire");
        public static readonly CapabilityKey<CardCommand<HandPlan>,CardSubmission<HandEntryReceipt>> CreateInHand = new("Core",CapabilityKind.Action,"Cards.CreateInHand");
        public static readonly CapabilityKey<CardCommand<CardPlayRequest>,CardSubmission<CardPlayReceipt>> Play = new("Core",CapabilityKind.Action,"Cards.Play");
        public static readonly CapabilityKey<CardStage<CardPlayRequest>,StepId> StagePlay = new("Core",CapabilityKind.Action,"Cards.StagePlay");
        public static readonly CapabilityKey<CardReceiptInput,CardPlayReceipt> GetPlayReceipt = new("Core",CapabilityKind.Query,"Cards.GetPlayReceipt");
        public static readonly CapabilityKey<ScopeRef,IReadOnlyList<PublicCardPlay>> ListPublishedPlays = new("Core",CapabilityKind.Query,"Cards.ListPublishedPlays");
        public static readonly CapabilityKey<CardCommand<CardCopyInput>,CardSubmission<CardMutationReceipt>> Copy = new("Core",CapabilityKind.Action,"Cards.Copy");
        public static readonly CapabilityKey<CardStage<CardCopyInput>,StepId> StageCopy = new("Core",CapabilityKind.Action,"Cards.StageCopy");
        public static readonly CapabilityKey<CardCommand<CardTransformInput>,CardSubmission<CardMutationReceipt>> Transform = new("Core",CapabilityKind.Action,"Cards.Transform");
        public static readonly CapabilityKey<CardStage<CardTransformInput>,StepId> StageTransform = new("Core",CapabilityKind.Action,"Cards.StageTransform");
        public static readonly CapabilityKey<CardReceiptInput,CardMutationReceipt> GetMutationReceipt = new("Core",CapabilityKind.Query,"Cards.GetMutationReceipt");
        public static readonly CapabilityKey<CardCommand<CardMoveInput>,CardSubmission<CardMovement>> Discard = new("Core",CapabilityKind.Action,"Cards.Discard");
        public static readonly CapabilityKey<CardCommand<CardMoveInput>,CardSubmission<CardMovement>> Burn = new("Core",CapabilityKind.Action,"Cards.Burn");
        public static readonly CapabilityKey<CardCommand<HandCapacityChange>,CardSubmission<HandCapacityReceipt>> ChangeHandCapacity = new("Core",CapabilityKind.Action,"Cards.ChangeHandCapacity");
        public static readonly CapabilityKey<CardReceiptInput,HandCapacityReceipt> GetCapacityReceipt = new("Core",CapabilityKind.Query,"Cards.GetCapacityReceipt");
        public static readonly CapabilityKey<CardCommand<Revision>,CardSubmission<CardMovement>> Shuffle = new("Core",CapabilityKind.Action,"Cards.Shuffle");
        public static readonly CapabilityKey<CardReceiptInput,CardMovement> GetMovementReceipt = new("Core",CapabilityKind.Query,"Cards.GetMovementReceipt");
        public static readonly CapabilityKey<OverflowRegistration,RegistrationHandle> RegisterOverflowPolicy = new("Core",CapabilityKind.Action,"Cards.RegisterOverflowPolicy");
        public static readonly CapabilityKey<CardEdit<HandEntryPreview,OverflowPolicy>,RegistrationHandle> AdjustHandEntry = new("Core",CapabilityKind.Transform,"Cards.AdjustHandEntry");
        public static readonly CapabilityKey<CardEdit<CardPlayRequest,CardPlayRequest>,RegistrationHandle> AdjustPlay = new("Core",CapabilityKind.Transform,"Cards.AdjustPlay");
        public static readonly CapabilityKey<CardObserver<CombatCardFact>,RegistrationHandle> HandRegistered = new("Core",CapabilityKind.Trigger,"Cards.HandRegistered");
        public static readonly CapabilityKey<CardObserver<HandEntryReceipt>,RegistrationHandle> HandEntryResolved = new("Core",CapabilityKind.Trigger,"Cards.HandEntryResolved");
        public static readonly CapabilityKey<CardObserver<CardPlayReceipt>,RegistrationHandle> PaymentConfirmed = new("Core",CapabilityKind.Trigger,"Cards.PaymentConfirmed");
        public static readonly CapabilityKey<CardObserver<CardPlayReceipt>,RegistrationHandle> PlaySettled = new("Core",CapabilityKind.Trigger,"Cards.PlaySettled");
        public static readonly CapabilityKey<BattleCardRef,CardIdentity> GetIdentity = new("Core",CapabilityKind.Query,"Cards.GetIdentity");
        public static readonly CapabilityKey<BattleCardRef,IReadOnlyList<CardContributionView>> ListContributions = new("Core",CapabilityKind.Query,"Cards.ListContributions");
        public static readonly CapabilityKey<SetCardContributionInput,StepId> SetContribution = new("Core",CapabilityKind.Action,"Cards.SetContribution");
        public static readonly CapabilityKey<RemoveCardContributionInput,StepId> RemoveContribution = new("Core",CapabilityKind.Action,"Cards.RemoveContribution");
        public static readonly CapabilityKey<CardObserver<CombatCardFact>,RegistrationHandle> EnteredHand = new("Core",CapabilityKind.Trigger,"Cards.EnteredHand");
        public static readonly CapabilityKey<CardObserver<CardPlayReceipt>,RegistrationHandle> Played = new("Core",CapabilityKind.Trigger,"Cards.Played");
        public static readonly CapabilityKey<CardObserver<CombatCardFact>,RegistrationHandle> EffectStarted = new("Core",CapabilityKind.Trigger,"Cards.EffectStarted");
        public static readonly CapabilityKey<CardObserver<CombatCardFact>,RegistrationHandle> EffectResolved = new("Core",CapabilityKind.Trigger,"Cards.EffectResolved");
        public static readonly CapabilityKey<CardWatch,IDisposable> CostPaid = new("Core",CapabilityKind.Trigger,"Cards.CostPaid");
        public static readonly CapabilityKey<CardWatch,IDisposable> PlayAccepted = new("Core",CapabilityKind.Trigger,"Cards.PlayAccepted");
        public static readonly CapabilityKey<CardWatch,IDisposable> DrawScriptInvoked = new("Core",CapabilityKind.Trigger,"Cards.DrawScriptInvoked");
        public static readonly CapabilityKey<CardWatch,IDisposable> UseScriptInvoked = new("Core",CapabilityKind.Trigger,"Cards.UseScriptInvoked");
        public static readonly CapabilityKey<CardWatch,IDisposable> DropScriptInvoked = new("Core",CapabilityKind.Trigger,"Cards.DropScriptInvoked");
        public static readonly CapabilityKey<CardWatch,IDisposable> ZoneChanged = new("Core",CapabilityKind.Trigger,"Cards.ZoneChanged");
    }
}
