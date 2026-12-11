using System;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;

namespace Terrias.Roles;

internal sealed partial class LoneerMorning
{
    private static CombatCardView[] Curses(ICareerBoardTurn t,bool hand)=>t.Cards().Where(c=>
        (c.Zone==CardZone.Hand||!hand&&(c.Zone==CardZone.DrawPile||c.Zone==CardZone.Discard))&&
        (c.Tags.Contains("Curse")||t.CardInfo(c.NativeId)?.Tags.Contains("Curse")==true)).ToArray();
    private static Func<CombatCardView,bool> HandCurses(ICareerBoardTurn t)
    {
        var definitions=t.Cards().Where(c=>c.Zone==CardZone.Hand).Select(c=>c.NativeId).Distinct(StringComparer.Ordinal)
            .Where(id=>t.CardInfo(id)?.Tags.Contains("Curse")==true).ToHashSet(StringComparer.Ordinal);
        return c=>c.Zone==CardZone.Hand&&(c.Tags.Contains("Curse")||definitions.Contains(c.NativeId));
    }
    private void CurseCard(ICareerBoardTurn t,string id)
    {
        switch(id)
        {
            case "reverse_formula":
                SelectCards(t,"逆转术式 · 选择诅咒",HandCurses(t),int.MaxValue,true,(next,chosen)=>
                {
                    foreach(var card in chosen)if(next.Burn(card.InstanceId))Reversal(next,card.NativeId);
                });break;
            case "morning_star_afterglow":
                int ashes=Curses(t,false).Count(c=>t.Burn(c.InstanceId));if(ashes>0){t.AddBuff(Vow,ashes);Starlight(t,ashes);}break;
            case "omen_transfer":
                SelectCards(t,"恶兆转移 · 选择一张诅咒",HandCurses(t),1,false,(next,chosen)=>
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
                int before=t.Health;if(before<2)break;t.ChangeHealth(-(before/2));
                int count=(int)Math.Min(7,(long)Math.Max(0,before-t.Health)*100/Math.Max(1L,(long)t.MaxHealth*7));
                var pool=t.Definitions("Curse").Select(c=>c.Id).ToArray();
                for(int i=0;i<count&&pool.Length>0&&t.Health>0;i++){t.Give(Pick(t,"Elegy",pool));Starlight(t,2);}
                break;
        }
    }
    private void Reversal(ICareerBoardTurn t,string id)
    {
        int tier=Math.Clamp(t.CardInfo(id)?.Rarity??1,1,4),twice=tier*2;
        string key=id.StartsWith("Terrias_cursecard_",StringComparison.Ordinal)?id.Substring("Terrias_cursecard_".Length):Short(id);
        switch(key)
        {
            case "cursecard_1":case "cursecard_5":t.AddBuff("buff_resilient",twice);break;
            case "cursecard_2":case "cursecard_6":Starlight(t,twice);break;
            case "cursecard_3":case "cursecard_8":t.AddBuff("buff_keenedge",twice);break;
            case "cursecard_4":if(t.Buff("buff_impregnable")<8)t.AddBuff("buff_impregnable",1);break;
            case "cursecard_7":case "cursecard_10":case "cursecard_12":case "abyss_life_theft":t.AddBuff("buff_evergreen",twice);break;
            case "cursecard_9":case "abyss_deficit":t.ChangeEnergy(1);break;
            case "cursecard_11":t.AddBuff(Vow,2);Starlight(t,2);break;
            case "cursecard_13":case "cursecard_15":t.AddBuff("buff_extraordinary",tier*10);break;
            case "cursecard_14":t.AddBuff("buff_rebirth",30);break;
            default:t.AddBuff(Vow,tier);Starlight(t,tier);break;
        }
    }
}
