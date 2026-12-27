using System;
using Aura.Core.Api.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Roles;

internal sealed partial class LoneerMorning
{
    private readonly IFamiliarTrainingApi training;
    private readonly ICombatNotationApi? notation;
    private readonly IModuleLogger? diagnostics;
    internal Aura.Core.Api.Capabilities.IBusinessCapabilities Capabilities { get; }
    private LoneerMorning(IFamiliarTrainingApi training,ICombatNotationApi? notation,ICoreSession session,Aura.Core.Api.Capabilities.IBusinessCapabilities feature)
    {
        Capabilities=feature;
        this.training=training;this.notation=notation;
        var registry=session.GetService<ILogEventRegistry>();
        var logger=session.GetService<IModuleLogger>();
        if(registry.IsSuccess && logger.IsSuccess && registry.Value.Register(new LogEventSpec(
            "score.progress","Terrias.Characters.Loneer",LogCategory.Business,LogLevel.Debug,
            new[]{new LogField("position",LogFieldType.Count),new LogField("progress",LogFieldType.Count),
                new LogField("completed",LogFieldType.Flag),new LogField("play",LogFieldType.Identifier)}).WithSystemAlias("洛奈尔")).IsSuccess)
            diagnostics=logger.Value;
    }
    internal const string Career="Terrias_loneer_loneer";
    private const string Row="Terrias_terrias_",Prayer=Career+"_morning_star_prayer",Pack=Row+"cardpack_morning_star_overture";
    private const string Light=Row+"starlight",Bless=Row+"star_blessing",Resonance=Row+"resonance",Score=Row+"star_score",
        Pouch=Row+"star_stone_pouch",Stage=Row+"star_stage",RelicPouch=Row+"relic_star_stone_pouch",
        WitchScore=Row+"witch_star_score",Seal="启明星",Guide="指引牌",Derived="衍生牌",Vow="buff_VowPower";
    internal const string Clock=Row+"miracle_clock";
    private static readonly string[] Regular={"star_map","blank_star_score","meter_rewrite","prewritten_measure","star_orbit_transpose","rest_mark","morning_star_stage","star_score_echo",
        "reverse_formula","morning_star_afterglow","omen_transfer","all_beings_aspect","all_beings_wish","all_beings_ferry","morning_star_elegy"};
    private static readonly string[] Overtures={"stellar_overture_start","stellar_overture_sustain","stellar_overture_turn","stellar_overture_close"};
    private static readonly string[] States={"star_stone_pouch","miracle_clock","starlight","star_blessing","star_score","resonance","star_stage","relic_star_stone_pouch"};
    private static readonly string[] Blessings={"dream_talker","delirious_talker","forgotten_one","wisher","unspeakable_one","withered_one","blind_one"};
    private static readonly string[] Relics={"black_sun_cross","timeless_clock","loneer_star_stone_pouch","fox_woman_harp","dim_star_stone"};
    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
    {
        var directory=session.GetService<Aura.Core.Api.Capabilities.IBusinessCapabilities>();
        if(!directory.IsSuccess)return Result<Unit>.Failure(directory.Error);
        var feature=directory.Value.CreateFeature();
        var published=PublishGuidance(feature);
        if(!published.IsSuccess)return published;
        var sdk=session.GetService<ICareerRuleApi>();if(!sdk.IsSuccess)return Result<Unit>.Failure(sdk.Error);
        var content=session.GetService<IContentApi>();if(!content.IsSuccess)return Result<Unit>.Failure(content.Error);
        var entries=new List<(ContentKind Kind,string File,string Id)>{(ContentKind.Career,"loneer","loneer"),(ContentKind.Role,"loneer","loneer"),
            (ContentKind.Card,"loneer","loneer_morning_star_prayer"),(ContentKind.CardPack,"terrias","cardpack_morning_star_overture"),
            (ContentKind.Card,"cursecard","abyss_deficit")};
        var allCards=Regular.Concat(Overtures).Concat(new[]{"witch_star_score"}).ToArray();
        entries.AddRange(allCards.Select(x=>(ContentKind.Card,"terrias",x)));entries.AddRange(States.Select(x=>(ContentKind.Buff,"terrias",x)));
        entries.AddRange(Blessings.Select(x=>(ContentKind.Blessing,"terrias",x)));entries.AddRange(Relics.Select(x=>(ContentKind.Relic,"terrias",x)));
        foreach(var e in entries)
        {
            var item=content.Value.RegisterContent(new ContentDefinition("Morning."+e.Kind+"."+e.Id,e.Kind,packageRow:new NativeTableRow(e.File,e.Id)));
            if(item.IsSuccess)continue;
            if(item.Error.Code==CoreErrorCode.SourceUnavailable)
            {var table=content.Value.GetCardTable(new ContentQuery(runtime,ContentKind.Card));if(table.IsSuccess&&table.Value.Rows.Count==0)break;}
            return Result<Unit>.Failure(item.Error);
        }
        var familiar=session.GetService<IFamiliarTrainingApi>();if(!familiar.IsSuccess)return Result<Unit>.Failure(familiar.Error);
        var presentation=session.GetService<IPresentationApi>();
        var owner=new LoneerMorning(familiar.Value,presentation.IsSuccess?presentation.Value as ICombatNotationApi:null,session,feature);
        var decl=new CareerRule(Career,"1",new[]{Prayer},allCards.Select(x=>Row+x),States.Append("star_clay_doll_trait").Select(x=>Row+x),new[]{Clock},Array.Empty<string>())
            .WithEquipment(Blessings.Concat(Relics).Select(x=>Row+x))
            .WithPaymentConfirmed().WithCardUseAccepted().WithStackCycle(Light,30)
            .WithAutomaticTurns(owner.AutomaticTurn);
        var registered=sdk.Value.Register(decl,owner.Callback);if(!registered.IsSuccess)return Result<Unit>.Failure(registered.Error);
        var board=session.GetService<ICareerBoardApi>();if(!board.IsSuccess)return Result<Unit>.Failure(board.Error);
        var party=board.Value.RegisterPartyCards(Career,"1",allCards.Select(x=>Row+x).ToArray(),PartyScore,Score);
        return party;
    }
    private static void Exact(ICareerBoardTurn t,string id,int n)
    {
        int before=t.Buff(id);if(n<=0){if(before>0)t.RemoveBuff(id);return;}
        if(before!=n)t.AddBuff(id,n-before);
    }
    private static string Short(string id)=>id.StartsWith(Row,StringComparison.Ordinal)?id.Substring(Row.Length):id;
    private static string Pick(ICareerBoardTurn t,string channel,IEnumerable<string> choices)=>t.DrawRandom(channel,choices.Distinct(StringComparer.Ordinal).Select(s=>new RandomCandidate(s)).ToArray());
    private void AutomaticTurn(ICareerBoardTurn turn)
    {
        if(turn.Moment==CareerMoment.Card){Play(turn,true);return;}
        if(turn.Moment==CareerMoment.CardPrepared){Callback(turn);return;}
        if(turn.Moment==CareerMoment.Skill&&turn.Definition==Prayer)UsePrayer(turn);
        if(turn.Moment is CareerMoment.RoundStarted or CareerMoment.RoundDrawn or CareerMoment.RoundEnded or CareerMoment.Initialized or CareerMoment.FormFirstEntered or
            CareerMoment.BuffChanged or CareerMoment.BuffApplied or CareerMoment.BuffCleared or CareerMoment.ActionStarted or CareerMoment.ActionResolved)Callback(turn);
        if(turn.Moment==CareerMoment.StackGained&&turn.Definition==Light&&turn is ICareerStackGainTurn {StackGain:{} gain})
        {
            int blessings=(int)(gain.Total/10-gain.Before/10);
            if(blessings>0)turn.AddBuff(Bless,blessings);
            for(int i=0;i<gain.Cycles;i++)turn.Give(NoteCard('C'));
        }
        if(turn.Moment==CareerMoment.PaymentConfirmed)Paid(turn);
        if(turn.Moment==CareerMoment.CardUseAccepted)Accepted(turn);
    }
    private void Accepted(ICareerBoardTurn turn)
    {
        if(turn.ReadText("Bless/"+turn.PlayId)=="1")
        {
            turn.WriteText("Bless/"+turn.PlayId,"");
            turn.Give(NoteCard(Pick(turn,"Overture",new[]{"S","U","T"})[0]));
        }
        if(turn.CardTags.Contains(Seal)&&turn.Debit>0)turn.AddBuff(Bless,turn.Debit);
        if(turn.HasBuff(Pouch))DrawCareerStone(turn);
    }
    private void Callback(ICareerTurn raw)
    {
        if(raw is not ICareerBoardTurn t)return;
        switch(t.Moment)
        {
            case CareerMoment.FormFirstEntered:
                OpenMorningPassives(t);
                break;
            case CareerMoment.Initialized:if(t.HasCareer)t.SetCooldown(Prayer,0);break;
            case CareerMoment.BattleOpened:
                t.SetPricing(Price);EquipmentStart(t);
                OpenMorningPassives(t);
                break;
            case CareerMoment.RoundStarted:
                if(t.HasCareer&&t.Cooldown(Prayer)>0)t.SetCooldown(Prayer,t.Cooldown(Prayer)-1);
                TickClock(t);
                t.SetBattleValue("OneCost",0);EquipmentRound(t);
                string prelude=t.ReadText(PreludeKey);t.WriteText(PreludeKey,"");
                foreach(char note in prelude)t.Give(NoteCard(note));break;
            case CareerMoment.RoundEnded:EquipmentEnd(t);break;
            case CareerMoment.RoundDrawn:if(t.OwnsRelic(Row+"black_sun_cross"))t.AddBuff(Vow,Curses(t,true).Length);break;
            case CareerMoment.AppliedBuff:EquipmentBuff(t);break;
            case CareerMoment.StackGained:
                if(t.Definition==Light&&t is ICareerStackGainTurn {StackGain: {} gain} receipt)
                    SettleStarlight(t,receipt,gain);
                break;
            case CareerMoment.BuffApplied:
                if(t.Definition==Pouch)RestoreMorningCap(t,Pouch,PrayerPouchCap);
                if(t.Definition==RelicPouch)OpenRelicPouch(t);
                if(t.Definition==Clock)ClockGranted(t);
                if(t.Definition==Row+"star_clay_doll_trait")Exact(t,Row+"star_clay_body",1);
                break;
            case CareerMoment.ActionCommitted:
                if(t is ICareerOriginalPlayerAction {FirstCommittedAction:true})FirstActionResource(t);
                if(t.HasBuff(Row+"star_clay_doll_trait"))Starlight(t,1);
                break;
            case CareerMoment.BuffCleared:
                if(t.Definition==Score)t.WriteText(ScoreKey,"");
                if(t.Definition==Clock){t.SetBattleValue(ClockLevel,0);t.WriteText(ClockKey,"");}
                break;
            case CareerMoment.BuffChanged:
                if(t.Definition==Clock&&t.ReadBattleValue(ClockTickInProgress)==0)ObserveClock(t);
                break;
            case CareerMoment.CardPrepared:
                if(t.Definition==Row+"omen_transfer"||t.Definition==Row+"reverse_formula")t.SetUsable(HasSelectableCurse(t));
                if(t.Definition==NoteCard('C'))t.SetDamageDisplay(10+t.BuffKinds(CareerTargets.Self)+t.BuffKinds(CareerTargets.Selected));break;
            case CareerMoment.Skill:
                if(t.Definition==Prayer&&t.HasCareer)UsePrayer(t);
                break;
            case CareerMoment.PaymentConfirmed:Paid(t);break;
            case CareerMoment.CardUseAccepted:Accepted(t);break;
            case CareerMoment.Card:Play(t);break;
            case CareerMoment.ActionStarted:EquipmentAction(t);break;
            case CareerMoment.ActionResolved:
                if(t.Debit==1)t.SetBattleValue("OneCost",t.ReadBattleValue("OneCost")+1);
                if(IsOverture(t.Definition)&&t.Buff(Stage)>0)t.Draw(t.Buff(Stage));
                if(t.HasBuff(RelicPouch))DrawRelicStone(t);
                break;
        }
    }
    private static bool IsOverture(string id)=>Overtures.Contains(Short(id));
    private static void Paid(ICareerBoardTurn t)
    {
        var fee=t.AppliedPrices.FirstOrDefault(s=>s.Target==CostTarget.Debit&&s.LocalId.StartsWith("Morning.Pay.",StringComparison.Ordinal));
        if(fee==null)return;
        string[] parts=fee.LocalId.Split('.');
        if(parts[2]=="Bless"&&t.Buff(Bless)>0)
        {Exact(t,Bless,t.Buff(Bless)-1);t.WriteText("Bless/"+t.PlayId,"1");}
        else if(parts[2]=="Resonance"&&int.TryParse(parts[3],out int n))Exact(t,Resonance,Math.Max(0,t.Buff(Resonance)-n));
    }
    private static IReadOnlyList<CostModifierSpec> Price(CareerPriceQuery q)
    {
        q.Buffs.TryGetValue(Bless,out int blessing);q.Buffs.TryGetValue(Resonance,out int resonance);
        if(IsOverture(q.Definition))blessing=0;
        if(blessing==0&&resonance<=0)return Array.Empty<CostModifierSpec>();
        int threshold=q.Cost.Threshold,debit=q.Cost.Debit,spent=Math.Min(resonance,debit);
        string name;
        if(blessing>0){threshold=threshold/2+threshold%2;debit=debit/2+debit%2;name="Bless";}
        else{if(spent==0)return Array.Empty<CostModifierSpec>();threshold=Math.Max(0,threshold-spent);debit-=spent;name="Resonance."+spent;}
        return new[]{new CostModifierSpec("Morning.Threshold."+name,CostLifetime.Battle,CostTarget.Threshold,CostSelector.BattleInstance,q.Cost.InstanceId,fixedValue:threshold,priority:100),
            new CostModifierSpec("Morning.Pay."+name,CostLifetime.Battle,CostTarget.Debit,CostSelector.BattleInstance,q.Cost.InstanceId,fixedValue:debit,priority:100)};
    }
    private (ICareerBoardTurn Turn,IReadOnlyList<FamiliarRunEffect> Effects,CycleBody Body)? familiarGrant;
    private void Starlight(ICareerBoardTurn t,int gain,IReadOnlyList<FamiliarRunEffect>? known=null,CycleBody? original=null)
    {
        if(gain<=0)return;
        var previous=familiarGrant;
        familiarGrant=known!=null&&original!=null?(t,known,original):null;
        try{t.AddBuff(Light,gain);}
        finally{familiarGrant=previous;}
    }
    private void SettleStarlight(ICareerBoardTurn t,ICareerStackGainTurn receipt,CareerStackGain gain)
    {
        int blessings=(int)(gain.Total/10-gain.Before/10),closings=gain.Cycles;
        var remembered=familiarGrant is {} source&&receipt.WasGrantedBy(source.Turn)?familiarGrant:null;
        var original=closings>0?remembered?.Body??new CycleBody(t):null;
        if(blessings>0)t.AddBuff(Bless,blessings);
        for(int i=0;i<closings;i++)t.Give(NoteCard('C'));
        if(closings==0)return;
        void Apply(ICareerBoardTurn next,IReadOnlyList<FamiliarRunEffect> effects)
        {for(int i=0;i<closings;i++)ApplyStarlightCycle(next,original!,effects);}
        if(remembered is {} grant)Apply(t,grant.Effects);else WithOriginalEffects(t,"FamiliarStarlightCycle",Apply);
    }
}
