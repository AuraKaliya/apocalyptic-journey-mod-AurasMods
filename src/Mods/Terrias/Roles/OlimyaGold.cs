using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Roles;

internal static partial class OlimyaGold
{
    private const string Row="Terrias_terrias_",Career="Terrias_olimya_olimya",Touch=Career+"_golden_touch";
    private const string Mark=Row+"olimya_goldenized",False=Row+"false_gold",Tag="黄金梦";
    private static readonly string[] Deck={"gilded_butterfly","wager","fortune_throw","display_wealth","blank_check","golden_dreamland"};
    private static readonly string[] Due={Row+"debt_due_1",Row+"debt_due_2",Row+"debt_due_3"};
    private static readonly string[] Tiers={Row+"golden_potential_zero",Row+"golden_potential_k",Row+"golden_potential_m",Row+"golden_potential_b"};

    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
    {
        var catalog=session.GetService<IContentApi>();if(!catalog.IsSuccess)return Result<Unit>.Failure(catalog.Error);
        var career=session.GetService<ICareerRuleApi>();if(!career.IsSuccess)return Result<Unit>.Failure(career.Error);
        var entries=new List<(ContentKind Kind,string File,string Id)>{
            (ContentKind.Career,"olimya","olimya"),(ContentKind.Role,"olimya","olimya"),
            (ContentKind.Card,"olimya","olimya_golden_touch"),(ContentKind.CardPack,"terrias","cardpack_false_gold_dream"),
            (ContentKind.Enchantment,"terrias","gold_dream_keyword")};
        var statuses=new[]{Mark,False}.Concat(Due).Concat(Tiers).ToArray();
        entries.AddRange(Deck.Select(id=>(ContentKind.Card,"terrias",id)));
        entries.AddRange(statuses.Select(id=>(ContentKind.Buff,"terrias",id.Substring(Row.Length))));
        foreach(var item in entries)
        {
            var result=catalog.Value.RegisterContent(new ContentDefinition("Gold."+item.Kind+"."+item.Id,item.Kind,packageRow:new NativeTableRow(item.File,item.Id)));
            if(result.IsSuccess)continue;
            if(result.Error.Code==CoreErrorCode.SourceUnavailable)
            {
                var current=catalog.Value.GetCardTable(new ContentQuery(runtime,ContentKind.Card));
                if(current.IsSuccess&&current.Value.Rows.Count==0)break;
            }
            return Result<Unit>.Failure(result.Error);
        }
        var rules=career.Value.Register(new CareerRule(Career,"1",new[]{Touch},Deck.Select(s=>Row+s),statuses,Array.Empty<string>())
            .WithAutomaticTurns(Handle),Handle);
        if(!rules.IsSuccess)return Result<Unit>.Failure(rules.Error);
        return RegisterRoleRules(session);
    }

    private static Result<Unit> RegisterRoleRules(ICoreSession session)
    {
        var api=session.GetService<ICareerReactionApi>();if(!api.IsSuccess)return Result<Unit>.Failure(api.Error);
        CareerReaction[] definitions={
            new WalletRebate(Career,"Income","1",WalletDirection.Income,1,2,"TerriasOlimyaIncomeRemainder"),
            new WalletRebate(Career,"Spending","1",WalletDirection.Spending,1,2,"TerriasOlimyaSpendingRemainder"),
            new DamageDividend(Career,"Dreamweaver","1",DamageReceiver.InjuredCareer,DamageMeasure.HealthLost,DamageBenefit.Shield),
            new DamageDividend(Career,"GoldenIncome","1",DamageReceiver.OwnerHittingMarkedTarget,DamageMeasure.Both,DamageBenefit.AdventureGold,Mark),
            new TargetedBuffSkill(Career,"GoldenTouch","1",Touch,Mark,1,3),
            new CareerGoldTrade(Career,"Wager","1",Row+"wager",50,true,walletDivisor:10),
            new CareerGoldTrade(Career,"FortuneThrow","1",Row+"fortune_throw",1000,true,creditStatus:False),
            new CareerGoldTrade(Career,"Exchange","1",Row+"golden_dreamland",0,false,balanceStatus:False,statusDivisor:2),
            new CareerGoldTrade(Career,"DebtDue","1",null,0,true,balanceStatus:Due[0],creditStatus:False,limitToWallet:true)
        };
        foreach(var definition in definitions)
        {
            var result=api.Value.Register(definition);
            if(!result.IsSuccess)return Result<Unit>.Failure(result.Error);
        }
        return Result<Unit>.Success(Unit.Value);
    }

