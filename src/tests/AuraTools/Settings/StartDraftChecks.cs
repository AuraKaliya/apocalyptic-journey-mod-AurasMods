using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Content.Catalog;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Operations;
using Newtonsoft.Json.Linq;

namespace Aura.Content.Tests;

internal static class StartDraftChecks
{
    internal static void Run(Assembly runtime)
    {
        var profileType=runtime.GetType("AuraTools.Storage.StartProfile",true)!;
        var validationType=runtime.GetType("AuraTools.Presentation.OrdinaryStartValidation",true)!;
        var check=validationType.GetMethod("Check",BindingFlags.Static|BindingFlags.NonPublic)!;
        var blocked=validationType.GetProperty("Blocked",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var resolve=profileType.GetMethod("Resolve",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var candidate=typeof(OpeningCandidate).GetConstructors(BindingFlags.Instance|BindingFlags.NonPublic).Single();
        OpeningCandidate Known(string id)=>(OpeningCandidate)candidate.Invoke(new object[]{id,id,1});
        var catalog=new Dictionary<StartSlot,IReadOnlyList<OpeningCandidate>>
        {
            [StartSlot.Career]=new[]{Known("chosen-career")},[StartSlot.Deck]=new[]{Known("owned-card")},
            [StartSlot.Relics]=new[]{Known("owned-relic")}
        };
        var saved=JObject.Parse(@"{'enabled':true,'perRole':true,
            'global':{'cardsMode':'replace','cards':['missing-card'],'relicsMode':'replace','relics':['owned-relic']},
            'roles':[{'role':'chosen-career','cardsMode':'replace','cards':['owned-card'],'relicsMode':'inherit','relics':[]}] }");
        void Verify(bool shouldBlock,string? expectedCard)
        {
            var profile=saved.ToObject(profileType)!;
            var before=JToken.FromObject(profile);
            var checkedDraft=check.Invoke(null,new object[]{profile,catalog,true})!;
            var choice=(OrdinaryStartChoice)resolve.Invoke(profile,new object[]{"chosen-career",new Func<StartSlot,string,bool>((slot,id)=>catalog[slot].Any(c=>c.Id==id))})!;
            if((bool)blocked.GetValue(checkedDraft)! != shouldBlock||choice.Deck?.Single()!=expectedCard||
                choice.Relics?.Single()!="owned-relic"||!JToken.DeepEquals(before,JToken.FromObject(profile)))
                throw new InvalidOperationException("Custom start must diagnose the selected career's effective slots and preserve the original draft.");
        }
        Verify(false,"owned-card");
        saved["roles"]![0]!["cardsMode"]="inherit";
        Verify(false,null);
        saved["roles"]![0]!["cardsMode"]="replace";
        saved["perRole"]=false;
        Verify(false,null);

        bool Blocks(bool equipment=true)
        {
            var model=saved.ToObject(profileType)!;
            return (bool)blocked.GetValue(check.Invoke(null,new object[]{model,catalog,equipment}))!;
        }
        void Assert(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
        Assert(!Blocks(false),"disabled equipment only warns");
        saved["perRole"]=true;
        ((JArray)saved["roles"]!).Add(JObject.Parse(@"{'role':'retired','cardsMode':'replace','cards':['lost'],'relicsMode':'inherit','relics':[]}"));
        Assert(!Blocks(),"a dormant career and fully overridden global defaults never block");
        catalog[StartSlot.Career]=new[]{Known("chosen-career"),Known("second")};
        Assert(!Blocks(),"missing entries must not block departure");
        var global=saved["global"]!;
        global["cards"]=new JArray();Assert(Blocks(),"replace cannot silently mean empty");
        global["cardsMode"]="empty";Assert(!Blocks(),"explicit empty");
        global["cardsMode"]="replace";global["cards"]=new JArray(Enumerable.Repeat("owned-card",150));
        Assert(!Blocks(),"150 repeated cards");
        ((JArray)global["cards"]!).Add("owned-card");
        Assert(Blocks(),"151 cards rejected without truncation");
        global["cards"]=new JArray("missing","owned-card");Verify(false,"owned-card");
        global["relics"]=new JArray("owned-relic","owned-relic");
        Assert(Blocks(),"duplicate relic blocks the effective inherited slot");
        saved["enabled"]=false;Assert(!Blocks(),"a disabled plan is only diagnostic");
        saved["enabled"]=true;global["relics"]=new JArray("owned-relic");

        // Exercise the very two-snapshot transition used by the system file writer.
        var workspace=runtime.GetType("AuraTools.Storage.StartWorkspace",true)!;
        var method=workspace.GetMethod("Update",BindingFlags.Instance|BindingFlags.NonPublic)!;
        object Change(object state,object? model,bool apply=false,bool disable=false)=>
            method.Invoke(state,new object?[]{model,apply,disable})!;
        var applied=Change(Activator.CreateInstance(workspace)!,saved.ToObject(profileType),apply:true);
        global["cards"]=new JArray("new-missing");
        var draft=Change(applied,saved.ToObject(profileType));
        var current=JObject.FromObject(draft);
        Assert((long)current["appliedRevision"]! ==1&&(string?)current["applied"]!["global"]!["cards"]![1]=="owned-card"&&
            (string?)current["draft"]!["global"]!["cards"]![0]=="new-missing","a draft cannot publish or alias active state");
        var off=JObject.FromObject(Change(draft,null,disable:true));
        Assert(!(bool)off["applied"]!["enabled"]!&&(long)off["appliedRevision"]! ==2&&
            JToken.DeepEquals(current["draft"],off["draft"])&&(string?)off["applied"]!["global"]!["cards"]![1]=="owned-card","disable retains both snapshots");
        var attempts=new AdventureModeService.OpeningAttempts();
        string original=attempts.Intent("job");
        attempts.Finish("job",OperationStatus.NeedsReconciliation);
        Assert(attempts.Intent("job")==original,"uncertain delivery must retain the original intent");
        attempts.Finish("job",OperationStatus.Rejected);
        string retry=attempts.Intent("job");
        Assert(retry!=original&&attempts.Intent("another")=="another","retry a definite rejection without touching other orders");
        attempts.Finish("job",OperationStatus.Committed);
        Assert(attempts.Intent("job")==retry,"committed authorizations cannot reroll");
        var effective=GameContentBoundary.MergePacks(new[]{"old","hidden","cardpack_13"},new[]{"old","next"},new[]{"next"},false);
        Assert(effective.SetEquals(new[]{"hidden","next"}),"use live visible packs and preserve hidden choices before the panel closes");
        Assert(GameContentBoundary.MergePacks(effective,new[]{"next"},Array.Empty<string>(),true).SetEquals(new[]{"hidden","cardpack_13"}),"online pack is controlled by the host game");
    }
}
