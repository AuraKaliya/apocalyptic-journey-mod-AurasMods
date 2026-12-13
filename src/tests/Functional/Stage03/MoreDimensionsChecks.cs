using System;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Companions;
using Aura.Core.Companions.Collection;
using System.Reflection;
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
            "Terrias_terrias_polymorph","Terrias_terrias_witch_projection"};
        var published=catalog.GetCardTable(new ContentQuery(scope,ContentKind.Card,pack:pack)).Value.Rows;
        Check(required.OrderBy(x=>x).SequenceEqual(published.Select(row=>row.NativeId).OrderBy(x=>x)),
            "More Dimensions contains exactly its five formal definitions");
        foreach(var key in new[]{"spirit_card_template","spirit_withdraw","projection_role_template","polymorph_role_template","projection_basic_action"})
        {
            var row=catalog.ResolveNative(ContentKind.Card,"Terrias_terrias_"+key,scope).Value;
            Check(!row.Effective.TryGetValue("PackBelong",out var packId)||string.IsNullOrWhiteSpace(packId),"generated card stays out of the pack: "+key);
        }
        var blessing=catalog.ResolveNative(ContentKind.Blessing,"Terrias_terrias_spirit_partner",scope).Value;
        var entry=catalog.ResolveNative(ContentKind.Card,"Terrias_terrias_spirit_card_template",scope).Value;
        Check(blessing.Effective["FightScript"].Contains("EntryCardScript.Blessing")&&entry.Effective["InitScript"].Contains("EntryCardScript.Initialize"),
            "a native blessing requests the fixed card and that card owns its own initialization");
        var profiles=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Terrias.Companions.DimensionCaptureProfiles")).Single(t=>t!=null)!;
        var forms=(CaptureTerminalProfile[])profiles.GetField("Forms",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
        var policy=new CapturePolicy("a","test/book","*",1000,8000).WithTerminalProfiles(forms);
        foreach(var species in new[]{"enemy_10048","enemy_10051","enemy_10052","another"})
        {
            var form=CompanionCaptureService.Form(policy,species,"base")!;
            Check(form.Mode==CaptureRetirementMode.Captured&&(form.DictionaryEntry??species)==(species=="another"?species:"enemy_10048"),
                "capture retains the form with the primary dictionary entry and no death callbacks");
        }
        var assets=new[]{"main/Dict","phase/Idle"};
        Check(NativeCaptureTarget.ArtworkReady("main/","phase",assets.Contains)&&
            !NativeCaptureTarget.ArtworkReady("phase","phase",assets.Contains),"a later phase can use the main dictionary and the current idle sprites");
        var pending=new CaptureOrder{RetirementMode=CaptureRetirementMode.Captured,Status=CaptureStatus.AwaitingIndividual,Passed=true};
        Check(pending.PinsIndividual&&ReplicaRetirement.From(pending).Captured,"a passed roll reserves the physical enemy through changes of form");
        pending.Retired=true;
        Check(!pending.PinsIndividual,"a completed retirement cannot lock a later enemy");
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
        var term=new ExpeditionTerm{Kind=ExpeditionEffect.GivePackCard,Definition=pack,Fallbacks=new[]{required[0]},OfferedCards=new[]{required[2]}};
        var restored=JsonConvert.DeserializeObject<ExpeditionTerm>(JsonConvert.SerializeObject(term))!;
        Check(ExpeditionGrant.FrozenCards(restored.OfferedCards!,required.Contains).SequenceEqual(new[]{required[2]}),"original offer stays frozen");
        restored.OfferedCards=new[]{"missing",required[2]};
        Check(ExpeditionGrant.FrozenCards(restored.OfferedCards,required.Contains).SequenceEqual(new[]{required[2]}),"keep only originally offered live cards");
        var option=new ExpeditionOffer{Id="pack",Terms=new[]{restored}};
        var choice=new ExpeditionDecision{Owner="a",Pool=new[]{option},Offers=new[]{"pack","b","c"},Accepted=true,Source="old"};
        choice.Picks.Add("pack");
        Check(choice.RefreshUnapproved("new",choice.Pool,required.Contains)&&choice.Accepted,"unchanged personal milestone can be authorized");
        restored.OfferedCards=new[]{"missing"};
        choice.Proofs["a"]="paid";
        Check(!choice.RefreshUnapproved("new",choice.Pool,required.Contains)&&choice.Accepted,"a paid milestone must never reopen");
        choice.Proofs.Clear();
        Check(choice.RefreshUnapproved("new",choice.Pool,required.Contains)&&!choice.Accepted&&choice.Picks.Count==0&&choice.Offers[0]=="pack","reopen an exhausted unapproved slot without redrawing the choices");
        Check(choice.Reselect,"an exhausted original remains available across floors");
        var disconnected=new ExpeditionDecision{Owner="offline",Accepted=true,SharedApplied=true,Members=new[]{"offline"},
            Picks={"pack"},Pool=new[]{option},Source="old"};
        Check(disconnected.EmptyPersonalCompletion&&disconnected.RefreshUnapproved("new",disconnected.Pool,required.Contains)&&
            !disconnected.SharedApplied&&disconnected.Reselect,"an empty completion after disconnect can be recovered");
        disconnected.Accepted=true;
        Check(!disconnected.CanComplete(new[]{"host"}),"an absent personal recipient cannot count as paid");
        disconnected.Proofs["offline"]="paid";
        Check(disconnected.CanComplete(new[]{"host"}),"the physical receipt survives a disconnect");
        var pressure=new ExpeditionDecision{Floor=1,Source="old",Required=2,Pool=new[]{new ExpeditionOffer{Id="old"}}};
        Check(pressure.RefreshUnapproved("next",pressure.Pool,required.Contains)&&pressure.Source=="next","unsettled hazards survive a package upgrade");
        pressure.OriginalRoles["p"]="locked";
        Check(!pressure.RefreshUnapproved("latest",pressure.Pool,required.Contains)&&pressure.Source=="next","never migrate a pending participant");
        restored.OfferedCards=null;
        restored.Fallbacks=new[]{"missing",required[2]};
        var upgrade=new ExpeditionOffer{Id="pack",Terms=new[]{term}};
        term.Fallbacks=required;
        Check(choice.RefreshUnapproved("next",new[]{upgrade},required.Contains)&&restored.OfferedCards==null&&restored.Fallbacks.Length==2,
            "legacy fallback preserves its original identities even after removing a definition");
        restored.OfferedCards=Array.Empty<string>();
        Check(ExpeditionGrant.PackCards(restored,true).Length==0,"a disabled original milestone cannot draw fallback cards");
        Check(JsonConvert.DeserializeObject<ExpeditionTerm>("{\"Definition\":\"old-pack\"}")!.OfferedCards==null,"preexisting milestone terms retain legacy admission");
    }

    private static void Check(bool value,string detail)
    {
        if(!value)throw new InvalidOperationException(detail);
    }
}
