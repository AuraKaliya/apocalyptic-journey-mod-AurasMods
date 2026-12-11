using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Combat.Careers;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private static bool OwnedActorRow(IDictionary<string,string> row)
    {
        const string bridge="CS.Aura.Core.Combat.Careers.CareerScriptBridge.";
        if(row.GetValueOrDefault("UseScript","")?.Trim()!=bridge+"Use(self);")return false;
        var native=new Dictionary<string,string>(row){["UseScript"]=""};
        string init=native.GetValueOrDefault("InitScript","");
        const string prepare=bridge+"Prepare(self);";
        if(init.TrimEnd().EndsWith(prepare,StringComparison.Ordinal))
            native["InitScript"]=init.TrimEnd().Substring(0,init.TrimEnd().Length-prepare.Length);
        return ActorRow(native);
    }

    private static IReadOnlyList<CombatCardView> ProjectedCards(RoleDeck deck,IStatusManager actor)
    {
        var result=new List<CombatCardView>();
        var owner=new Aura.Core.Api.Hosting.OwnerRef(Aura.Core.Api.Hosting.OwnerKind.Player,deck.Owner);
        void Add(IEnumerable<RoleDeckCard> cards,CardZone zone)
        {
            int index=0;
            foreach(var c in cards.Where(x=>!x.Unavailable&&!x.Held))
                result.Add(new CombatCardView(c.VirtualId,c.Id,owner,zone,zone==CardZone.DrawPile?null:index++,c.Tags)
                    {InBattleDeck=deck.Members.Contains(c.VirtualId),CurrentCost=zone==CardZone.Hand?RolePrice(c,actor):null});
        }
        Add(deck.Hand,CardZone.Hand);Add(deck.Draw.OrderBy(x=>x.VirtualId,StringComparer.Ordinal),CardZone.DrawPile);Add(deck.Discard,CardZone.Discard);
        return result.AsReadOnly();
    }

    internal static bool UseActorCard(ScriptExecutor? executor,CareerMoment phase)
    {
        var original=roleProgram;
        if(executor==null||original==null||!ReferenceEquals(original.Executor,executor))return false;
        var card=original.Card;
        if(phase is not (CareerMoment.Card or CareerMoment.CardPrepared)||card==null||original.AcceptedProgram==null||
            !ReferenceEquals(card.Config?.scriptExecutor,executor)||!original.Live())
            throw new InvalidOperationException("当前原牌、执行器或提供者没有登记投影效果。");
        var deck=original.Deck;
        var context=new CareerRuleService.ActorCardFrame {
            Battle=original.Battle,Deployment=deck.Token,Executor=executor,Actor=original.Actor,Allies=original.Allies,Enemies=original.Opponents,
            Target=original.Selected.FirstOrDefault(),Action=original.Action,Step=original.EffectStep,
            Live=()=>ReferenceEquals(roleProgram,original)&&ReferenceEquals(original.Executor,executor)&&original.Live(),
            Cards=()=>ProjectedCards(deck,original.Actor),
            Move=original.Move
        };
        original.AcceptedProgram.Run(context,phase);
        return true;
    }
}
