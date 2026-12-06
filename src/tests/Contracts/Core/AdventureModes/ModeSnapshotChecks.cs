#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Registration;
using Newtonsoft.Json;

namespace Aura.Stage07.Tests
{
    internal static class ModeSnapshotChecks
    {
        private static void Check(bool value,string failure)
        { if (!value) throw new Exception(failure); }

        private static ModeSpec Read(string json) =>
            ((AdventureModePoints.Declaration)RegistrationData.Thaw(json,typeof(AdventureModePoints.Declaration))!).Spec;

        private static ModeSpec RoundTrip(ModeSpec spec)
        {
            var original = new AdventureModePoints.Declaration("AtlasA",spec);
            var bytes = RegistrationData.Freeze(original);
            var result = Read(bytes);
            Check(!ReferenceEquals(result,spec) && RegistrationData.Freeze(new AdventureModePoints.Declaration("AtlasA",result))==bytes,
                "Mode registration did not preserve the complete immutable declaration.");
            Check(JsonConvert.SerializeObject(result)==JsonConvert.SerializeObject(spec),
                "Mode registration changed the serialized adventure and finale identity.");
            return result;
        }

        internal static void Run()
        {
            const string legacy = "{\"Provider\":\"AtlasA\",\"Spec\":{\"BaseMode\":\"Normal\",\"LocalId\":\"Legacy\","
                + "\"Sections\":[],\"StartFields\":[],\"Title\":\"Legacy\"}}";
            var old = Read(legacy);
            Check(old.LocalId=="Legacy" && old.Route==null && old.Preparation==null && old.BattleRules==null && old.Expedition==null,
                "The original mode declaration should not opt into later features.");

            var effect = new EncounterEffect(EncounterEffectKind.AddBuff,EncounterTarget.Actor,2,"AtlasA_Sun");
            var encounter = new ModeEncounter("AtlasA_Boss","AtlasA_Trait",new[]{effect},new[]{
                new EncounterAction("AtlasA_Action",EncounterTarget.Selected,1,3,"hurt",5,new[]{effect})});
            var pages = new RouteDialogue("AtlasA_page1","AtlasA_page4");
            var ending = new ModeFinale("AtlasA_a","AtlasA_b","AtlasA_key",null,pages,pages,pages,
                new Dictionary<string,int>{{"stacks",17}},new Dictionary<string,string>{{"stacks","AtlasA_old"}});
            var route = new ModeRoute(new[]{new FixedRouteNode(2,4,RouteNodeKind.Encounter,"fight","AtlasA_a")},
                new[]{encounter},ending);
            var solar = RoundTrip(new ModeSpec("Solar","Solar","Normal",Array.Empty<ModeSectionSpec>(),null,route)
                .WithPreparation(new OpeningPreparation(11,50,new Dictionary<int,int>{{1,2},{3,1}},legacyPacks:"pack")
                    .WithStory(new OpeningStory(pages,true,"AtlasA_seen")))
                .WithBattleRules(new ModeBattleRules(300,new ModeRelicReward(1,new[]{2},new[]{"excluded"}))));
            Check(solar.Route?.Finale?.Counters["stacks"]==17 && solar.Preparation?.Story?.LegacySeen=="AtlasA_seen"
                && solar.Preparation.BlessingsPerTier[3]==1 && solar.BattleRules?.EnemyInitialHealthPercent==300,
                "Route, preparation, story or battle rules disappeared.");

            var curve = new ExpeditionStatCurve(0.5,0.1,2,3,4,5,6,7,8,9,10);
            var rewards = new[]{new ExpeditionVictoryReward(2,true,7,3,new[]{new[]{2,4}})};
            var option = new ExpeditionOption("gift","Gift",new ExpeditionChoiceEffect(ExpeditionEffect.GiveGold,12));
            var enemies = new ExpeditionEnemies("Pressure",new[]{new ExpeditionBuff("turn")},new[]{new ExpeditionBuff("evolve")},true,new[]{encounter});
            var expedition = new ModeExpedition(3,21,14,new[]{"early"},new[]{"late"})
                .WithThemes(new[]{new ExpeditionTheme("autumn","Autumn","pack")})
                .WithLegacy(new ExpeditionLegacySource("old","old.mode","reward"))
                .WithChoices(new ExpeditionChoices(10,11,12,13,14,15,new[]{option},new[]{option}).WithLegacyPrefix("legacy"))
                .WithCombat(new ExpeditionCombat(6,curve,curve,rewards))
                .WithCardRules(new ExpeditionCardRules("new","tracked","temp",5,
                    new ExpeditionLegacyTags("a","b","c","d","e","f","g","h")))
                .WithEnemies(enemies.WithDeckIntents(new[]{new ExpeditionDeckIntent("intent","card",2)
                    .WithCardHealth(new ExpeditionCardHealth(4,6,8))}));
            var restored = RoundTrip(old.WithExpedition(expedition)).Expedition!;
            Check(restored.Choices?.EndlessPressureMinimum==13 && restored.Choices.EndlessPressurePerVictory==14
                && restored.Combat?.Rewards.Single().CardChoices==7 && restored.Enemies?.DeckIntents.Single().CardHealth?.EnemyGrowthPercent==8,
                "Pressure aliases, victory choices or enemy deck effects changed.");
            var previous = RoundTrip(old.WithExpedition(new ModeExpedition(3,21,14).WithEnemies(enemies))).Expedition!;
            Check(previous.Enemies?.DeckIntents.Count==0 && previous.Themes.Count==0 && previous.CardRules==null,
                "Earlier expeditions without enemy card programs must stay empty.");
        }
    }
}