    private static int Saturate(long value)=>(int)Math.Clamp(value,0L,int.MaxValue);
    private static int Interest(int value)=>Saturate(((long)Math.Max(0,value)+9)/10);
    private static int Stake(int gold)=>Saturate(50L+gold/10);
    private static void Handle(ICareerTurn callback)
    {
        if(callback is not ICareerTradeTurn turn)return;
        switch(turn.Moment)
        {
            case CareerMoment.Initialized:
                if(turn.HasCareer)turn.SetCooldown(Touch,0);
                break;
            case CareerMoment.Skill:
                if(turn.HasCareer&&turn.Definition==Touch&&turn.Cooldown(Touch)==0)
                {
                    var result=turn.UseTargetedSkill("GoldenTouch");
                    if(!result.IsSuccess)turn.Notice(result.Error.Message);
                }
                break;
            case CareerMoment.BattleOpened:
                if(turn.Cards().Any(c=>Deck.Any(key=>Row+key==c.NativeId)))turn.SetBattleValue("GoldDreamActive",1);
                break;
            case CareerMoment.RoundStarted:
                if(turn.HasCareer){turn.ClearShield();int remaining=turn.Cooldown(Touch);if(remaining>0)turn.SetCooldown(Touch,remaining-1);}
                break;
            case CareerMoment.RoundDrawn:
                if(turn.ReadBattleValue("GoldDreamActive")==1)SettleDebt(turn);
                break;
            case CareerMoment.CardPrepared:
                if(turn.Definition==Row+"wager"){int stake=Stake(turn.AdventureGold);turn.SetValueDisplay(stake);turn.SetUsable(turn.AdventureGold>=stake);}
                if(turn.Definition==Row+"fortune_throw"){turn.SetValueDisplay(Saturate((long)Ascension(turn)+1));turn.SetUsable((long)turn.Buff(False)+turn.AdventureGold>=1000);}
                break;
            case CareerMoment.Card:
                if(Deck.Any(id=>Row+id==turn.Definition)){turn.SetBattleValue("GoldDreamActive",1);Play(turn);}
                break;
            case CareerMoment.ActionResolved:
                if(turn.Definition!=Row+"wager"&&turn.CardTags.Contains(Tag)){turn.SetBattleValue("GoldDreamActive",1);Grow(turn);}
                break;
        }
    }

    private sealed class Debt
    {
        internal int Coins,First,Second,Third;
        internal int Total=>Saturate((long)First+Second+Third);
        internal Debt(ICareerTurn turn){Coins=turn.Buff(False);First=turn.Buff(Due[0]);Second=turn.Buff(Due[1]);Third=turn.Buff(Due[2]);}
        internal void Apply(ICareerTradeTurn turn)
        {
            First=Math.Max(0,First);
            Second=Math.Clamp(Second,0,int.MaxValue-First);
            Third=Math.Clamp(Third,0,int.MaxValue-First-Second);
            void Set(string id,int value){if(turn.Buff(id)!=value)turn.SetBuffLevel(id,value);}
            Set(False,Coins);Set(Due[0],First);Set(Due[1],Second);Set(Due[2],Third);
            turn.RefreshTradePreviews();
        }
    }

