using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions
{
    public enum CompanionTargetPolicy { SkipInvalid, Reselect }
    public enum CompanionExit { Withdrawn, Defeated, BattleEnded, Replaced, NativeRemoval }
    public enum CompanionReturnStatus { Undeclared, AwaitingOwner, Applied, WaitingForHand, Skipped, NeedsReconciliation }
    [Flags] public enum BorrowedTraits { Appearance=1, Actions=2 }
    public enum CompanionCardEffectKind { Summon, DeploySelected, ControlTarget, BorrowTarget, GrantRoleCard, ProjectRole, DeployEntryCard, RecallEntryCard }

    /// <summary>Core runs one declared effect after the native card's accepted effect step. The native definition must belong to the declaring provider.</summary>
    public sealed class CompanionCardEffect
    {
        public string CardDefinition { get; }
        public CompanionCardEffectKind Kind { get; }
        public string? PartnerDefinition { get; }
        public string? DeploymentRule { get; }
        public CompanionReturnRule? Return { get; }
        public int Actions { get; }
        public CompanionTargetPolicy TargetPolicy { get; }
        public BorrowedTraits Traits { get; }
        public int MinimumUncontrolledEnemies { get; private set; }
        public string? ControlStatus { get; private set; }
        public string? RoleCardTemplate { get; private set; }
        public IReadOnlyDictionary<string,string>? RoleTitles { get; private set; }
        /// <summary>Career to provider-owned card row. The selected row supplies the
        /// instance category, targeting, price, tags and compiled scripts without changing its template ID.</summary>
        public IReadOnlyDictionary<string,string>? RoleVariants { get; private set; }
        public CompanionCardEffect WithRoleVariants(IReadOnlyDictionary<string,string> definitions)
        {
            if(definitions==null)throw new ArgumentNullException(nameof(definitions));
            var copy=(CompanionCardEffect)MemberwiseClone();
            copy.RoleVariants=new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(
                new SortedDictionary<string,string>(definitions.ToDictionary(p=>p.Key,p=>p.Value),StringComparer.Ordinal));
            return copy;
        }
        public CompanionCardEffect WithRoleTitles(string chinese,string traditional,string english,string japanese)
        {
            var copy=(CompanionCardEffect)MemberwiseClone();
            copy.RoleTitles=new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(
                new Dictionary<string,string>{{"",chinese},{"_zh-Hant",traditional},{"_en",english},{"_ja",japanese}});
            return copy;
        }
        public string? BasicRoleAction { get; private set; }
        /// <summary>Companion card paired with this battle-entry card. Both must be declared by the same provider.</summary>
        public string? PairedCard { get; private set; }
        /// <summary>Energy added to this physical deployment card for each verified withdrawal in the same battle.</summary>
        public int ExchangeCost { get; private set; }
        /// <summary>Localized native Name and Description formats on the issued private copy. The individual's native name replaces {name}.</summary>
        public IReadOnlyDictionary<string,string>? EntryPresentation { get; private set; }
        /// <summary>Only the owner's actual native FightStart blessing may issue this entry template.</summary>
        public string? OpeningBlessing { get; private set; }
        public CompanionCardEffect WithOpeningBlessing(string blessing)
        {
            var copy=(CompanionCardEffect)MemberwiseClone();
            copy.OpeningBlessing=blessing??throw new ArgumentNullException(nameof(blessing));
            return copy;
        }
        /// <summary>A genuine battle opening issues the selected individual's deployment card to its owner.</summary>
        public static CompanionCardEffect EntryCard(string template,string recallCard,string deploymentRule,int exchangeCost=1,IReadOnlyDictionary<string,string>? presentation=null)
            =>new CompanionCardEffect(template,CompanionCardEffectKind.DeployEntryCard,deploymentRule:deploymentRule){PairedCard=recallCard,ExchangeCost=exchangeCost,
                EntryPresentation=presentation==null?null:new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(
                    new SortedDictionary<string,string>(presentation.ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal),StringComparer.Ordinal))};
        /// <summary>The original owner can recall this deployment and receive its card with the frozen battle state.</summary>
        public static CompanionCardEffect RecallCard(string recallCard,string template,string deploymentRule)
            =>new CompanionCardEffect(recallCard,CompanionCardEffectKind.RecallEntryCard,deploymentRule:deploymentRule){PairedCard=template};
        public CompanionCardEffect(string cardDefinition,CompanionCardEffectKind kind,string? partnerDefinition=null,string? deploymentRule=null,
            CompanionReturnRule? returnRule=null,int actions=1,CompanionTargetPolicy targetPolicy=CompanionTargetPolicy.SkipInvalid,
            BorrowedTraits traits=BorrowedTraits.Appearance|BorrowedTraits.Actions)
        {CardDefinition=cardDefinition;Kind=kind;PartnerDefinition=partnerDefinition;DeploymentRule=deploymentRule;Return=returnRule;Actions=actions;TargetPolicy=targetPolicy;Traits=traits;}
        /// <summary>The payer receives a physical template bearing this player's original native career and the admission of the current battle.</summary>
        public static CompanionCardEffect GrantRoleCard(string sourceCard,string template)
            =>new CompanionCardEffect(sourceCard,CompanionCardEffectKind.GrantRoleCard){RoleCardTemplate=template};
        /// <summary>An admitted template creates an independent player seat. Compatibility arguments do not grant an extra attack.</summary>
        public static CompanionCardEffect ProjectRole(string template,string nativePartner,string fallbackAction)
            =>new CompanionCardEffect(template,CompanionCardEffectKind.ProjectRole,nativePartner){BasicRoleAction=fallbackAction};
        /// <summary>Require this many living, uncontrolled native enemies and bind control to the exact status applied by this card. Count includes the selected target.</summary>
        public CompanionCardEffect WithControlWindow(int minimumUncontrolledEnemies,string controlStatus)
        {
            return new CompanionCardEffect(CardDefinition,Kind,PartnerDefinition,DeploymentRule,Return,Actions,TargetPolicy,Traits)
                {MinimumUncontrolledEnemies=minimumUncontrolledEnemies,ControlStatus=controlStatus};
        }
    }

    public sealed class CompanionReturnRule
    {
        public string CardDefinition { get; }
        public IReadOnlyList<CompanionExit> Reasons { get; }
        public CardZone Source { get; }
        public CardZone Destination { get; }
        public PilePosition Position { get; }
        public OverflowPolicy Overflow { get; }
        public CompanionReturnRule(string cardDefinition,IEnumerable<CompanionExit> reasons,CardZone source=CardZone.Discard,
            CardZone destination=CardZone.Hand,OverflowPolicy? overflow=null,PilePosition position=PilePosition.Top)
        {CardDefinition=cardDefinition;Reasons=Array.AsReadOnly((reasons??Array.Empty<CompanionExit>()).Distinct().OrderBy(x=>x).ToArray());Source=source;Destination=destination;Overflow=overflow??new OverflowPolicy();Position=position;}
    }
    public sealed class CompanionDeployment
    {
        public string Id { get; }
        public string? PreviousFingerprint { get; }
        public string Fingerprint { get; }
        public string Collection { get; }
        public string Individual { get; }
        public Revision IndividualRevision { get; }
        /// <summary>Original native career-skill counters of this projection, keyed by physical definition.</summary>
        public IReadOnlyDictionary<string,int> RoleSkillCooldowns {get;internal set;}=new Dictionary<string,int>();
        public IReadOnlyList<EquipmentSetStatus> SetStatuses {get;internal set;}=Array.Empty<EquipmentSetStatus>();
        public CompanionProjection Projection { get; }
        internal CompanionDeployment(string id,string? previous,string fingerprint,string collection,string individual,long revision,CompanionProjection projection)
        {Id=id;PreviousFingerprint=previous;Fingerprint=fingerprint;Collection=collection;Individual=individual;IndividualRevision=new Revision(revision);Projection=projection;}
    }
    public sealed class CompanionActionFact
    {
        public string? ControlStep {get; internal set;}
        public string? BorrowedStep {get; internal set;}
        public string ActionId { get; }
        public CombatUnitRef Unit { get; }
        public OwnerRef? OriginalOwner { get; }
        public OwnerRef? Controller { get; }
        public CombatTeam OriginalTeam { get; }
        public CombatTeam ActingTeam { get; }
        public string? Individual { get; }
        public string CardDefinition { get; }
        public string? Target { get; }
        public string Executor { get; }
        public bool Skipped { get; }
        internal CompanionActionFact(string actionId,CombatUnitRef unit,OwnerRef? owner,OwnerRef? controller,CombatTeam team,CombatTeam acting,
            string? individual,string card,string? target,string executor,bool skipped)
        {ActionId=actionId;Unit=unit;OriginalOwner=owner;Controller=controller;OriginalTeam=team;ActingTeam=acting;Individual=individual;CardDefinition=card;Target=target;Executor=executor;Skipped=skipped;}
    }
    public sealed class CompanionIntent
    {
        public string? ControlStep {get; internal set;}
        public string? BorrowedStep {get; internal set;}
        public CombatUnitRef Unit { get; }
        public OwnerRef? OriginalOwner { get; }
        public OwnerRef? Controller { get; }
        public CombatTeam OriginalTeam { get; }
        public CombatTeam ActingTeam { get; }
        public int RemainingActions { get; }
        public int RemainingControlActions=>RemainingActions;
        public int RemainingFormActions { get; }
        public BorrowedTraits BorrowedTraits { get; }
        public IReadOnlyList<string> Cards { get; }
        public IReadOnlyList<string> Targets { get; }
        public string? BorrowedFrom { get; }
        internal CompanionIntent(CombatUnitRef unit,OwnerRef? owner,OwnerRef? controller,CombatTeam team,CombatTeam acting,int remaining,
            IEnumerable<string> cards,IEnumerable<string> targets,string? borrowed,int remainingForm=0,BorrowedTraits traits=0)
        {Unit=unit;OriginalOwner=owner;Controller=controller;OriginalTeam=team;ActingTeam=acting;RemainingActions=remaining;Cards=Array.AsReadOnly(cards.ToArray());Targets=Array.AsReadOnly(targets.ToArray());BorrowedFrom=borrowed;RemainingFormActions=remainingForm;BorrowedTraits=traits;}
    }
    public sealed class CompanionExitReceipt
    {
        public CombatUnitRef Unit { get; }
        public CompanionExit Reason { get; }
        public string ExitId { get; }
        public CompanionReturnStatus ReturnStatus { get; }
        public string? SourcePlay { get; }
        public CardZone? ActualDestination { get; }
        public string Detail { get; }
        internal CompanionExitReceipt(CombatUnitRef unit,CompanionExit reason,string id,CompanionReturnStatus status,string? play,CardZone? destination,string detail)
        {Unit=unit;Reason=reason;ExitId=id;ReturnStatus=status;SourcePlay=play;ActualDestination=destination;Detail=detail;}
    }

    public interface ICompanionBattleApi
    {
        Result<Revision> RegisterCardEffect(CompanionCardEffect rule);
        Result<Revision> UpdateCardEffect(CompanionCardEffect rule,Revision expected);
        Result<Unit> WithdrawCardEffect(string cardDefinition,Revision expected);
        Result<CompanionLoadout> GetEntryLoadout(ScopeRef battle,string collection,string deploymentRule);
        /// <summary>Freezes the selected local individual for this deployment; the authenticated host checks the declaration and capacity.</summary>
        Result<NetworkTicket> RequestDeployment(ScopeRef battle,string collection,string deploymentRule,string intent);
        Result<IReadOnlyList<CompanionDeployment>> GetDeployments(ScopeRef battle);
        Result<CompanionIntent> GetUnitIntent(CombatUnitRef unit);
        Result<IReadOnlyList<CompanionActionFact>> GetActionHistory(ScopeRef battle);
        /// <summary>Changes the legal side of future actions. One action means one native action slot, including an invalid target skipped by the policy.</summary>
        Result<StepId> RequestUnitControl(IStagingContext transaction,CombatUnitRef unit,OwnerRef controller,CombatTeam side,int actions,CompanionTargetPolicy policy);
        Result<StepId> BorrowForm(IStagingContext transaction,CombatUnitRef unit,CombatUnitRef source,BorrowedTraits traits,int actions);
        Result<StepId> ReleaseUnit(IStagingContext transaction,CombatUnitRef unit,CompanionExit reason);
        [Obsolete("Manual orders are unavailable. Use the issuing card or effect.")]
        Result<NetworkTicket> RequestWithdrawal(CombatUnitRef unit,string intent);
        Result<NetworkActionReceipt> GetRequestResult(NetworkTicket ticket);
        Result<CompanionExitReceipt> GetRelease(CombatUnitRef unit);
    }
}
