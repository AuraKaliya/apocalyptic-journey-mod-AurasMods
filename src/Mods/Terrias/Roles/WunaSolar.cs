using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Roles;

internal static partial class WunaSolar
{
    private const string Role="Terrias_wuna_wuna",Solar="Terrias_terrias_",RoleCards="Terrias_wuna_wuna_";
    private const string Prayer=RoleCards+"white_sun_prayer",Requiem=RoleCards+"grave_song",Token=RoleCards+"coronation_token";
    private const int RequiemMinimum=31;
    private const string Burn="buff_burn",Extraordinary="buff_extraordinary",Radiance=Solar+"solar_radiance",Crown=Solar+"solar_crown",
        Tier=Solar+"solar_crown_tier",Ember=Solar+"ember",Cloak=Solar+"ember_cloak",BodyBurn=Solar+"body_burn",Flame=Solar+"gathered_flame";
    private static readonly string[] SolarCards={"spark","draw_flame","solar_coronation","solar_ignition","ember_cloak_card","gathered_flame_shield","solar_return","blazing_crown_collapse"};
    private const string OriginRadiance=Solar+"origin_core_radiance";
    private static readonly string[] SolarBuffs={"ember","ember_cloak","body_burn","solar_radiance","solar_crown","solar_crown_tier","gathered_flame","solar_coefficient","origin_core_radiance"};

    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
    {
        var scripts=session.GetService<ICareerRuleApi>();if(!scripts.IsSuccess)return Result<Unit>.Failure(scripts.Error);
        var catalogue=session.GetService<IContentApi>();if(!catalogue.IsSuccess)return Result<Unit>.Failure(catalogue.Error);
        var entries=new List<(ContentKind Kind,string File,string Row,string Name)>
        {
            (ContentKind.Career,"wuna","wuna","Wuna"),(ContentKind.Role,"wuna","wuna","WunaProfile"),
            (ContentKind.CardPack,"terrias","cardpack_solar_ember_crown_canopy","SolarPack")
        };
        foreach(string id in new[]{"wuna_white_sun_prayer","wuna_grave_song","wuna_coronation_token"})entries.Add((ContentKind.Card,"wuna",id,"Wuna."+id));
        foreach(string id in SolarCards.Concat(AdvancedCards).Concat(FieldCards))entries.Add((ContentKind.Card,"terrias",id,"Solar."+id));
        foreach(string id in SolarBuffs.Concat(new[]{"cycle_gathered_flame","scorching_canopy"}))entries.Add((ContentKind.Buff,"terrias",id,"Solar."+id));
        foreach(string id in SolarRelics)entries.Add((ContentKind.Relic,"terrias",id,"Solar.Relic."+id));
        foreach(string id in SolarBlessings)entries.Add((ContentKind.Blessing,"terrias",id,"Solar.Blessing."+id));
        entries.Add((ContentKind.Enchantment,"terrias","solar_keyword","Solar.Enchantment.WhiteRadiance"));
        entries.Add((ContentKind.Enchantment,"terrias","solar_flame_seal","Solar.Enchantment.FlameSeal"));
        foreach(var word in new[]{("日耀系数","Coefficient"),("镜阵","Mirrors"),("折射","Refraction"),("终日","EndlessDay"),
            ("焚书","BookBurning"),("圣祷","HolyPrayer"),("时光铭刻","TimeEngraving"),("无名之人","Nameless")})
            entries.Add((ContentKind.Keyword,"terrias",word.Item1,"Solar.Keyword."+word.Item2));
        foreach(var entry in entries)
        {
            var known=catalogue.Value.RegisterContent(new ContentDefinition(entry.Name,entry.Kind,packageRow:new NativeTableRow(entry.File,entry.Row)));
            if(known.IsSuccess)continue;
            // Early independent contract hosts have no native tables. Native package rows and their IDs are also used by the game itself.
            if(known.Error.Code==CoreErrorCode.SourceUnavailable)
            {
                var current=catalogue.Value.GetCardTable(new ContentQuery(runtime,ContentKind.Card));
                if(current.IsSuccess&&current.Value.Rows.Count==0)break;
            }
            return Result<Unit>.Failure(known.Error);
        }
        var rule=new CareerRule(Role,"7",new[]{Prayer,Requiem},new[]{Token}.Concat(SolarCards.Concat(AdvancedCards).Concat(FieldCards).Select(x=>Solar+x)),
            SolarBuffs.Select(x=>Solar+x).Concat(new[]{Cycle,Canopy}),new[]{Ember,Burn,Crown},new[]{"Burnout","白曜"},Prayer,5,new[]{"白曜"},
            new[]{new LegacyCareerCounter("Ember","Terrias.Ember.Versioned.","Level",new[]{"TerriasPersistentEmber","TerriasWunaPersistentEmber"},"TerriasWunaPersistentEmber",0,int.MaxValue)})
            .WithProjectionCards(SolarCards.Concat(AdvancedCards.Where(id=>id!=Wheel)).Concat(FieldCards).Select(id=>Solar+id).Append(Token),PlayActorCard,CareerTargets.Self,CareerTargets.Selected,CareerTargets.Enemies)
            .WithStatusOffset(Burn,Ember,Cloak).WithAutomaticTurns(Handle).WithSkillCondition(Requiem,Ember,RequiemMinimum)
            .WithEquipment(SolarRelics.Concat(SolarBlessings).Select(s=>Solar+s),new EquipmentOriginGrant(Solar+"white_radiance_saint",10,10));
        var registered=scripts.Value.Register(rule,Handle);
        return registered.IsSuccess?RegisterCanopy(session):Result<Unit>.Failure(registered.Error);
    }

