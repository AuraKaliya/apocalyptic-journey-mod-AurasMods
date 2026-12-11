using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Cards;
using HarmonyLib;
using UnityEngine;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    private sealed class Crack
    {
        internal ExpeditionCardRules Rule=null!;
        internal int Count;
        internal readonly PhysicalTagView Tags=new();
    }
    private const string CounterOwner="Aura.Expedition.CrackOwner",CounterValue="Aura.Expedition.CrackCount",
        CounterPlay="Aura.Expedition.CrackPlay",CounterRevision="Aura.Expedition.CrackRevision";
    private static int OriginalCount(DataConfig card,ExpeditionCardRules rule,string stamp)
    {
        string? raw=null;
        if(Matches(card,CounterOwner,stamp))card.Vars.TryGetValue(CounterValue,out raw);
        return int.TryParse(raw,out var count)&&count>0?Math.Min(count,rule.Threshold-1):0;
    }
    private static long CounterVersion(DataConfig card,string stamp)=>Matches(card,CounterOwner,stamp)&&
        card.Vars.TryGetValue(CounterRevision,out var version)&&long.TryParse(version,out var n)&&n>0?n:0;
    private ScopeRef? crackScope;
    private readonly Dictionary<string,Crack> cracks=new(StringComparer.Ordinal);
    private readonly HashSet<string> countedPlays=new(StringComparer.Ordinal);
    private readonly Dictionary<GameObject,(string Id,DataConfig Data)> crackControls=new();
    [ThreadStatic]private static CardItem? selectingNativeUse;
    private void AttachCrackRules()
    {
        patches.Patch(AccessTools.PropertyGetter(typeof(CardItem),nameof(CardItem.Tags)),
            postfix:new HarmonyMethod(typeof(NativeModes),nameof(CrackHandTags)){after=new[]{"Aura.Core.Career.PhysicalHandTags"}});
        patches.Patch(AccessTools.Method(typeof(CommonCardItem),"TryUse"),
            prefix:new HarmonyMethod(typeof(NativeModes),nameof(BeforeCardUseRules)),finalizer:new HarmonyMethod(typeof(NativeModes),nameof(AfterCardUseRules)));
    }
    private static void BeforeCardUseRules(CardItem __instance,out CardItem? __state)
    {__state=selectingNativeUse;selectingNativeUse=__instance;}
    private static void AfterCardUseRules(CardItem? __state)=>selectingNativeUse=__state;
    private static bool Cracked(ExpeditionCardRules rule,IEnumerable<string> tags)=>
        tags.Contains(rule.TrackedTag,StringComparer.Ordinal)||rule.Legacy!=null&&tags.Contains(rule.Legacy.TrackedTag,StringComparer.Ordinal);
    internal void CountExpeditionPlay(ScopeRef scope,OwnerRef owner,string play,string instance,IReadOnlyCollection<string> tags)
    {
        if(ActiveExpedition()!=this||installedPlan?.Expedition?.CardRules is not ExpeditionCardRules rule||
            !World.EncounterBattle.Equals(scope)||FightManager.Instance?.IsFake!=false||!World.HostAccess.HasLocalPlayer||
            !World.HostAccess.LocalPlayer.Equals(owner)||!Cracked(rule,tags))return;
        if(!crackScope.Equals(scope)){EndCardCracks();crackScope=scope;}
        if(!countedPlays.Add(play))return;
        var role=RoleTable.Instance;
        var physical=role!=null&&World.EncounterCards?.Source is NativeCombatCards deck?deck.PermanentSource(role,instance):null;
        string original=physical==null?"":Stamp(OwnerIdentity(role!),physical);
        if(physical!=null&&Matches(physical,CounterOwner,original)&&Matches(physical,CounterPlay,play))return;
        if(!cracks.TryGetValue(instance,out var state))
            cracks[instance]=state=new Crack{Rule=rule,Count=physical==null?0:OriginalCount(physical,rule,original)};
        if(state.Count<state.Rule.Threshold)state.Count++;
        if(physical!=null)
        {
            var version=checked(CounterVersion(physical,original)+1);
            physical.Vars[CounterOwner]=original;physical.Vars[CounterPlay]=play;physical.Vars[CounterRevision]=version.ToString();
            physical.Vars[CounterValue]=(state.Count>=rule.Threshold?0:state.Count).ToString();
            affixDirty=true;
        }
        Diag.For(World.Log, "mode.expedition-card-play")?.Write(
            ("scope", scope.InstanceId), ("play", play), ("player", owner.Id),
            ("card", instance), ("count", state.Count));
    }
    private Crack? CurrentCrack(string? physical)=>physical!=null&&crackScope.HasValue&&World.EncounterBattle.Equals(crackScope)&&
        FightManager.Instance?.IsFake==false&&cracks.TryGetValue(physical,out var state)&&state.Count>=state.Rule.Threshold?state:null;
    private static void CrackHandTags(CardItem __instance,ref HashSet<string> __result)
    {
        var h=current;
        if(h==null||!h.crackScope.HasValue||__instance?.dataConfig==null||!h.World.EncounterBattle.Equals(h.crackScope))return;
        string? id=h.World.EncounterCards?.GetBattleCardId(__instance);
        var control=__instance.gameObject;
        if(id==null&&h.crackControls.TryGetValue(control,out var old)&&ReferenceEquals(old.Data,__instance.dataConfig))id=old.Id;
        var card=h.CurrentCrack(id);
        if(card==null||!Cracked(card.Rule,__result))return;
        h.crackControls[control]=(id!,__instance.dataConfig);
        var rule=card.Rule;var hidden=rule.Legacy!=null?new[]{rule.TrackedTag,rule.Legacy.TrackedTag}:new[]{rule.TrackedTag};
        // A transform can bind two independent controls to the very same permanent DataConfig. Only its original
        // battle identity may consume that permanent object. The other physical card still uses native battle burning.
        if(ReferenceEquals(selectingNativeUse,__instance)&&rule.TemporaryTag=="Fragmented"&&!__result.Contains(rule.TemporaryTag)&&
            id!=__instance.dataConfig.InstanceID&&RoleTable.Instance is RoleTable owner&&
            owner.cardList.Concat(owner.UnCardList).Any(x=>ReferenceEquals(x,__instance.dataConfig)))
        {
            __result=new HashSet<string>(card.Tags.Merge(__result,new[]{rule.TemporaryTag},hidden),StringComparer.Ordinal);
            __result.Remove(rule.TemporaryTag);__result.Add("Burnout");return;
        }
        __result=card.Tags.Merge(__result,new[]{rule.TemporaryTag},hidden);
    }
    internal IEnumerable<string> PileCrackTags(string physical,IEnumerable<string> source)
    {
        var state=CurrentCrack(physical);if(state==null)return source;
        var tags=source.ToArray();var rule=state.Rule;if(!Cracked(rule,tags))return tags;
        var hidden=rule.Legacy!=null?new[]{rule.TrackedTag,rule.Legacy.TrackedTag}:new[]{rule.TrackedTag};
        return state.Tags.Merge(tags,new[]{rule.TemporaryTag},hidden).ToArray();
    }
    internal void EndCardCracks(ScopeRef? closing=null)
    {
        if(closing.HasValue&&!crackScope.Equals(closing))return;
        crackScope=null;cracks.Clear();countedPlays.Clear();crackControls.Clear();
    }
}
