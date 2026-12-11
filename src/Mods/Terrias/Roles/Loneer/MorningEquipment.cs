using System;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;

namespace Terrias.Roles;

internal sealed partial class LoneerMorning
{
    private static readonly string[][] StartingCurses={
        new[]{"cursecard_11"},new[]{"cursecard_2"},new[]{"cursecard_6"},new[]{"cursecard_10"},
        new[]{"cursecard_7","Terrias_cursecard_abyss_deficit"},new[]{"cursecard_5"},new[]{"cursecard_8"}};
    private static void EquipmentStart(ICareerBoardTurn t)
    {
        for(int i=0;i<Blessings.Length;i++)if(t.OwnsBlessing(Row+Blessings[i]))
            foreach(string id in StartingCurses[i])if(t.CardInfo(id)!=null)t.Give(id,CardZone.Discard);
        if(t.OwnsRelic(Row+"loneer_star_stone_pouch"))RefillRelicPouch(t);
    }
    private static void EquipmentRound(ICareerBoardTurn t)
    {
        if(t.OwnsBlessing(Row+"dream_talker"))t.AddBuff("buff_evergreen",1);
        if(t.OwnsBlessing(Row+"delirious_talker"))t.AddBuff("buff_keenedge",2);
        if(t.OwnsBlessing(Row+"forgotten_one"))t.AddBuff(Pick(t,"ForgottenBlessing",new[]{"buff_keenedge","buff_resilient"}),2);
        if(t.OwnsBlessing(Row+"wisher"))t.AddBuff(Vow,2);
        if(t.OwnsBlessing(Row+"unspeakable_one")){t.ChangeHealth(-3);t.ChangeEnergy(1);}
        if(t.OwnsBlessing(Row+"withered_one")&&t.Health<t.MaxHealth)t.Heal(Math.Max(1,(t.MaxHealth-t.Health)/100));
        if(t.OwnsBlessing(Row+"blind_one"))t.Draw(1);
        if(t.OwnsRelic(Row+"dim_star_stone"))t.GrantRandomPositiveBuff(1);
    }
    private static void EquipmentEnd(ICareerBoardTurn t)
    {
        if(!t.OwnsRelic(Row+"black_sun_cross")||t.Health>=t.MaxHealth||t.Buff(Vow)<=0)return;
        int recovery=(int)Math.Min(t.MaxHealth-t.Health,Math.Max(1L,(long)t.MaxHealth*t.Buff(Vow)/100));t.Heal(recovery);
    }
    private static void EquipmentAction(ICareerBoardTurn t)
    {
        if(!t.OwnsRelic(Row+"timeless_clock"))return;
        int times=t.ReadBattleValue("ClockActions")+1;t.SetBattleValue("ClockActions",times);
        if(times%3!=0)return;
        var eligible=t.Cards().Where(c=>c.Zone==CardZone.Hand&&t.GetPrice(c.InstanceId).Debit>0&&t.ReadBattleValue("Free/"+c.InstanceId)==0).ToArray();
        if(eligible.Length==0)return;
        string id=Pick(t,"TimelessClock",eligible.Select(c=>c.InstanceId));t.SetBattleValue("Free/"+id,1);
        t.ModifyCost(new CostModifierSpec("Morning.Clock."+id,CostLifetime.Battle,CostTarget.Both,CostSelector.BattleInstance,id,fixedValue:0,priority:200));
    }
    private static void EquipmentBuff(ICareerBoardTurn t)
    {
        if(!t.SettledOnEnemy||t.SettledPolarity!=CareerBuffPolarity.Negative||!t.OwnsRelic(Row+"fox_woman_harp"))return;
        int count=t.ReadBattleValue("Harp")+1;t.SetBattleValue("Harp",count%2);
        if(count<2)return;var own=t.NegativeBuffs();if(own.Count>0)t.RemoveBuff(Pick(t,"FoxHarp",own));
    }
}
