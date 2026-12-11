using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Adventure.Modes;
using Newtonsoft.Json.Linq;

namespace Aura.Stage03.Tests;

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
        var saved=JObject.Parse(@"{'enabled':true,'perRole':true,'career':'chosen-career',
            'global':{'cardsMode':'replace','cards':['missing-card'],'relicsMode':'replace','relics':['owned-relic']},
            'roles':[{'role':'chosen-career','cardsMode':'replace','cards':['owned-card'],'relicsMode':'inherit','relics':[]}] }");
        void Verify(bool shouldBlock,string expectedCard)
        {
            var profile=saved.ToObject(profileType)!;
            var before=JToken.FromObject(profile);
            var checkedDraft=check.Invoke(null,new object[]{profile,catalog,true,false})!;
            var choice=(OrdinaryStartChoice)resolve.Invoke(profile,new object[]{"chosen-career",true,false})!;
            if((bool)blocked.GetValue(checkedDraft)! != shouldBlock||choice.Deck?.Single()!=expectedCard||
                choice.Relics?.Single()!="owned-relic"||!JToken.DeepEquals(before,JToken.FromObject(profile)))
                throw new InvalidOperationException("Custom start must diagnose the selected career's effective slots and preserve the original draft.");
        }
        Verify(false,"owned-card");
        saved["roles"]![0]!["cardsMode"]="inherit";
        Verify(true,"missing-card");
        saved["roles"]![0]!["cardsMode"]="replace";
        saved["perRole"]=false;
        Verify(true,"missing-card");
    }
}