    private static void Handle(ICareerTurn t)
    {
        if(t is ICareerCardOperations equipment)HandleSolarEquipment(equipment);
        switch(t.Moment)
        {
            case CareerMoment.FormSuspended:
                if(t.HasCareer)t.SetAdventureValue("Ember",t.Buff(Ember));
                break;
            case CareerMoment.FormFirstEntered:
                if(t.HasCareer){int ember=Math.Max(0,t.ReadAdventureValue("Ember"));
                    if(ember>0&&t.Buff(Ember)==0)t.AddBuff(Ember,ember);}
                break;
            case CareerMoment.Initialized:
                if(t.HasCareer){t.SetCooldown(Prayer,0);t.SetCooldown(Requiem,0);}
                break;
            case CareerMoment.SeatRestored:
                t.SetBattleValue("DamageBonus",0);SyncEmber(t);
                break;
            case CareerMoment.BattleOpened:
                if(t.HasCareer)
                {
                    var ember=Math.Max(0,t.ReadAdventureValue("Ember"));
                    if(ember>0&&t.Buff(Ember)==0)t.AddBuff(Ember,ember);

                }
                break;
            case CareerMoment.RoundOpening:
                t.SetBattleValue("RadianceGranted",0);
                break;
            case CareerMoment.RoundAfterField:
                bool ward=t.Buff(Cloak)>0;
                if(ward){ClearBurn(t);t.RemoveBuff(Cloak);}
                t.SetBattleValue("OpeningWard",ward?1:0);
                break;
            case CareerMoment.RoundSnapshot:
                if(t.HasCareer)t.SetBattleValue("OpeningEmber",t.Buff(Burn,CareerTargets.All)/2);
                break;
            case CareerMoment.RoundResources: StartRound(t);break;
            case CareerMoment.Victory: case CareerMoment.Escape:
                if(t.HasCareer)t.SetAdventureValue("Ember",t.Buff(Ember));
                break;
            case CareerMoment.Skill: Skill(t);break;
            case CareerMoment.Card:
                if(t.Definition==Solar+Wheel&&t is ICareerCardOperations wheel)PlayWheel(wheel);
                else if(t is ICareerCardOperations)PlayActorCard(new CareerActorCard(t));
                else Play(new CareerActorCard(t));
                break;
            case CareerMoment.FieldResolved:if(t is ICareerWorldTurn&&t is ICareerCardOperations)ResolveCanopy(new CareerActorCard(t));break;
            case CareerMoment.CardPrepared:if(t is ICareerCardOperations)DescribeSun(new CareerActorCard(t));break;
            case CareerMoment.BuffApplied:
                if(t.Definition==Cycle)t.SetBattleValue("CyclePreviousBurn",t.Buff(Burn));
                if(t.Definition==Radiance&&t.HasCareer)t.SetBuffCap(Radiance,15);
                if(t.Definition==Ember)SyncEmber(t);
                if(t.Definition==Cloak)ClearBurn(t);
                if(t.Definition==Crown)SetCrown(t);
                break;
            case CareerMoment.BuffCleared:
                if(t.Definition==Ember)SyncEmber(t,0);
                if(t.Definition==Crown){int tier=t.Buff(Tier);SpendRadiance(t,tier*2);t.RemoveBuff(Tier);}
                break;
            case CareerMoment.BuffChanged:
                if(t.Definition==Burn)ObserveFlameCycle(t);
                if(t.Definition==Ember)SyncEmber(t);
                break;
            case CareerMoment.EnemyStatusIncreased:
                if(t.Definition==Burn&&t.HasCareer&&t.Debit>0&&t.ReadBattleValue("RadianceGranted")==0)
                {t.SetBattleValue("RadianceGranted",1);t.AddBuff(Radiance,1);}
                break;
            case CareerMoment.ReceivedBuff:
                if(t.Definition==Radiance&&t.Buff(OriginRadiance)>0&&t is ICareerReceivedBuff receipt&&receipt.TryClaimRound("OriginRadiance"))t.AddBuff(Radiance,1);
                break;
            case CareerMoment.ActionStarted:
                int stacks=t.Buff(Radiance);if(stacks>0)t.AddBuff(Extraordinary,5*stacks);
                break;
            case CareerMoment.ActionResolved:
                if(t.CardTags.Contains("阳炣"))t.AddBuff(Flame,(int)Math.Min(int.MaxValue,(long)t.Debit+1));
                if(t.CardTags.Contains("白曜"))
                {
                    if(t.Buff(Crown)>0)TriggerCrown(t);
                    else {int radiance=PaidRadiance(t);if(radiance>0)t.AddBuff(Radiance,radiance);}
                }
                break;
        }
    }

