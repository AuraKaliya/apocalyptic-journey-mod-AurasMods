using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Difficulties;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Cards;
using HarmonyLib;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class HardPlayer
    {
        internal ScopeRef Battle;
        internal FightManager Fight=null!;
        internal object Epoch=null!;
        internal FightUI Page=null!;
        internal FightPlayer Player=null!;
        internal StatusManager Body=null!;
        internal RoleTable Role=null!;
        internal string Room="";
        internal long Membership;
        internal readonly HashSet<Fight_PlayerTurn> Started=new();
        internal readonly List<HardBurn> Pending=new();
        internal long Round;
        internal int Energy,RequestedEnergy;
        internal bool PricesReady;
        internal CardCostContribution[] Prices=Array.Empty<CardCostContribution>();
    }
    private sealed class HardBurn
    {
        internal Fight_PlayerTurn Moment=null!;
        internal FightUI Page=null!;
        internal long Number;
        internal KeyValuePair<string,CardZone>[] Pool=Array.Empty<KeyValuePair<string,CardZone>>();
        internal HardEntry[] Rules=Array.Empty<HardEntry>();
    }
    private sealed class HardTurn
    {
        internal HardPlayer Seat=null!;
        internal Fight_PlayerTurn Turn=null!;
        internal FightUI Page=null!;
    }
    [ThreadStatic] private static HardTurn? openingPersonalTurn, executingPersonalTurn;
    private readonly Dictionary<ScopeRef,HardPlayer> personalDifficulties=new();
    private static bool PersonalRule(DifficultyMoment m)=>m==DifficultyMoment.BurnCardEveryPersonalTurns||
        m==DifficultyMoment.CardCostAddition||m==DifficultyMoment.BattleEnergyMaximum;
    private HardPlayer? PersonalHardSeat()
    {
        if(!scopes.ProfileReady||cards.Current is not ScopeRef scope||!scopes.IsLive(scope)||gazeRules.Count==0&&!hardRules.Values.Any(e=>PersonalRule(e.Rule.Moment)))return null;
        var fight=FightManager.Instance;var player=FightPlayer.Instance;var role=RoleTable.Instance;
        var page=UIManager.Instance?.GetUI<FightUI>("FightUI");
        if(fight==null||fight.IsFake||fight.fightType==FightType.None||fight.fightType==FightType.Win||fight.fightType==FightType.Escape||fight.fightType==FightType.Loss||
            page==null||player?.Status is not StatusManager body||role==null||role.Id!=scopes.LocalPlayer.Id||body.InstanceId!=role.Id||!Living(fight,body))return null;
        var room=network.CurrentMembership;
        if(personalDifficulties.TryGetValue(scope,out var old))
        {
            if(OriginalSeat(old))
            {
                if(old.Room!=room.RoomId||old.Membership!=room.Generation)
                {old.PricesReady=false;old.Pending.Clear();old.Room=room.RoomId;old.Membership=room.Generation;}
                old.Page=page;return old;
            }
            DropPersonalDifficulties(scope);
        }
        var seat=new HardPlayer{Battle=scope,Fight=fight,Epoch=fight.TempVarsMap,Page=page,Player=player,Body=body,Role=role,Room=room.RoomId,Membership=room.Generation};
        personalDifficulties[scope]=seat;return seat;
    }
    private bool OriginalSeat(HardPlayer seat)=>scopes.IsLive(seat.Battle)&&cards.Current.Equals(seat.Battle)&&
        ReferenceEquals(FightManager.Instance,seat.Fight)&&!seat.Fight.IsFake&&ReferenceEquals(seat.Fight.TempVarsMap,seat.Epoch)&&
        ReferenceEquals(seat.Role,RoleTable.Instance)&&
        seat.Role.Id==scopes.LocalPlayer.Id&&ReferenceEquals(FightPlayer.Instance,seat.Player)&&ReferenceEquals(seat.Player.Status,seat.Body)&&Living(seat.Fight,seat.Body);
    private void AttachPersonalDifficulties(Harmony h)
    {
        cards.OriginalPricesAvailable=DifficultyQuoteReady;
        h.Patch(AccessTools.Method(typeof(Fight_PlayerTurn),"$Rougamo_Init"),
            prefix: new HarmonyMethod(typeof(PersonalTurnPatch), nameof(PersonalTurnPatch.Open)),
            finalizer: new HarmonyMethod(typeof(PersonalTurnPatch), nameof(PersonalTurnPatch.Close)));
        h.Patch(AccessTools.Method(typeof(UIManager),nameof(UIManager.ShowTip),new[]{typeof(string),typeof(Action)}),
            prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(OwnHardTurnTip)));
    }
    // Harmony stores __state per declaring type. Holder round conversion also patches this method.
    private static class PersonalTurnPatch
    {
        internal static void Open(Fight_PlayerTurn __instance, out HardTurn? __state)
        {
            __state = openingPersonalTurn;
            openingPersonalTurn = null;
            var service = CareerScriptBridge.Current;
            if (service?.PersonalHardSeat() is not HardPlayer seat ||
                !ReferenceEquals(NativeTurn.GetValue(seat.Fight), __instance) || FightUI.IsReset) return;
            openingPersonalTurn = new HardTurn { Seat = seat, Turn = __instance, Page = seat.Page };
            service.UpdateHardPrices(seat);
        }

        internal static void Close(HardTurn? __state) => openingPersonalTurn = __state;
    }

    private static void OwnHardTurnTip(ref Action? __1)
    {
        if(openingPersonalTurn is not HardTurn w||__1 is not Action original)return;
        openingPersonalTurn=null;
        __1=()=>{
            var previous=executingPersonalTurn;executingPersonalTurn=w;
            try{original();}finally{executingPersonalTurn=previous;}
        };
    }
    internal Action? BeginDifficultyRound(string signal,bool fromNetwork)
    {
        var w=executingPersonalTurn;
        if(fromNetwork||w==null||signal!="StartRound"+w.Seat.Body.InstanceId||!OriginalSeat(w.Seat)||!ReferenceEquals(w.Page,UIManager.Instance?.GetUI<FightUI>("FightUI"))||w.Seat.Fight.fightType!=FightType.Player||
            !ReferenceEquals(NativeTurn.GetValue(w.Seat.Fight),w.Turn)||w.Seat.Body.state!=IStatusManager.State.Default||!w.Seat.Started.Add(w.Turn))return null;
        var seat=w.Seat;long number=++seat.Round;
        BeginGazeTurn(seat,w.Turn);
        var rule=hardRules.Values.Where(e=>e.Rule.Moment==DifficultyMoment.BurnCardEveryPersonalTurns&&number%e.Rule.Amount==0)
            .OrderBy(e=>e.Provider,StringComparer.Ordinal).ThenBy(e=>e.Rule.LocalId,StringComparer.Ordinal).ToArray();
        if(rule.Length==0||cards.Source is not NativeCombatCards native)return null;
        var pool=native.Read(scopes.LocalPlayer).Cards.Where(c=>c.Zone==CardZone.Hand||c.Zone==CardZone.DrawPile||c.Zone==CardZone.Discard)
            .Select(c=>new KeyValuePair<string,CardZone>(c.Id,c.Zone)).ToArray();
        if(pool.Length==0)return null;
        var burn=new HardBurn{Moment=w.Turn,Page=w.Page,Number=number,Pool=pool,Rules=rule};
        return ()=>{seat.Pending.Add(burn);FinishHardBurns(seat);};
    }
    private void FinishHardBurns(HardPlayer seat)
    {
        foreach(var burn in seat.Pending.ToArray())
        {
            if(!OriginalSeat(seat)||!ReferenceEquals(burn.Page,UIManager.Instance?.GetUI<FightUI>("FightUI"))||
                !ReferenceEquals(NativeTurn.GetValue(seat.Fight),burn.Moment)||cards.Source is not NativeCombatCards native)
            {seat.Pending.Remove(burn);Diag.For(log, "difficulty.burn-unverified")?.Write(("turn", burn.Number), ("reason", "original-turn-ended"));continue;}
            var selected=CurrentDifficulties(seat.Battle);if(selected==null)continue;
            seat.Pending.Remove(burn);var pool=burn.Pool.ToList();
            foreach(var rule in burn.Rules)
            {
                int count=HardCopies(rule.Rule,selected);
                while(count-->0&&pool.Count>0)
                {
                    int index=UnityEngine.Random.Range(0,pool.Count);var target=pool[index];pool.RemoveAt(index);
                    bool done=native.BurnEncounterCard(target.Key,target.Value);
                    Diag.For(log, "difficulty.turn-burn")?.Write(
                        ("hard", rule.Rule.NativeDifficulty), ("player", seat.Role.Id), ("turn", burn.Number),
                        ("instance", target.Key), ("original", target.Value), ("applied", done));
                }
            }
        }
    }
    private static int HardCopies(DifficultyRule rule,Dictionary<string,int> selected)
    {
        if(!selected.TryGetValue(rule.NativeDifficulty,out int count)||count<1)return 0;
        var row=GameConfigManager.Instance?.GetOne(DataType.Hard,rule.NativeDifficulty);
        return row!=null&&row.TryGetValue("MaxCount",out var cap)&&int.TryParse(cap,out int maximum)&&count<=maximum?count:0;
    }
    private void UpdateHardPrices(HardPlayer seat)
    {
        var selected=CurrentDifficulties(seat.Battle);
        if(selected==null)
        {
            seat.PricesReady=false;
            bool hadPrices=seat.Prices.Length!=0;seat.Prices=Array.Empty<CardCostContribution>();
            if(!hardRules.Values.Any(r=>r.Rule.Moment==DifficultyMoment.BattleEnergyMaximum))SetHardEnergy(seat,0);
            if(hadPrices)cards.Source?.RefreshCosts();
            return;
        }
        var prices=new List<CardCostContribution>();long energy=0;
        foreach(var entry in hardRules.Values.Where(r=>r.Rule.Moment==DifficultyMoment.CardCostAddition||r.Rule.Moment==DifficultyMoment.BattleEnergyMaximum)
            .OrderBy(r=>r.Provider,StringComparer.Ordinal).ThenBy(r=>r.Rule.LocalId,StringComparer.Ordinal))
        {
            int amount=(int)Math.Min(int.MaxValue,(long)HardCopies(entry.Rule,selected)*entry.Rule.Amount);if(amount==0)continue;
            if(entry.Rule.Moment==DifficultyMoment.BattleEnergyMaximum)energy=Math.Min(int.MaxValue,energy+amount);
            else prices.Add(new CardCostContribution(entry.Provider,new CostModifierSpec("Hard."+entry.Rule.LocalId,CostLifetime.Battle,CostTarget.Both,add:amount),entry.Revision));
        }
        seat.PricesReady=true;
        bool changed=!prices.Select(x=>(x.Provider,x.Spec.LocalId,x.Spec.Add,x.Revision.Value))
            .SequenceEqual(seat.Prices.Select(x=>(x.Provider,x.Spec.LocalId,x.Spec.Add,x.Revision.Value)));
        if(changed)seat.Prices=prices.ToArray();
        SetHardEnergy(seat,(int)energy);
        if(changed)cards.Source?.RefreshCosts();
    }
    private static void SetHardEnergy(HardPlayer seat,int energy)
    {
        if(seat.RequestedEnergy==energy)return;
        int before=seat.Player.MaxPowerCount;
        long desired=(long)before+energy-seat.Energy;
        try{seat.Player.MaxPowerCount=(int)Math.Max(0,Math.Min(int.MaxValue,desired));}
        finally
        {
            seat.Energy=Math.Max(0,seat.Energy+(seat.Player.MaxPowerCount-before));seat.RequestedEnergy=energy;
            if(seat.Player.CurPowerCount<0)seat.Player.CurPowerCount=0;
        }
    }
    private void RefreshHardPlayerRules()
    {
        foreach(var seat in personalDifficulties.Values.ToArray())
        {
            if(!OriginalSeat(seat)){seat.PricesReady=false;continue;}
            try{UpdateHardPrices(seat);}
            catch(Exception e){seat.PricesReady=false;Diag.For(log, "difficulty.price-unavailable")?.Write(("reason", e.GetType().Name));}
        }
    }
    private bool DifficultyQuoteReady(ScopeRef scope)
    {
        if(!GazePriceReady(scope))return false;
        if(!hardRules.Values.Any(r=>r.Rule.Moment==DifficultyMoment.CardCostAddition)||FightManager.Instance==null||
            FightManager.Instance.IsFake||!scopes.IsLive(scope)||!cards.Current.Equals(scope))return true;
        var room=network.CurrentMembership;
        return personalDifficulties.TryGetValue(scope,out var seat)&&OriginalSeat(seat)&&seat.PricesReady&&seat.Room==room.RoomId&&seat.Membership==room.Generation;
    }
    private void AddDifficultyPrices(CardCostQuote quote,List<CardCostContribution> result)
    {
        if(personalDifficulties.TryGetValue(quote.Battle,out var seat)&&seat.PricesReady&&OriginalSeat(seat)&&seat.Prices.Length>0&&
            hardRules.Values.Any(r=>r.Rule.Moment==DifficultyMoment.CardCostAddition))result.AddRange(seat.Prices);
    }
    private void TickPersonalDifficulties()
    {
        var seat=PersonalHardSeat();
        if(seat==null)
        {
            foreach(var prior in personalDifficulties.Values.ToArray())
                if(!hardRules.Values.Any(e=>PersonalRule(e.Rule.Moment)))DropPersonalDifficulties(prior.Battle);
            return;
        }
        UpdateHardPrices(seat);
        if(seat.Pending.Count!=0)FinishHardBurns(seat);
    }
    private void DropPersonalDifficulties(ScopeRef scope)
    {
        if(!personalDifficulties.TryGetValue(scope,out var seat))return;
        personalDifficulties.Remove(scope);seat.Pending.Clear();
        if(seat.Energy>0&&ReferenceEquals(seat.Player,FightPlayer.Instance)&&ReferenceEquals(seat.Player.Status,seat.Body)&&ReferenceEquals(seat.Fight.TempVarsMap,seat.Epoch))
        {seat.Player.MaxPowerCount=Math.Max(0,seat.Player.MaxPowerCount-seat.Energy);if(seat.Player.CurPowerCount<0)seat.Player.CurPowerCount=0;}
        if(seat.Prices.Length>0)cards.Source?.RefreshCosts();
    }
}
