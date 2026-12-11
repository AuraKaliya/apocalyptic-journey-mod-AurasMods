using System;
using System.Linq;
using System.Reflection;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Rewards;
using Aura.Tests;
using Newtonsoft.Json;

namespace Aura.Stage03.Tests;

internal static class MoreDimensionsChecks
{
    internal static void Run(ICoreSession session,ScopeRef scope,ContentTableFixture tables)
    {
        const string pack="Terrias_terrias_cardpack_more_dimensions";
        const string morning="Terrias_terrias_cardpack_morning_star_overture";
        var catalog=session.GetService<IContentApi>().Value;
        var required=new[]{"Terrias_terrias_fate_star","Terrias_terrias_heart_change","Terrias_terrias_spirit_ball",
            "Terrias_terrias_polymorph","Terrias_terrias_witch_projection","Terrias_SpiritBall_Ball","Terrias_SpiritArts_Summon",
            "Terrias_SpiritArts_Recall","Terrias_SpiritArts_Heart","Terrias_SpiritArts_Mimic"};
        var published=catalog.GetCardTable(new ContentQuery(scope,ContentKind.Card,pack:pack)).Value.Rows;
        Check(required.All(id=>published.Any(row=>row.NativeId==id)),"published cards retain their own IDs in More Dimensions");
        var survey=catalog.ResolveNative(ContentKind.Card,"Terrias_FieldNotes_Survey",scope).Value;
        Check(survey.Effective["PackBelong"]=="cardpack_1"&&survey.IsLocalPackEnabled==null,"independent Field Notes remains in the native basic pack");
        foreach(var group in new[]{(ContentKind.Blessing,7),(ContentKind.Relic,5)})
        {
            var rows=catalog.ListContributions(new ContentQuery(scope,group.Item1,pack:morning)).Value.Rows;
            Check(rows.Count==group.Item2&&rows.All(r=>r.Id.Provider.Value=="Terrias"&&r.Name.Length>0&&r.Description.Length>0),
                "the archive can resolve the localized morning pack "+group.Item1+" entries and their provider");
        }
        foreach(var key in new[]{"stellar_overture_start","stellar_overture_sustain","stellar_overture_turn","stellar_overture_close","witch_star_score"})
        {
            var row=catalog.ResolveNative(ContentKind.Card,"Terrias_terrias_"+key,scope).Value;
            Check(row.Name.Length>0&&row.Description.Length>0&&
                (!row.Effective.TryGetValue("PackBelong",out var value)||value!=morning),"generated archive card "+key);
        }
        var type=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Terrias.Companions.SpiritVictoryRewards",false)).Single(t=>t!=null)!;
        var offer=(Func<IContentApi,RewardSnapshot,string,string,Result<StepPlan>>)type.GetMethod("Offer",BindingFlags.NonPublic|BindingFlags.Static)!
            .CreateDelegate(typeof(Func<IContentApi,RewardSnapshot,string,string,Result<StepPlan>>));
        var constructor=typeof(RewardSnapshot).GetConstructors(BindingFlags.Instance|BindingFlags.NonPublic).Single();
        RewardSnapshot Snapshot(RewardOrigin origin)=>(RewardSnapshot)constructor.Invoke(new object?[]{scope,scope,null,origin,"Normal","",1L,
            Array.Empty<RewardEntry>(),0,new OperationId("dimensions-fixture")});
        var victory=Snapshot(RewardOrigin.Victory);
        var term=new ExpeditionTerm{Kind=ExpeditionEffect.GivePackCard,Definition=pack,Fallbacks=new[]{required[0]},OfferedCards=new[]{required[5]}};
        var restored=JsonConvert.DeserializeObject<ExpeditionTerm>(JsonConvert.SerializeObject(term))!;
        Check(ExpeditionGrant.PackCards(restored,true).SequenceEqual(new[]{required[5]})&&
            ExpeditionGrant.PackCards(restored,false).SequenceEqual(new[]{required[5]}),"restored recipient and host resolve the same original offer");
        restored.OfferedCards=Array.Empty<string>();
        Check(ExpeditionGrant.PackCards(restored,true).Length==0,"a disabled original milestone cannot draw fallback cards");
        Check(JsonConvert.DeserializeObject<ExpeditionTerm>("{\"Definition\":\"old-pack\"}")!.OfferedCards==null,"preexisting milestone terms retain legacy admission");
        bool? enabled=true;
        tables.PackSelection=id=>id==pack?enabled:null;
        try
        {
            var plan=offer(catalog,victory,"SpiritBall","OfferSpiritBall").Value;
            Check(plan.Steps.Single().LocalId=="SpiritBall","receiver with an active pack gets the new reward");
            Check(offer(catalog,Snapshot(RewardOrigin.Event),"SpiritArts","OfferSpiritArt").Value.Steps.Count==0,"event chests are independent");
            enabled=false;
            Check(offer(catalog,victory,"SpiritArts","OfferSpiritArt").Value.Steps.Count==0&&plan.Steps.Count==1,"later admission leaves the issued plan intact");
            enabled=null;
            Check(offer(catalog,victory,"SpiritBall","OfferSpiritBall").Value.Steps.Count==0,"an unreadable profile creates no empty reward");
        }
        finally{tables.PackSelection=null;}
    }

    private static void Check(bool value,string detail)
    {
        if(!value)throw new InvalidOperationException(detail);
    }
}
