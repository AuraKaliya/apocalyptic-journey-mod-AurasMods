using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;

namespace Terrias.Roles;

internal sealed partial class LoneerMorning
{
    private static CombatCardView[] Curses(ICareerBoardTurn t,bool hand)=>t.Cards().Where(c=>
        (c.Zone==CardZone.Hand||!hand&&(c.Zone==CardZone.DrawPile||c.Zone==CardZone.Discard))&&
        (c.Tags.Contains("Curse")||t.CardInfo(c.NativeId)?.Tags.Contains("Curse")==true)).ToArray();
    private static Func<CombatCardView,bool> HandCurses(ICareerBoardTurn t,IReadOnlyList<CombatCardView> cards)
    {
        var definitions=cards.Where(c=>c.Zone==CardZone.Hand).Select(c=>c.NativeId).Distinct(StringComparer.Ordinal)
            .Where(id=>t.CardInfo(id)?.Tags.Contains("Curse")==true).ToHashSet(StringComparer.Ordinal);
        return c=>c.Zone==CardZone.Hand&&!c.Tags.Contains("Froze")&&(c.Tags.Contains("Curse")||definitions.Contains(c.NativeId));
    }
    private static bool HasSelectableCurse(ICareerBoardTurn t)
    {
        var cards=t.Cards();
        return cards.Any(HandCurses(t,cards));
    }
    private void CurseCard(ICareerBoardTurn t,string id)
    {
        switch(id)
        {
            case "reverse_formula":
                ReverseCurses(t);break;
            case "morning_star_afterglow":
                int ashes=Curses(t,false).Count(c=>t.Burn(c.InstanceId));if(ashes>0){t.AddBuff(Vow,ashes);Starlight(t,ashes);}break;
            case "omen_transfer":
                SelectCards(t,"恶兆转移 · 选择一张诅咒",HandCurses(t,t.Cards()),1,false,(next,chosen)=>
                {
                    if(chosen.Count!=1||!next.Burn(chosen[0].InstanceId))return;
                    next.AddBuff("buff_weak",2,CareerTargets.Selected);next.AddBuff("buff_vulnerability",2,CareerTargets.Selected);
                },true);break;
            case "all_beings_aspect":
                var missing=Blessings.Select(s=>Row+s).Where(s=>!t.OwnsBlessing(s)).ToArray();
                if(missing.Length==0)t.AddBuff(Vow,5);
                else {string blessing=Pick(t,"MissingBlessing",missing);if(!t.GiveBlessing(blessing))t.Notice("祝福未能写入原玩家收藏。");}
                break;
            case "all_beings_wish":t.AddBuff(Vow,Blessings.Count(s=>t.OwnsBlessing(Row+s)));break;
            case "all_beings_ferry":
                int burned=Curses(t,true).Count(c=>t.Burn(c.InstanceId));if(burned>0){t.Draw(burned);t.ChangeEnergy(burned);}break;
            case "morning_star_elegy":
                Elegy(t);break;
        }
    }
    // Native overflow retains the generated original in the draw pile. A registered policy may retain it in discard.
    // An ambiguous receipt neither advances a sequence nor awards a failed-grant substitute.
    private static bool? ObtainedCard(HandEntryLine line)=>line.Outcome switch
    {
        HandOutcome.Entered or HandOutcome.Replaced when line.InstanceId!=null&&line.Destination==CardZone.Hand=>true,
        HandOutcome.Routed when line.InstanceId!=null&&line.Destination is CardZone.DrawPile or CardZone.Discard=>true,
        HandOutcome.NotGenerated or HandOutcome.Rejected or HandOutcome.Cancelled or HandOutcome.Removed or HandOutcome.Kept=>false,
        _=>null
    };

