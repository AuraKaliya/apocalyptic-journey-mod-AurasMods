#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Registration;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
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
            bool NativeSlot(string name,bool origin=false)=>Aura.Core.Adventure.Modes.NativeModes.ClaimsUncertainSlot("Normal",name,"Normal","Normal",origin,null);
            Check(!NativeSlot("ThirdParty123")&&NativeSlot("Normal999")&&NativeSlot("ThirdParty123",true),
                "A foreign save using the Normal base must not reserve the native slot without a matching filename or world identity.");
            var inMenu=RoundTrip(old.WithMenuOrder(10).WithLegacySave(new LegacyModeSave("OlderSolar","OldMarker")));
            Check(old.MenuOrder==100 && old.LegacySave==null && inMenu.MenuOrder==10 && inMenu.LegacySave?.NamePrefix=="OlderSolar" && inMenu.LegacySave.Marker=="OldMarker",
                "Menu order and legacy save identity must survive registration without mutating the original declaration.");

            var first=new ModePlan("AuraMode.AtlasA.Legacy","AtlasA",inMenu,new Revision(1));
            var second=new ModePlan("AuraMode.AtlasB.Legacy","AtlasB",old.WithLegacySave(new LegacyModeSave("OtherMoon","OwnerFlag")),new Revision(1));
            var plans=new[]{first,second};
            var fields=new Dictionary<string,string>{{"OldMarker","1"}};
            var found=NativeModes.Identify("OlderSolar123","Normal",fields,plans);
            Check(found.CustomMode==first.ModeId&&found.FitsSlot(first.ModeId)&&!found.FitsSlot("Normal"),"arbitrary registered marker in Normal wrapper");
            fields["OwnerFlag"]="1";
            Check(!NativeModes.Identify("OlderSolar123","Normal",fields,plans).Certain&&
                NativeModes.ClaimsUncertainSlot(second.ModeId,"OlderSolar123",first.ModeId,"Normal",false,second,fields),"both conflicting declarations reserve their own slot");
            fields.Clear();fields[AdventureModeService.Marker]="Normal";
            Check(!NativeModes.Identify("Other123","Normal",fields,plans).FitsSlot("Normal"),"malformed managed marker must not authorize deleting an external file");
            fields[AdventureModeService.Marker]="AuraMode.Unavailable.Missing";
            var missing=NativeModes.Identify("Other123","Normal",fields,plans);
            Check(missing.Custom&&missing.Certain&&!missing.External,"a missing Core provider retains its identity");
            fields.Clear();
            Check(NativeModes.Identify("ThirdParty1","ThirdParty",fields,plans).External&&
                NativeModes.Identify("ThirdParty1","Normal",fields,plans).External&&
                !NativeModes.OwnsMenuSlot("ThirdParty",plans)&&NativeModes.OwnsMenuSlot("Normal",plans)&&NativeModes.OwnsMenuSlot(first.ModeId,plans),
                "foreign reads and deletes stay native while owned slots remain protected");
            fields[NativeModes.WorldIdentity]=NativeModes.WorldSimulation;
            Check(NativeModes.Identify("Normal123","Normal",fields,plans).FitsSlot("Normal"),"confirmed native world identity");
            fields[AdventureModeService.Marker]=first.ModeId;
            Check(!NativeModes.Identify("Normal123","Normal",fields,plans).Certain,"conflicting current identities");

            var source=new AdventureModeService.OrdinaryOrderSource{Provider="AtlasA",Module="Setup",Profile="Active"};
            var legacyOrder=new AdventureModeService.OrdinaryOrder{Save="save",Player="me",Intent="cfg-manual",Revision=1,Request="request"};
            legacyOrder.Digest=AtomicFileStore.Key(JsonConvert.SerializeObject(new object?[]{1,"save","me","cfg-manual",1L,"request",null,null,null,null,null,null}));
            Check(legacyOrder.Valid("save","me")&&!legacyOrder.OwnedBy(source),"legacy manual order must retain its original digest and provenance");
            legacyOrder.Schema=2;legacyOrder.Source=source;legacyOrder.Selection="choice";legacyOrder.Digest=legacyOrder.Identity();
            var reload=JsonConvert.DeserializeObject<AdventureModeService.OrdinaryOrder>(JsonConvert.SerializeObject(legacyOrder))!;
            Check(reload.Valid("save","me")&&reload.OwnedBy(source)&&
                !reload.OwnedBy(new AdventureModeService.OrdinaryOrderSource{Provider="AtlasB",Module="Setup",Profile="Active"})&&
                !reload.OwnedBy(new AdventureModeService.OrdinaryOrderSource{Provider="AtlasA",Module="Other",Profile="Active"}),"reload preserves exact configuration source");
            reload.Source!.Profile=null;
            Check(!reload.Valid("save","me")&&!reload.OwnedBy(source),"mutating the source must invalidate the accepted order");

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
