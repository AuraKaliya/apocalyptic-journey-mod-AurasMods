using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes
{
    internal sealed class ExpeditionRoleState
    {
        public OpeningBaseline Baseline=new OpeningBaseline();
        public string Physical="";
        public int Money,MoneyMultiplier,MaxHealth,DeckLimit,ReserveLimit;
        public Dictionary<string,string> Equipped=new Dictionary<string,string>(),Spare=new Dictionary<string,string>();
        public Dictionary<string,string[]> Tags=new Dictionary<string,string[]>();
        internal static ExpeditionRoleState Capture(RoleTable role)=>new ExpeditionRoleState
        {
            Baseline=OpeningBaseline.Read(role),Physical=NativeModes.PhysicalDigest(role,""),
            Money=role.Money,MoneyMultiplier=role.MoneyMultiplier,
            MaxHealth=role.MaxSan,DeckLimit=role.CardTopCount,ReserveLimit=role.MaxAlCardCount,
            Equipped=role.relicList.ToDictionary(x=>x.InstanceID,x=>x.data["Id"],StringComparer.Ordinal),
            Spare=role.WithoutArmedRelicList.ToDictionary(x=>x.InstanceID,x=>x.data["Id"],StringComparer.Ordinal),
            Tags=ExpeditionGrant.PhysicalCards(role).ToDictionary(x=>x.InstanceID,ExpeditionGrant.Tags,StringComparer.Ordinal)
        };
    }

    internal sealed class ExpeditionApproval
    {
        public ExpeditionGrant Plan=new ExpeditionGrant();
        public ExpeditionRoleState? Last;
        public List<string> Observed=new List<string>();
        public Dictionary<string,string[]> MoneyFacts=new Dictionary<string,string[]>();
        internal static string MoneyMark(string step)=> "Aura.Core.Expedition.Gold."+step;
        internal static int ExpectedMoney(int balance,int multiplier,int amount)
        {
            long requested=Math.Min(int.MaxValue,(long)balance+amount);
            long actual=requested>balance?balance+(requested-balance)*multiplier/100:requested;
            return (int)Math.Max(0L,Math.Min(2147483646L,actual));
        }
        internal bool Observe(ExpeditionDecision row,RoleTable role,ExpeditionAssetStep s,ExpeditionRoleState after,Func<DataType,string,string> source)
        {
            var before=Last;if(before==null)return false;
            bool Card(OpeningAsset item)=>item.Instance==s.Instance&&item.Definition==s.Definition;
            bool ContainsCard(ExpeditionRoleState state)=>state.Baseline.Deck.Concat(state.Baseline.Reserve).Any(Card);
            switch(s.Kind)
            {
                case ExpeditionEffect.LoseEquippedRelic:
                    return before.Equipped.TryGetValue(s.Instance,out var relic)&&relic==s.Definition&&
                        !after.Equipped.ContainsKey(s.Instance)&&!after.Spare.ContainsKey(s.Instance);
                case ExpeditionEffect.MarkRandomCards:
                case ExpeditionEffect.RemoveCardTag:
                    if(!before.Tags.TryGetValue(s.Instance,out var original)||!after.Tags.TryGetValue(s.Instance,out var now))return false;
                    var oldCard=before.Baseline.Deck.SingleOrDefault(x=>x.Instance==s.Instance);
                    var realCard=ExpeditionGrant.MainCards(role).SingleOrDefault(x=>x.InstanceID==s.Instance);
                    if(oldCard==null||realCard==null||realCard.data["Id"]!=oldCard.Definition)return false;
                    bool add=s.Kind==ExpeditionEffect.MarkRandomCards;
                    return original.Contains(s.Definition)!=add&&now.Contains(s.Definition)==add&&
                        (add||realCard.Vars.TryGetValue("Aura.Expedition.Purified."+s.Definition,out var purified)&&purified==s.Instance);
                case ExpeditionEffect.GiveCards:
                case ExpeditionEffect.GivePackCard:
                    if(ContainsCard(before))return false;
                    var destination=CardDestination(s.Kind,before.Baseline.Deck.Length,after.DeckLimit,before.Baseline.Reserve.Length,after.ReserveLimit);
                    if(destination==""||destination=="deck"&&!after.Baseline.Deck.Any(Card)||
                        destination=="reserve"&&!after.Baseline.Reserve.Any(Card)||
                        destination==ExpeditionDeferredCard.Pending&&ContainsCard(after))return false;
                    s.Native=new[]{destination};
                    return true;
                case ExpeditionEffect.ChooseRelic:
                    return !before.Equipped.ContainsKey(s.Instance)&&!before.Spare.ContainsKey(s.Instance)&&
                        (after.Equipped.TryGetValue(s.Instance,out var equipped)&&equipped==s.Definition||after.Spare.TryGetValue(s.Instance,out var stored)&&stored==s.Definition);
                case ExpeditionEffect.EnchantCard:
                    return before.Baseline.Deck.Any(c=>c.Instance==s.Instance&&after.Baseline.Deck.Any(next=>next.Instance==s.Instance&&next.Definition==c.Definition))&&
                        !before.Baseline.Enchantments.ContainsKey(s.Instance)&&
                        after.Baseline.Enchantments.TryGetValue(s.Instance,out var enchant)&&enchant.Definition==s.Definition&&
                        enchant.Instance==new Guid(s.Id.Substring(0,32)).ToString();
                case ExpeditionEffect.GiveGold:
                    if(!role.SpecialVarMap.TryGetValue(MoneyMark(s.Id),out var fact))return false;
                    var money=JArray.Parse(fact).ToObject<string[]>();
                    if(money==null||money.Length!=4||!int.TryParse(money[0],out var balance)||balance!=before.Money||
                        !int.TryParse(money[1],out var scale)||scale!=before.MoneyMultiplier||!int.TryParse(money[2],out var primary)||
                        primary!=ExpectedMoney(balance,scale,s.Amount)||!int.TryParse(money[3],out var final)||final!=after.Money)return false;
                    MoneyFacts[s.Id]=money;return true;
                case ExpeditionEffect.RaiseMaxHealth:return after.MaxHealth==checked(before.MaxHealth+s.Amount)&&!role.isDead;
                case ExpeditionEffect.GiveBlessing:
                case ExpeditionEffect.GiveOrigin:
                    var native=Plan.ForScript(row,s,before.Baseline,source);
                    if(!OpeningNativeRole.HasSeal(role,native))return false;
                    if(s.Kind==ExpeditionEffect.GiveBlessing)
                    {
                        var item=native.Blessings.Single();
                        return !before.Baseline.Blessings.Any(b=>b.Instance==item.Instance)&&
                            after.Baseline.Blessings.Any(b=>b.Definition==item.Definition&&b.Instance==item.Instance);
                    }
                    int i=Array.IndexOf(OpeningBaseline.Names,s.Definition);
                    return i>=0&&after.Baseline.OriginValues[i]>=before.Baseline.OriginValues[i]+native.OriginAdds[i];
                default:return false;
            }
        }
        internal static string CardDestination(ExpeditionEffect kind,int deck,int deckLimit,int reserve,int reserveLimit)=>
            deck<deckLimit?"deck":reserve<reserveLimit?"reserve":kind==ExpeditionEffect.GiveCards?ExpeditionDeferredCard.Pending:"";
        internal bool VerifyEnd(ExpeditionDecision row,string actor,JObject proof,ExpeditionCheckpoint? last)
        {
            if(Observed.Count!=Plan.Steps.Count||Plan.Steps.Count!=0&&(last?.Ordinal!=Plan.Steps.Count||last.Step!=Plan.Steps.Last().Id)||
                (string?)proof["operation"]!=row.Operation(actor)||(string?)proof["original"]!=row.OriginalRoles[actor]||
                (int?)proof["missing"]!=Plan.Missing||proof["steps"] is not JArray steps||steps.Count!=Plan.Steps.Count)return false;
            for(int i=0;i<steps.Count;i++)
            {
                var expected=Plan.Steps[i];var actual=steps[i];
                if((string?)actual["id"]!=expected.Id||(string?)actual["kind"]!=expected.Kind.ToString()||(string?)actual["definition"]!=expected.Definition||
                    (string?)actual["instance"]!=expected.Instance||(string?)actual["after"]!=Observed[i])return false;
                if(expected.Kind==ExpeditionEffect.GiveGold&&(!MoneyFacts.TryGetValue(expected.Id,out var expectedMoney)||
                    actual["actual"] is not JArray received||!received.Values<string>().SequenceEqual(expectedMoney)))return false;
                if(expected.Kind is ExpeditionEffect.GiveCards or ExpeditionEffect.GivePackCard)
                {
                    if(actual["actual"] is not JArray destination||destination.Count!=1)return false;
                    string? delivered=(string?)destination[0];
                    if(delivered=="native-capacity")
                    {
                        // A saved recipient may predate the host checkpoint.
                        // The old overflow receipt can never stand in for an actual card.
                        if(expected.Kind!=ExpeditionEffect.GiveCards)return false;
                        if(expected.Native.Length==0)expected.Native=new[]{ExpeditionDeferredCard.Pending};
                        delivered=ExpeditionDeferredCard.Pending;
                    }
                    if(expected.Native.Length==0)
                    {
                        // Checkpoints saved before the destination was included in the host plan.
                        if(delivered!="deck"&&delivered!="reserve")return false;
                    }
                    else if(expected.Native.Length!=1||expected.Native[0]!=delivered)return false;
                }
            }
            return true;
        }
    }
}
