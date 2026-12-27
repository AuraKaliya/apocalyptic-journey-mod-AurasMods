#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Registration;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Networking;
using Aura.Core.Networking.Commands;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Adventure.Tests
{
    internal static class ModeSnapshotChecks
    {
        private static void Check(bool value,string failure)
        { if (!value) throw new Exception(failure); }

        private static ModeSpec Read(string json) =>
            ((AdventureModePoints.Declaration)RegistrationData.Thaw(json,typeof(AdventureModePoints.Declaration))!).Spec;

        internal static ModeSpec RoundTrip(ModeSpec spec)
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

        private static void CheckReceiptPoll()
        {
            NetworkMembership Room(string id,long generation)=>new NetworkMembership(id,generation,"host","owner",new[]{"host","owner"},false);
            var room=Room("first",1);
            var poll=new NetworkReceiptPoll(new NetworkTicket("original"),room,TimeSpan.Zero);
            bool Query(int t,NetworkMembership member,OperationStatus status=OperationStatus.Accepted)=>
                poll.QueryDue(member,TimeSpan.FromSeconds(t),status);
            Check(!Query(0,room)&&!Query(1,Room("first",2))&&!Query(1,Room("second",1))&&!Query(1,NetworkMembership.Offline),
                "A lost career or draw receipt was queried in another room or generation.");
            foreach(int second in new[]{1,3,7,15,23})
                Check(!Query(second-1,room)&&!Query(second,room,OperationStatus.Committed)&&Query(second,room)&&!Query(second,room),
                    "An accepted command lost its original query schedule or was queried after a local decision.");
        }

        internal static void Run()
        {
            CheckReceiptPoll();
            var plain = RoundTrip(new ModeSpec("Standard","Standard","Normal",Array.Empty<ModeSectionSpec>()));
            Check(plain.Route==null && plain.Preparation==null && plain.BattleRules==null && plain.Expedition==null,
                "An unconfigured mode should not opt into extra features.");
            bool NativeSlot(string name,bool origin=false)=>NativeModes.ClaimsUncertainSlot("Normal",name,"Normal","Normal",origin);
            Check(!NativeSlot("ThirdParty123")&&NativeSlot("Normal999")&&NativeSlot("ThirdParty123",true),
                "A foreign save using the Normal base must not reserve the native slot without a matching filename or world identity.");
            var inMenu=RoundTrip(plain.WithMenuOrder(10));
            Check(plain.MenuOrder==100 && inMenu.MenuOrder==10,"Menu order must not mutate an existing declaration.");

            var first=new ModePlan("AuraMode.AtlasA.Standard","AtlasA",inMenu,new Revision(1));
            var second=new ModePlan("AuraMode.AtlasB.Standard","AtlasB",plain,new Revision(1));
            var plans=new[]{first,second};
            var fields=new Dictionary<string,string>{{AdventureModeService.Marker,first.ModeId}};
            var found=NativeModes.Identify("Normal123","Normal",fields,plans);
            Check(found.CustomMode==first.ModeId&&found.FitsSlot(first.ModeId)&&!found.FitsSlot("Normal"),
                "The managed marker identifies the owner of a save in a Normal wrapper.");
            Check(!NativeModes.Identify("Other123",second.ModeId,fields,plans).Certain&&
                NativeModes.ClaimsUncertainSlot(second.ModeId,"Other123",first.ModeId,second.ModeId,false),
                "Conflicting current identities reserve the affected save slot.");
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
            var order=new AdventureModeService.OrdinaryOrder{Schema=2,Save="save",Player="me",Intent="cfg-manual",Revision=1,
                Request="request",Source=source,Selection="choice"};
            order.Digest=order.Identity();
            var reload=JsonConvert.DeserializeObject<AdventureModeService.OrdinaryOrder>(JsonConvert.SerializeObject(order))!;
            Check(reload.Valid("save","me")&&reload.OwnedBy(source)&&
                !reload.OwnedBy(new AdventureModeService.OrdinaryOrderSource{Provider="AtlasB",Module="Setup",Profile="Active"})&&
                !reload.OwnedBy(new AdventureModeService.OrdinaryOrderSource{Provider="AtlasA",Module="Other",Profile="Active"}),"reload preserves exact configuration source");
            reload.Source!.Profile=null;
            Check(!reload.Valid("save","me")&&!reload.OwnedBy(source),"mutating the source must invalidate the accepted order");

            var randomSource=new AdventureModeService.OrdinaryOrderSource{Provider="Tools",Module="Setup",Profile="RandomOption"};
            var priorOrder=new AdventureModeService.OrdinaryOrder{Schema=2,Save="save",Player="me",Revision=1,Source=randomSource,
                Selection=new string('a',32)+new string('b',32),RandomCareer="hero",RandomFamiliar="pet"};
            var changed=new AdventureModeService.OrdinaryOrder{Save="save",Player="me",Source=randomSource,
                Selection=new string('a',32)+new string('c',32),CareerPool=new[]{"hero"},PartnerPool=new[]{"pet"}};
            changed.KeepRevealed(priorOrder);
            Check(changed.Career=="hero"&&changed.Familiar==null,"changing the familiar rerolled the revealed career");
            changed.Career=changed.RandomCareer=null;
            changed.Selection=new string('d',32)+new string('b',32);
            changed.KeepRevealed(priorOrder);
            Check(changed.Career==null&&changed.Familiar=="pet","changing the career rerolled the revealed familiar");
            changed.Player="other";changed.Familiar=changed.RandomFamiliar=null;
            changed.KeepRevealed(priorOrder);
            Check(changed.Familiar==null,"a different owner inherited a revealed familiar");

            var effect = new EncounterEffect(EncounterEffectKind.AddBuff,EncounterTarget.Actor,2,"AtlasA_Sun");
            var encounter = new ModeEncounter("AtlasA_Boss","AtlasA_Trait",new[]{effect},new[]{
                new EncounterAction("AtlasA_Action",EncounterTarget.Selected,1,3,"hurt",5,new[]{effect})});
            var pages = new RouteDialogue("AtlasA_page1","AtlasA_page4");
            var ending = new ModeFinale("AtlasA_a","AtlasA_b","AtlasA_key",pages,pages,pages,
                new Dictionary<string,int>{{"stacks",17}});
            var route = new ModeRoute(new[]{new FixedRouteNode(2,4,RouteNodeKind.Encounter,"fight","AtlasA_a")},
                new[]{encounter},ending);
            var solar = RoundTrip(new ModeSpec("Solar","Solar","Normal",Array.Empty<ModeSectionSpec>(),null,route)
                .WithPreparation(new OpeningPreparation(11,50,new Dictionary<int,int>{{1,2},{3,1}})
                    .WithCardPacks("sun","SUN")
                    .WithStory(new OpeningStory(pages,true)))
                .WithBattleRules(new ModeBattleRules(300,new ModeRelicReward(1,new[]{2},new[]{"excluded"}))));
            Check(solar.Route?.Finale?.Counters["stacks"]==17 && solar.Preparation?.Story?.Pages.First==pages.First
                && solar.Preparation.AdditionalCardPacks.Single()=="sun"
                && solar.Preparation.BlessingsPerTier[3]==1 && solar.BattleRules?.EnemyInitialHealthPercent==300,
                "Route, preparation, story or battle rules disappeared.");

            var curve = new ExpeditionStatCurve(0.5,0.1,2,3,4,5,6,7,8,9,10);
            var rewards = new[]{new ExpeditionVictoryReward(2,true,7,3,new[]{new[]{2,4}})};
            var option = new ExpeditionOption("gift","Gift",new ExpeditionChoiceEffect(ExpeditionEffect.GiveGold,12));
            var enemies = new ExpeditionEnemies("Pressure",new[]{new ExpeditionBuff("turn")},new[]{new ExpeditionBuff("evolve")},true,new[]{encounter});
            var expedition = new ModeExpedition(3,21,14,new[]{"early"},new[]{"late"})
                .WithThemes(new[]{new ExpeditionTheme("autumn","Autumn","pack")})
                .WithChoices(new ExpeditionChoices(10,11,12,13,14,15,new[]{option},new[]{option}))
                .WithCombat(new ExpeditionCombat(6,curve,curve,rewards))
                .WithCardRules(new ExpeditionCardRules("new","tracked","temp",5))
                .WithEnemies(enemies.WithDeckIntents(new[]{new ExpeditionDeckIntent("intent","card",2)
                    .WithCardHealth(new ExpeditionCardHealth(4,6,8))}));
            var restored = RoundTrip(plain.WithExpedition(expedition)).Expedition!;
            Check(restored.Choices?.EndlessPressureMinimum==13 && restored.Choices.EndlessPressurePerVictory==14
                && restored.Combat?.Rewards.Single().CardChoices==7 && restored.Enemies?.DeckIntents.Single().CardHealth?.EnemyGrowthPercent==8,
                "Pressure values, victory choices or enemy deck effects changed.");
            var previous = RoundTrip(plain.WithExpedition(new ModeExpedition(3,21,14).WithEnemies(enemies))).Expedition!;
            Check(previous.Enemies?.DeckIntents.Count==0 && previous.Themes.Count==0 && previous.CardRules==null,
                "Expeditions without enemy card programs must stay empty.");
        }
    }
}