    private static void Grow(ICareerTradeTurn turn)
    {
        var debt=new Debt(turn);
        debt.Coins=Saturate((long)debt.Coins+Interest(debt.Coins));
        debt.Third=Saturate((long)debt.Third+Interest(debt.Total));
        debt.Apply(turn);
    }
    private static int DiscardOriginalHand(ICareerTradeTurn turn)
    {
        var physical=turn.Cards().Where(c=>c.Zone==CardZone.Hand).Select(c=>c.InstanceId).ToArray();
        return physical.Count(turn.DiscardHandCard);
    }
    private static void SettleDebt(ICareerTradeTurn turn)
    {
        var debt=new Debt(turn);
        if(debt.First==0&&debt.Second==0&&debt.Third==0)return;
        var hand=turn.Cards().Where(c=>c.Zone==CardZone.Hand).Select(c=>(c.InstanceId,Arrival:turn.HandArrival(c.InstanceId))).ToArray();
        var result=turn.SettleGold("DebtDue",(original,paid)=>
        {
            var current=new Debt(original);
            int reserved=Math.Min(paid.StatusCredit,debt.First);
            if(paid.StatusBalance!=debt.First||current.First<debt.First||current.Second<debt.Second||current.Third<debt.Third||current.Coins<reserved)
                throw new InvalidOperationException("原轮的借据或虚假金币已变化，保留待核。");
            current.Coins-=reserved;
            current.First=Saturate((long)current.First-debt.First+debt.Second);
            current.Second=Saturate((long)current.Second-debt.Second+debt.Third);
            current.Third-=debt.Third;current.Apply(original);
            if(debt.First-reserved<=-paid.Requested)return;
            if(!original.IsOriginalPlayerTurn){original.Notice("借据已结算，原回合已结束，本次弃牌与体力罚没已到期。");return;}
            foreach(var item in hand)
                if(original.HandArrival(item.InstanceId)==item.Arrival)original.DiscardHandCard(item.InstanceId);
            if(original.Energy>0)original.ChangeEnergy(-original.Energy);
        });
        if(!result.IsSuccess)turn.Notice(result.Error.Message);
    }
    private static int Ascension(ICareerTradeTurn turn)
    {
        var id=turn.OriginalCard;
        return id==null?0:turn.ReadBattleValue("FortuneThrow/"+id);
    }
    private static void TradeRejected(ICareerTradeTurn turn,string reason)
    {
        (turn as ICardEffectFeedback)?.ReportSkippedEffect("TradeRejected");
        turn.Notice(reason);
    }
    private static void Play(ICareerTradeTurn turn)
    {
        var debt=new Debt(turn);
        switch(turn.Definition)
        {
            case Row+"gilded_butterfly":
                foreach(var item in turn.Cards().Where(c=>c.Zone==CardZone.Hand).ToArray())turn.MarkCard(item.InstanceId,Tag);
                break;
            case Row+"wager":
                var wager=turn.SettleGold("Wager",(original,paid)=>
                {
                    var current=new Debt(original);
                    current.Coins=Saturate((long)current.Coins-paid.Requested);
                    current.Coins=Saturate((long)current.Coins+Interest(current.Coins));
                    current.Third=Saturate((long)current.Third+Interest(current.Total));current.Apply(original);
                });
                if(!wager.IsSuccess)TradeRejected(turn,wager.Error.Message);
                break;
            case Row+"fortune_throw":
                var target=turn.GetUnits(CareerTargets.Selected).FirstOrDefault();
                if(target==null||turn.OriginalCard==null||(long)debt.Coins+turn.AdventureGold<1000)
                {
                    (turn as ICardEffectFeedback)?.ReportSkippedEffect("FortuneUnavailable");
                    return;
                }

                var payment=turn.SettleGold("FortuneThrow",(original,paid)=>
                {
                    var current=new Debt(original);
                    int paper=1000+paid.Requested,ascension=Ascension(original);
                    if(current.Coins<paper)throw new InvalidOperationException("原投掷所需的虚假金币已变化，保留待核。");
                    current.Coins-=paper;current.Apply(original);
                    for(int i=0;i<6;i++)
                    {
                        int roll=original.RollCheckDie("Fortune."+i.ToString(CultureInfo.InvariantCulture));
                        int damage=Saturate((long)(Math.Max(0,roll)/10)*(ascension+1L));
                        if(damage>0)original.DamageUnit(target,damage,"True");
                    }
                    original.SetBattleValue("FortuneThrow/"+original.OriginalCard,Saturate(ascension+1L));
                });
                if(!payment.IsSuccess)TradeRejected(turn,payment.Error.Message);
                break;
            case Row+"display_wealth":
                int discarded=DiscardOriginalHand(turn);
                for(int i=0;i<discarded;i++)turn.Give(Row+"wager");
                break;
            case Row+"blank_check":
                long assets=(long)debt.Coins+turn.AdventureGold;
                int tier=assets>=1_000_000_000?3:assets>=1_000_000?2:assets>=1000?1:0;
                foreach(var id in Tiers)if(id!=Tiers[tier]&&turn.HasBuff(id))turn.RemoveBuff(id);
                if(!turn.HasBuff(Tiers[tier]))turn.AddBuff(Tiers[tier],1);
                if(tier==1){turn.Draw(3);turn.ChangeEnergy(1);}
                if(tier==2)turn.GainShield(1_000_000);
                if(tier==3)
                {
                    turn.AddBuff("buff_extraordinary",99999);turn.AddBuff("buff_keenedge",9999);turn.AddBuff("buff_resilient",9999);
                    turn.AddBuff("buff_impregnable",8);turn.AddBuff("buff_poised",999);turn.AddBuff("buff_evergreen",9999);
                }
                debt=new Debt(turn);debt.Coins=Saturate(debt.Coins+1000L);debt.Third=Saturate(debt.Third+2000L);debt.Apply(turn);
                break;
            case Row+"golden_dreamland":
                var exchange=turn.SettleGold("Exchange",(original,paid)=>
                {
                    var current=new Debt(original);
                    if(current.Coins<paid.StatusBalance)throw new InvalidOperationException("本次兑现所用的虚假金币已变化，保留待核。");
                    current.Coins-=paid.StatusBalance;current.First=current.Total;current.Second=0;current.Third=0;current.Apply(original);
                });
                if(!exchange.IsSuccess)TradeRejected(turn,exchange.Error.Message);
                break;
        }
    }
}
