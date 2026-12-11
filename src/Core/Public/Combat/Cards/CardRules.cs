using System;
using System.Linq;
using Aura.Core.Api.Presentation;
using System.Globalization;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Combat.Cards;

/// <summary>A reusable, provider-owned entry rule. The tag is captured at registration of the physical hand card.
/// The target must still be that player's hand card when the child operation runs.</summary>
public sealed class EntryCostRule
{
    public string Id { get; }
    public string Tag { get; }
    public int Add { get; }
    public int Limit { get; }
    public bool BeforeLayout { get; }
    public EntryCostRule(string id,string tag,int add,int limit=0,bool beforeLayout=false)
    {Id=id;Tag=tag;Add=add;Limit=limit;BeforeLayout=beforeLayout;}

    public BusinessRule<CombatCardFact> Bind(ScopeRef battle,ICombatCardApi cards)
    {
        if(battle.Kind!=ScopeKind.Battle || string.IsNullOrWhiteSpace(Tag) || Limit<0 || cards==null)
            throw new ArgumentException("需要战斗、卡牌服务、非空标签与非负次数上限。");
        return new BusinessRule<CombatCardFact>(new HookDeclaration(Id,battle,"EntryCost","1"),
            BeforeLayout?CombatCardPoints.HandRegistered:CombatCardPoints.EnteredHand,
            step=>
            {
                var fact=step.Event.Fact;
                var modifier=new CostModifierSpec("entry-"+step.Staging.Operation.Value,CostLifetime.Turn,
                    CostTarget.Both,CostSelector.BattleInstance,fact.InstanceId,add:Add,lower:0);
                var write=cards.ApplyCardCostModifier(step.Staging,fact.Owner,modifier);
                return write.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(write.Error);
            },
            new RulePolicy(limit:Limit),
            match:e=>e.Fact.TagsKnown && e.Fact.Tags.Contains(Tag,StringComparer.Ordinal),
            checkLive:e=>
            {
                var current=cards.GetCardZones(battle,e.Fact.Owner);
                return current.IsSuccess && current.Value.Hand.Any(c=>c.InstanceId==e.Fact.InstanceId);
            },
            parameters:Add.ToString(CultureInfo.InvariantCulture)+"/"+Tag);
    }
}

public interface ICardRuleApi
{
    /// <summary>Open a single-card choice when this rule becomes ready. DecisionValue carries the confirmed battle instance.
    /// Empty, expired and cancelled requests release the reservation without invoking Execute.</summary>
    Result<RegistrationHandle> RegisterChoice<T>(BusinessRule<T> rule,CardSelectionRequest request,Func<FactContext<T>,CombatCardView,bool> eligible);

    /// <summary>Compile one versioned declaration at registration. Unknown fields or unsupported templates fail closed.</summary>
    Result<RegistrationHandle> Register(ScopeRef battle,string json);
}
