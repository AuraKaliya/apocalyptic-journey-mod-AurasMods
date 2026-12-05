using System;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Roles;

internal static partial class WunaSolar
{
    private const string Canopy=Solar+"scorching_canopy";
    private static readonly string[] FieldCards={"scorching_canopy_card","canopy_return","radiant_oath","crown_radiance","solar_eclipse"};
    private static Result<Unit> RegisterCanopy(ICoreSession session)
    {
        var world=session.GetService<ICareerWorldApi>();if(!world.IsSuccess)return Result<Unit>.Failure(world.Error);
        var triggers=new[]{new CareerFieldTrigger(Solar+"scorching_canopy_card"),new CareerFieldTrigger(Solar+"canopy_return",2),
            new CareerFieldTrigger(Solar+"radiant_oath",1,FieldTriggerMode.IfDifferent),
            new CareerFieldTrigger(Solar+"crown_radiance",0,FieldTriggerMode.Observe),
            new CareerFieldTrigger(Solar+"solar_eclipse",0,FieldTriggerMode.Observe)};
        var definition=new CareerFieldDefinition(Canopy,Role,"1",9,triggers,Array.Empty<CareerFieldTrigger>())
            .WithEffects(new CareerFieldEffects(Burn,Burn,BodyBurn,Cloak))
            .WithOpeningRelics(new CareerFieldTrigger(Solar+"blazing_crown_heart",2));
        var added=world.Value.RegisterField(definition);
        if(!added.IsSuccess)return Result<Unit>.Failure(added.Error);
        var body=world.Value.RegisterNextTurnBuff(Role,BodyBurn,"1",original=>{
            int damage=Capped(((long)original.MaximumHealth/100+1)*original.Stacks);
            if(damage>0)original.Damage(damage,"True");
            original.Remove();
        });
        if(!body.IsSuccess)return Result<Unit>.Failure(body.Error);
        var equipment=world.Value.RegisterEquipmentEffects(Role,"1",new[]{"sun_orbit_mirror","sun_bottle","blazing_sundial","burning_calamity_wind_belt","solar_witch","miniature_sunwheel","solar_phase_dial"}.Select(id=>Solar+id).ToArray(),HostEquipment,Radiance);
        return equipment.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(equipment.Error);
    }
    private static void ResolveCanopy(ICareerWorldTurn turn)
    {
        if(turn.FieldApplication is not FieldApplication original||turn is not ICareerCardOperations cards)return;
        switch(original.Definition)
        {
            case Solar+"scorching_canopy_card":
                turn.AddBuff(Burn,2,CareerTargets.All);
                if(turn.Buff(Cloak)>0)ClearBurn(turn);
                break;
            case Solar+"canopy_return":
                if(turn.Buff(Cloak)==0)turn.AddBuff(Burn,3);
                turn.AddBuff(Burn,3,CareerTargets.Enemies);turn.TriggerBuff(Burn,"StartRound",CareerTargets.Enemies);
                break;
            case Solar+"radiant_oath":
                turn.AddBuff(Radiance,3);if(original.Disposition==FieldDisposition.AlreadyActive)turn.Draw(1);break;
            case Solar+"crown_radiance":
                turn.AddBuff(Burn,6,CareerTargets.Enemies);
                if(original.Before.Field==Canopy)
                    for(int i=0,tiers=turn.Buff(Tier);i<tiers;i++)turn.TriggerBuff(Burn,"StartRound",CareerTargets.All);
                break;
            case Solar+"solar_eclipse":
                turn.AddBuff(Burn,3,CareerTargets.Enemies);
                if(original.Before.Field!=Canopy)return;
                turn.AddBuff("buff_rotten",1,CareerTargets.Enemies);
                foreach(string enemy in cards.GetUnits(CareerTargets.Enemies))
                {
                    var choices=cards.GetUnitBuffs(enemy,CareerBuffPolarity.Positive).Keys.OrderBy(id=>id,StringComparer.Ordinal).Select(id=>new RandomCandidate(id)).ToArray();
                    if(choices.Length!=0)cards.RemoveUnitBuff(enemy,cards.DrawRandom("CanopyEclipse",choices));
                }
                break;
        }
    }
}
