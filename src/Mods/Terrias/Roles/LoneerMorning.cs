using System;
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
    private LoneerMorning(IFamiliarTrainingApi training,ICombatNotationApi? notation){this.training=training;this.notation=notation;}
    internal const string Career="Terrias_loneer_loneer";
    private const string Row="Terrias_terrias_",Prayer=Career+"_morning_star_prayer",Pack=Row+"cardpack_morning_star_overture";
    private const string Light=Row+"starlight",Bless=Row+"star_blessing",Resonance=Row+"resonance",Score=Row+"star_score",
        Clock=Row+"miracle_clock",Pouch=Row+"star_stone_pouch",Stage=Row+"star_stage",RelicPouch=Row+"relic_star_stone_pouch",
        WitchScore=Row+"witch_star_score",Seal="启明星",Guide="指引牌",Derived="衍生牌",Vow="buff_VowPower";
    private static readonly string[] Regular={"star_map","blank_star_score","meter_rewrite","prewritten_measure","star_orbit_transpose","rest_mark","morning_star_stage","star_score_echo",
        "reverse_formula","morning_star_afterglow","omen_transfer","all_beings_aspect","all_beings_wish","all_beings_ferry","morning_star_elegy"};
    private static readonly string[] Overtures={"stellar_overture_start","stellar_overture_sustain","stellar_overture_turn","stellar_overture_close"};
    private static readonly string[] States={"star_stone_pouch","miracle_clock","starlight","star_blessing","star_score","resonance","star_stage","relic_star_stone_pouch"};
    private static readonly string[] Blessings={"dream_talker","delirious_talker","forgotten_one","wisher","unspeakable_one","withered_one","blind_one"};
    private static readonly string[] Relics={"black_sun_cross","timeless_clock","loneer_star_stone_pouch","fox_woman_harp","dim_star_stone"};
    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
    {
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
        var decl=new CareerRule(Career,"1",new[]{Prayer},allCards.Select(x=>Row+x),States.Append("star_clay_doll_trait").Select(x=>Row+x),Blessings.Concat(Relics).Select(x=>Row+x));
        var familiar=session.GetService<IFamiliarTrainingApi>();if(!familiar.IsSuccess)return Result<Unit>.Failure(familiar.Error);
        var presentation=session.GetService<IPresentationApi>();
        var registered=sdk.Value.Register(decl,new LoneerMorning(familiar.Value,presentation.IsSuccess?presentation.Value as ICombatNotationApi:null).Callback);if(!registered.IsSuccess)return Result<Unit>.Failure(registered.Error);
        var board=session.GetService<ICareerBoardApi>();if(!board.IsSuccess)return Result<Unit>.Failure(board.Error);
        var party=board.Value.RegisterPartyCards(Career,"1",allCards.Select(x=>Row+x).ToArray(),PartyScore,Score);
        return party.IsSuccess?RegisterDisplay(session,board.Value):party;
    }
    private static void Exact(ICareerBoardTurn t,string id,int n)
    {
        int before=t.Buff(id);if(n<=0){if(before>0)t.RemoveBuff(id);return;}
        if(before!=n)t.AddBuff(id,n-before);
    }
    private static string Short(string id)=>id.StartsWith(Row,StringComparison.Ordinal)?id.Substring(Row.Length):id;
    private static string Pick(ICareerBoardTurn t,string channel,IEnumerable<string> choices)=>t.DrawRandom(channel,choices.Distinct(StringComparer.Ordinal).Select(s=>new RandomCandidate(s)).ToArray());
    private void Callback(ICareerTurn raw)
    {
        if(raw is not ICareerBoardTurn t)return;
        switch(t.Moment)
        {
            case CareerMoment.FormFirstEntered:
                if(t.HasCareer&&t.ReadBattleValue("ClockLimit")==0)
                {
                    t.SetBattleValue("ClockLimit",12);t.SetBattleValue("BlackLimit",9);ResetBag(t,false);
                    Exact(t,Clock,12);t.SetBuffCap(Clock,12);t.WriteText("时钟","12/12");
                    if(t.ReadText("指引牌").Length==0&&t.ReadBattleValue("Choosing")==0)Guidance(t);
                }
                break;
            case CareerMoment.Initialized:if(t.HasCareer)t.SetCooldown(Prayer,0);break;
            case CareerMoment.BattleOpened:
                t.SetPricing(Price);t.SetBuffBonus(Resonance,1,1,new[]{Score});EquipmentStart(t);
                if(t.HasCareer)
                {
                    t.SetBattleValue("ClockLimit",12);t.SetBattleValue("BlackLimit",9);ResetBag(t,false);Exact(t,Clock,12);t.SetBuffCap(Clock,12);
                    t.WriteText("时钟","12/12");
                    Guidance(t);
                }
                break;
            case CareerMoment.RoundStarted:
                if(t.HasCareer&&t.Cooldown(Prayer)>0)t.SetCooldown(Prayer,t.Cooldown(Prayer)-1);
                t.SetBattleValue("OneCost",0);EquipmentRound(t);
                string prelude=t.ReadText("伏谱");t.WriteText("伏谱","");
                foreach(char note in prelude)t.Give(NoteCard(note));break;
            case CareerMoment.RoundEnded:EquipmentEnd(t);break;
            case CareerMoment.RoundDrawn:if(t.OwnsRelic(Row+"black_sun_cross"))t.AddBuff(Vow,Curses(t,true).Length);break;
            case CareerMoment.AppliedBuff:EquipmentBuff(t);break;
            case CareerMoment.BuffApplied:
                if(t.Definition==Row+"star_clay_doll_trait")Exact(t,Row+"star_clay_body",1);
                break;
            case CareerMoment.ActionCommitted:
                if(t is ICareerOriginalPlayerAction {FirstCommittedAction:true})FirstActionResource(t);
                if(t.HasBuff(Row+"star_clay_doll_trait"))Starlight(t,1);
                break;
            case CareerMoment.BuffCleared:
                if(t.Definition==Score){t.WriteText("星谱","");t.WriteText("谱句","");}break;
            case CareerMoment.CardPrepared:
                if(t.Definition==Row+"omen_transfer"||t.Definition==Row+"reverse_formula")t.SetUsable(Curses(t,true).Any());
                if(t.Definition==NoteCard('C'))t.SetDamageDisplay(10+t.BuffKinds(CareerTargets.Self)+t.BuffKinds(CareerTargets.Selected));break;
            case CareerMoment.Skill:
                if(t.Definition!=Prayer||!t.HasCareer)break;
                if(t.Cooldown(Prayer)>0){t.Notice("晨星祈愿尚未冷却。");break;}
                if(t.ReadBattleValue("Choosing")!=0){t.Notice("指引牌尚在选择中。");break;}
                if(t.ReadText("指引牌").Length==0){Guidance(t);break;}
                Miracle(t,true,2);t.SetCooldown(Prayer,2);break;
            case CareerMoment.Card:Play(t);break;
            case CareerMoment.ActionStarted:Paid(t);EquipmentAction(t);break;
            case CareerMoment.ActionResolved:
                if(t.ReadText("Bless/"+t.PlayId)=="1"){t.WriteText("Bless/"+t.PlayId,"");t.Give(NoteCard(Pick(t,"Overture",new[]{"S","U","T"})[0]));}
                if(t.CardTags.Contains(Seal)&&!IsOverture(t.Definition)&&t.Debit>0)t.AddBuff(Bless,t.Debit);
                if(t.Debit==1)t.SetBattleValue("OneCost",t.ReadBattleValue("OneCost")+1);
                if(IsOverture(t.Definition)&&t.Buff(Stage)>0)t.Draw(t.Buff(Stage));
                if(t.HasCareer&&t.HasBuff(Pouch))Stone(t,false);
                if(t.HasBuff(RelicPouch))Stone(t,true);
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
        if(IsOverture(q.Definition))return Array.Empty<CostModifierSpec>();
        q.Buffs.TryGetValue(Bless,out int blessing);q.Buffs.TryGetValue(Resonance,out int resonance);
        if(blessing==0&&resonance<=0)return Array.Empty<CostModifierSpec>();
        int threshold=q.Cost.Threshold,debit=q.Cost.Debit,spent=Math.Min(resonance,debit);
        string name;
        if(blessing>0){threshold=threshold/2+threshold%2;debit=debit/2+debit%2;name="Bless";}
        else{if(spent==0)return Array.Empty<CostModifierSpec>();threshold=Math.Max(0,threshold-spent);debit-=spent;name="Resonance."+spent;}
        return new[]{new CostModifierSpec("Morning.Threshold."+name,CostLifetime.Battle,CostTarget.Threshold,CostSelector.BattleInstance,q.Cost.InstanceId,fixedValue:threshold,priority:100),
            new CostModifierSpec("Morning.Pay."+name,CostLifetime.Battle,CostTarget.Debit,CostSelector.BattleInstance,q.Cost.InstanceId,fixedValue:debit,priority:100)};
    }
    private static void Guidance(ICareerBoardTurn t)
    {
        if(t.ReadBattleValue("Choosing")!=0)return;
        var cards=t.Cards().Where(c=>(c.Zone==CardZone.DrawPile||c.Zone==CardZone.Discard)&&!IsOverture(c.NativeId)&&c.NativeId!=WitchScore&&c.NativeId!=Prayer&&!c.Tags.Contains(Guide)&&!c.Tags.Contains(Derived)).ToArray();
        if(cards.Length==0){t.WriteText("指引牌",WitchScore);t.WriteText("指引牌名",t.CardInfo(WitchScore)?.Name??"魔女的星谱");t.WriteText("指引原件","");return;}
        t.SetBattleValue("Choosing",1);
        var choices=cards.Select(c=>new ChoiceOption(c.InstanceId,t.CardInfo(c.NativeId)?.Name??c.NativeId)).ToArray();
        t.Choose("选择本场指引牌",choices,true,(next,id)=>
        {
            next.SetBattleValue("Choosing",0);
            var candidates=next.Cards().Where(c=>cards.Any(o=>o.InstanceId==c.InstanceId&&o.NativeId==c.NativeId)&&(c.Zone==CardZone.DrawPile||c.Zone==CardZone.Discard)).ToArray();
            var chosen=candidates.FirstOrDefault(c=>c.InstanceId==id);
            if(chosen==null&&candidates.Length>0){var fallback=Pick(next,"GuidanceFallback",candidates.Select(c=>c.InstanceId));chosen=candidates.First(c=>c.InstanceId==fallback);}
            next.WriteText("指引牌",chosen?.NativeId??WitchScore);next.WriteText("指引原件",chosen?.InstanceId??"");
            next.WriteText("指引牌名",next.CardInfo(chosen?.NativeId??WitchScore)?.Name??"魔女的星谱");
        });
    }
    private static void ResetBag(ICareerBoardTurn t,bool relic)
    {
        string prefix=relic?"Relic":"Career";int black=relic?9:t.ReadBattleValue("BlackLimit");
        t.SetBattleValue(prefix+"Black",black);t.SetBattleValue(prefix+"White",1);Exact(t,relic?RelicPouch:Pouch,black);
    }
    private void Stone(ICareerBoardTurn t,bool relic)
    {
        string channel=relic?"Relic":"Career";int black=t.ReadBattleValue(channel+"Black"),white=t.ReadBattleValue(channel+"White");
        if(black+white==0){if(relic&&!t.HasCareer){t.RemoveBuff(RelicPouch);return;}ResetBag(t,relic);black=t.ReadBattleValue(channel+"Black");white=1;}
        var choices=new List<RandomCandidate>();if(black>0)choices.Add(new RandomCandidate("black",(uint)black));if(white>0)choices.Add(new RandomCandidate("white",(uint)white));
        bool isWhite=t.DrawRandom(channel+"Stone",choices)=="white";
        if(isWhite)--white;else --black;t.SetBattleValue(channel+"White",white);t.SetBattleValue(channel+"Black",black);
        t.SetBuffLevel(relic?RelicPouch:Pouch,black,true);Starlight(t,isWhite?black:1);
        if(!relic)
        {
            if(isWhite)Miracle(t,true,0);
            else {int clock=t.Buff(Clock)-1;Exact(t,Clock,clock);t.WriteText("时钟",clock+"/"+t.ReadBattleValue("ClockLimit"));if(clock<=0)Miracle(t,false,0);}
        }
        else if(white+black==0){if(t.HasCareer)ResetBag(t,true);else t.RemoveBuff(RelicPouch);}
    }
    private void Miracle(ICareerBoardTurn t,bool natural,int reduction)
    {
        string guide=t.ReadText("指引牌");
        if(guide.Length==0||guide==WitchScore)t.GivePrepared(WitchScore,new[]{Guide,Derived});
        else t.GivePrepared(guide,new[]{Guide,Derived,"Burnout","Nihility"},1);
        int max=t.ReadBattleValue("ClockLimit");
        if(natural){t.SetBattleValue("BlackLimit",Math.Max(1,t.ReadBattleValue("BlackLimit")-reduction));ResetBag(t,false);}
        else {max=Math.Max(6,max-1);t.SetBattleValue("ClockLimit",max);}
        Exact(t,Clock,max);t.SetBuffCap(Clock,max);t.WriteText("时钟",max+"/"+max);Starlight(t,max);t.Notice(natural?"自然晨星":"借来的奇迹");Guidance(t);
    }
    private void Starlight(ICareerBoardTurn t,int gain,IReadOnlyList<FamiliarRunEffect>? known=null,CycleBody? original=null)
    {
        if(gain<=0)return;int before=t.Buff(Light);long total=(long)before+gain;
        int blessings=(int)(total/10-before/10),closings=(int)(total/30);
        if(closings>0)original??=new CycleBody(t);
        Exact(t,Light,(int)(total%30));if(blessings>0)t.AddBuff(Bless,blessings);
        for(int i=0;i<closings;i++)t.Give(NoteCard('C'));
        if(closings==0)return;
        void Apply(ICareerBoardTurn next,IReadOnlyList<FamiliarRunEffect> effects)
        {for(int i=0;i<closings;i++)ApplyStarlightCycle(next,original!,effects);}
        if(known!=null)Apply(t,known);else WithOriginalEffects(t,"FamiliarStarlightCycle",Apply);
    }
}
