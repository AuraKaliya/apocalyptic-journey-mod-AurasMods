using System;
using System.Collections.Generic;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Adventure;

/// <summary>The Solar Memory route has an independent save, mode entry and native chapter destinations.</summary>
public sealed partial class SolarMemoryModule:ICoreModule
{
    private const string Prefix="Terrias_terrias_";
    private static readonly (int Chapter,int Slot,string Name)[] Stories={
        (0,0,"black_sun_after"),(0,5,"second_sun"),(1,0,"saint_daily"),(1,3,"polluted_light"),
        (2,0,"grief_struggle"),(2,3,"above_sacred_wheel")};
    private const string Mirror="boss_orbit_mirror_array",Trait="boss_trait_mirror_array",
        Calibrate="enemycard_mirror_calibration",Refract="enemycard_orbit_refraction";
    private const string SealMap="solar_memory_seal",SealEvent="Sub_"+SealMap;
    private const string MirrorMap="solar_memory_boss_orbit_mirror_array";
    private static ModeRoute CreateRoute()
    {
        var nodes=new List<FixedRouteNode>();
        foreach(var memory in Stories)
        {
            string map="solar_memory_"+memory.Name;
            var introduction=memory.Name=="black_sun_after"
                ?new OpeningStory(Dialogue("solar_memory_opening",4),continueIfUnavailable:true):null;
            nodes.Add(new FixedRouteNode(memory.Chapter,memory.Slot,RouteNodeKind.Story,Prefix+map,Prefix+"Sub_"+map,
                "Mods/Terrias/ModResource/Images/MapNode/SolarMemory.png",introduction,null,null));
        }
        nodes.Add(new FixedRouteNode(1,5,RouteNodeKind.Encounter,Prefix+MirrorMap,Prefix+"level_orbit_mirror_array"));
        nodes.Add(new FixedRouteNode(2,4,RouteNodeKind.Encounter,Prefix+"solar_memory_boss_second_sun_last_day",Prefix+"level_second_sun_last_day"));
        nodes.Add(new FixedRouteNode(2,5,RouteNodeKind.Encounter,Prefix+"solar_memory_boss_saint_wuna",Prefix+"level_saint_wuna",null,null,null,
            new RouteSeal(Prefix+SealMap,Prefix+SealEvent,"Mods/Terrias/ModResource/Images/Relic/Terrias/solar_phase_dial.png")));
        return new ModeRoute(nodes,new[]{MirrorArray(),SecondSun(),Saint()},Ending(),new[]{
            new GuiText("特瑞厄斯","特瑞厄斯","Terrius","テリアス"),
            new GuiText("白曜圣庭","白曜聖庭","Court of White Radiance","白曜聖庭"),
            new GuiText("圣轮","聖輪","Sacred Wheel","聖輪")});
    }
    public Result<Unit> Activate(ICoreSession session)
    {
        var mode=session.GetService<IAdventureModeApi>();if(!mode.IsSuccess)return Result<Unit>.Failure(mode.Error);
        var saves=session.GetService<IAdventureSaveApi>();if(!saves.IsSuccess)return Result<Unit>.Failure(saves.Error);
        var saveType=saves.Value.RegisterSaveType("SolarMemory",AdventureSaveKind.Adventure,1);
        if(!saveType.IsSuccess)return saveType;
        var catalog=session.GetService<IContentApi>();if(!catalog.IsSuccess)return Result<Unit>.Failure(catalog.Error);
        var runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System);if(!runtime.IsSuccess)return Result<Unit>.Failure(runtime.Error);
        var shows=session.GetService<Aura.Core.Api.Presentation.IPresentationApi>();
        if(!shows.IsSuccess)return Result<Unit>.Failure(shows.Error);
        var stories=(Aura.Core.Api.Presentation.IRouteStoryPresentation)shows.Value;
        var route=CreateRoute();
        var rows=new List<(ContentKind Kind,string Row)>();
        foreach(var slot in route.Nodes)rows.Add((ContentKind.Map,slot.Map.Substring(Prefix.Length)));
        foreach(var memory in Stories)
        {
            string map="solar_memory_"+memory.Name,story="Sub_"+map;
            var page=stories.RegisterRouteStory("SolarMemory",Prefix+story);if(!page.IsSuccess)return page;
            rows.Add((ContentKind.Event,story));
        }
        rows.Add((ContentKind.Map,SealMap));rows.Add((ContentKind.Event,SealEvent));
        rows.Add((ContentKind.Enemy,Mirror));rows.Add((ContentKind.Buff,Trait));
        rows.Add((ContentKind.EnemyIntent,Calibrate));rows.Add((ContentKind.EnemyIntent,Refract));
        var finale=RegisterFinale(session,runtime.Value,rows);
        if(!finale.IsSuccess)return finale;
        foreach(var r in rows)
        {
            var result=catalog.Value.RegisterContent(new ContentDefinition("SolarMemory."+r.Kind+"."+r.Row,r.Kind,packageRow:new NativeTableRow("terrias",r.Row)));
            if(!result.IsSuccess)return Result<Unit>.Failure(result.Error);
        }
        var installed=mode.Value.RegisterMode(runtime.Value,new ModeSpec("SolarMemory","日耀回忆","Normal",
            Array.Empty<ModeSectionSpec>(),null,route).WithMenuOrder(10).WithMapControls(new[]{Terrias.Presentation.MapIcons.FamiliarFeature})
            .WithMenuText(new GuiText("日耀回忆","日耀回憶","Solar Memory","日耀の記憶"),
                new GuiText("乌娜的专属回忆\n首领连战\n探寻不同结局","烏娜的專屬回憶\n首領連戰\n探尋不同結局",
                    "WuNa’s memories\nA series of boss battles\nDiscover different endings","ウナの記憶\n連続ボス戦\n異なる結末を探す"))
            .WithPreparation(SolarPreparation.Rules)
            .WithBattleRules(new ModeBattleRules(300,new ModeRelicReward(1,new[]{4},
                new[]{Prefix+"ember_cloak_lining"}))));
        if(!installed.IsSuccess)return Result<Unit>.Failure(installed.Error);
        var preparation=session.GetService<IOpeningPreparationApi>();
        if(!preparation.IsSuccess)return Result<Unit>.Failure(preparation.Error);
        return preparation.Value.RegisterPanel("SolarMemory",new SolarPanel());
    }
    private static ModeEncounter MirrorArray()
    {
        const string burn="buff_burn";
        return new ModeEncounter(Prefix+Mirror,Prefix+Trait,new[]{
            new EncounterEffect(EncounterEffectKind.AddBuff,EncounterTarget.Opponents,2,burn),
            new EncounterEffect(EncounterEffectKind.ShieldFromBuffTotal,EncounterTarget.Opponents,1,burn)
        },new[]{
            new EncounterAction(Prefix+Calibrate,EncounterTarget.Everyone,0,1,"Buff",5,new[]{
                new EncounterEffect(EncounterEffectKind.AddBuff,EncounterTarget.Everyone,5,burn),
                new EncounterEffect(EncounterEffectKind.Shield,EncounterTarget.Actor,10)}),
            new EncounterAction(Prefix+Refract,EncounterTarget.Selected,2,2,"Damage",20,new[]{
                new EncounterEffect(EncounterEffectKind.Damage,EncounterTarget.Selected,20),
                new EncounterEffect(EncounterEffectKind.AddBuff,EncounterTarget.Selected,10,burn),
                new EncounterEffect(EncounterEffectKind.TriggerStartRound,EncounterTarget.Selected,buff:burn,requiredStartingBuff:burn)})
        });
    }
    public void Deactivate(ModuleStopReason reason) { }
}