    private static string[] ElegyPool(ICareerBoardTurn t)
    {
        var pool=t.Definitions("Curse").Select(c=>c.Id).Where(id=>!string.IsNullOrWhiteSpace(id)&&!id.StartsWith("*",StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal).ToArray();
        if(pool.Length!=0)return pool;
        return Enumerable.Range(1,15).Select(i=>"cursecard_"+i)
            .Concat(new[]{"Terrias_cursecard_abyss_life_theft","Terrias_cursecard_abyss_deficit"})
            .Where(id=>t.CardInfo(id)!=null).ToArray();
    }

    private void Elegy(ICareerBoardTurn t)
    {
        int before=t.Health;
        if(before<2)return;
        t.ChangeHealth(-(before/2));
        int after=t.Health;
        int maximum=t.MaxHealth;
        if(after<=0||maximum<=0)return;
        int count=(int)Math.Min(7,Math.Max(0L,(long)before-after)*100/((long)maximum*7));
        if(count==0)return;
        var pool=ElegyPool(t);
        if(pool.Length==0)return;
        void Grant(ICareerBoardTurn next,int index)
        {
            if(index>=count||next.Health<=0||next is not ICareerHandEntryTurn hand)return;
            string definition=Pick(next,"Elegy."+index,pool);
            hand.GenerateToHand(definition,null,(original,line)=>
            {
                if(ObtainedCard(line)!=true)return;
                Starlight(original,2);
                Grant(original,index+1);
            });
        }
        Grant(t,0);
    }

    private void ReverseCurses(ICareerBoardTurn t)
    {
        if(t is not ICareerHandEntryTurn)return;
        var cards=t.Cards();
        var eligible=HandCurses(t,cards);
        var original=cards.Where(eligible).OrderBy(c=>c.Position).ToArray();
        SelectCards(t,"逆转术式 · 选择诅咒",eligible,int.MaxValue,true,(next,chosen)=>
        {
            var selected=chosen.Select(c=>c.InstanceId).ToHashSet(StringComparer.Ordinal);
            var rewards=new ReversalRewards();
            var hand=(ICareerHandEntryTurn)next;
            foreach(var card in original)
            {
                if(selected.Contains(card.InstanceId)&&hand.TryBurnHandCard(card.InstanceId,card.NativeId,eligible,out int rarity))
                    rewards.Add(card.NativeId,rarity);
            }
            rewards.Apply(next,this);
        });
    }

    private sealed class ReversalRewards
    {
        private int resilient,starlight,keenEdge,impregnable,evergreen,energy,vow,extraordinary,rebirth;
        private static readonly string[] CurseTablePrefixes={Row,"Terrias_cursecard_","SunExp_sunexp_","SunExp_cursecard_"};

        internal void Add(string definition,int rarity)
        {
            int tier=Math.Clamp(rarity,1,4);
            string key=definition.Trim().TrimStart('*');
            foreach(var prefix in CurseTablePrefixes)
                if(key.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)){key=key.Substring(prefix.Length).TrimStart('*');break;}
            switch(key.ToLowerInvariant())
            {
                case "cursecard_1":case "cursecard_5":resilient+=2*tier;break;
                case "cursecard_2":case "cursecard_6":starlight+=2*tier;break;
                case "cursecard_3":case "cursecard_8":keenEdge+=2*tier;break;
                case "cursecard_4":impregnable++;break;
                case "cursecard_7":case "cursecard_10":case "cursecard_12":case "abyss_life_theft":evergreen+=2*tier;break;
                case "cursecard_9":case "abyss_deficit":energy++;break;
                case "cursecard_11":vow+=2;starlight+=2;break;
                case "cursecard_13":case "cursecard_15":extraordinary+=10*tier;break;
                case "cursecard_14":rebirth+=30;break;
                default:vow+=tier;starlight+=tier;break;
            }
        }

        internal void Apply(ICareerBoardTurn t,LoneerMorning morning)
        {
            void Give(string buff,int amount){if(amount>0)t.AddBuff(buff,amount);}
            Give("buff_resilient",resilient);
            Give("buff_keenedge",keenEdge);
            Give("buff_evergreen",evergreen);
            Give("buff_extraordinary",extraordinary);
            Give("buff_rebirth",rebirth);
            if(impregnable>0)Give("buff_impregnable",Math.Min(impregnable,8-t.Buff("buff_impregnable")));
            Give(Vow,vow);
            if(energy>0)t.ChangeEnergy(energy);
            if(starlight>0)morning.Starlight(t,starlight);
        }
    }
}