    private static void StartRound(ICareerTurn t)
    {
        if(t.HasCareer)
        {
            foreach(var skill in new[]{Prayer,Requiem})t.SetCooldown(skill,Math.Max(0,t.Cooldown(skill)-1));
            int gain=t.ReadBattleValue("OpeningEmber");
            if(gain>0)t.AddBuff(Ember,gain);
        }
        int gathered=t.Buff(Flame);
        if(gathered>0)
        {
            if(t.ReadBattleValue("OpeningWard")==0)t.AddBuff(Burn,gathered);
            t.AddBuff(Extraordinary,Capped(10L*gathered));
        }
    }
    private static void SyncEmber(ICareerTurn t,int? current=null)
    {
        int value=current??t.Buff(Ember),previous=t.ReadBattleValue("DamageBonus");
        if(value==previous)return;
        t.SetBattleValue("DamageBonus",value);t.ChangeDamagePercent(value-previous);
    }
    private static void ConsumeEmber(ICareerTurn t,int amount)
    {
        if(amount<=0)return;
        int before=t.Buff(Ember);
        Reduce(t,Ember,amount);
        RewardConsumption(t,Math.Clamp(before-t.Buff(Ember),0,amount));
    }
    private static void RewardConsumption(ICareerTurn t,int amount)
    {
        if(amount<=0)return;
        SyncEmber(t);
        if(!t.HasCareer)return;
        t.Heal((int)Math.Max(1L,(long)t.MaxHealth*amount/100));t.ChangeMaxHealth(amount);
    }
    private static void Skill(ICareerTurn t)
    {
        if(t.Cooldown(t.Definition)>0){t.Notice("技能尚未冷却。");return;}
        if(t.Definition==Prayer)
        {
            var marked=t.MarkPartyHands(applied=>{applied.GrantCard(Token,true);applied.SetCooldown(Prayer,5);});
            if(!marked.IsSuccess)t.Notice(marked.Error.Message);
        }
        else if(t.Definition==Requiem)
        {
            int ember=t.Buff(Ember);
            if(ember<RequiemMinimum){t.Notice("余烬不足。");return;}
            ConsumeEmber(t,ember);t.SetCooldown(Requiem,4);t.AddBuff(Burn,ember/2,CareerTargets.All);
            t.AddBuff(Cloak,1);t.TriggerBuff(Burn,"StartRound",CareerTargets.All);
        }
    }
    private static void PlayActorCard(CareerActorCard card)
    {
        switch(card.Moment)
        {
            case CareerMoment.CardPrepared: DescribeSun(card);break;
            case CareerMoment.Card: Play(card);PlayAdvanced(card);break;
            case CareerMoment.FieldResolved: ResolveCanopy(card);break;
        }
    }
    private static void Play(CareerActorCard t)
    {
        switch(t.Definition)
        {
            case Token:t.AddBuff(Radiance,2);t.AddBuff(Crown,2);break;
            case Solar+"spark":t.Damage(5);t.AddBuff(Burn,2,CareerTargets.Selected);t.AddBuff(Radiance,1);break;
            case Solar+"draw_flame":
                int stacks=t.Buff(Burn,CareerTargets.Selected);
                if(stacks>0){t.RemoveBuff(Burn,CareerTargets.Selected);t.AddBuff(Flame,stacks);}break;
            case Solar+"solar_coronation":t.AddBuff(Radiance,3);t.AddBuff(Crown,2);break;
            case Solar+"solar_ignition":t.AddBuff(Burn,2,CareerTargets.Enemies);t.TriggerBuff(Burn,"StartRound",CareerTargets.Enemies);break;
            case Solar+"ember_cloak_card":t.GainShield((t.Buff(Burn)+t.Buff(BodyBurn))/2);t.AddBuff(Cloak,1);break;
            case Solar+"gathered_flame_shield":int flame=t.Buff(Flame);if(flame>0)t.RemoveBuff(Flame);t.GainShield(6+flame);break;
            case Solar+"solar_return":t.AddBuff(Radiance,1);t.Draw(1);break;
            case Solar+"blazing_crown_collapse":Collapse(t);break;
        }
    }
    private static void Collapse(CareerActorCard turn)
    {
        bool crowned=turn.Buff(Crown)>0;int highest=0;
        foreach(var foe in turn.GetUnits(CareerTargets.Enemies))
        {
            long coefficient=(crowned?2L:1L)*(2L*turn.Buff(Radiance)+turn.Buff(Flame)/3+turn.GetStacks(foe,Burn)/2);
            int tier=turn.Buff(Tier);
            int damage=tier>0&&coefficient>(int.MaxValue-40L)/tier?int.MaxValue:(int)(40+coefficient*tier);
            highest=Math.Max(highest,damage);turn.DamageUnit(foe,damage);
        }
        if(!crowned)turn.Damage(highest,CareerTargets.Self);
        turn.RemoveBuff(Crown);int flame=turn.Buff(Flame);turn.RemoveBuff(Flame);turn.AddBuff(Burn,flame/2);
    }
    private static void ClearBurn(ICareerTurn t){t.RemoveBuff(Burn);t.RemoveBuff(BodyBurn);}
    private static void Reduce(ICareerTurn t,string id,int count)
    {int current=t.Buff(id);if(count<=0||current<=0)return;if(count>=current)t.RemoveBuff(id);else t.AddBuff(id,-count);}
    private static void SpendRadiance(ICareerTurn t,int amount)=>Reduce(t,Radiance,amount);
    private static void SetCrown(ICareerTurn t)
    {
        int r=t.Buff(Radiance),level=r>=15?5:r>=12?4:r>=8?3:r>=4?2:r>=1?1:0;
        t.RemoveBuff(Tier);if(level>0)t.AddBuff(Tier,level);
    }
    private static void TriggerCrown(ICareerTurn t)
    {
        int tier=t.Buff(Tier);
        if(tier>=1)
        {
            int transferred=0;
            foreach(var b in t.NegativeBuffs().Where(b=>b!=Burn&&b!=BodyBurn&&b!=Flame)){transferred+=t.Buff(b);t.RemoveBuff(b);}
            if(transferred>0)t.AddBuff(Burn,transferred);
        }
        if(tier>=2)t.Draw(1);
        if(tier>=3)t.ChangeEnergy(1);
        if(tier>=4){int burn=t.Buff(Burn);if(burn>0){t.RemoveBuff(Burn);t.AddBuff(Flame,burn);}}
        if(tier>=5){t.AddBuff(Burn,5,CareerTargets.Enemies);t.TriggerBuff(Burn,"StartRound",CareerTargets.Enemies);}
    }
}
