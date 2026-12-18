using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Cards;
using HarmonyLib;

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
    [ThreadStatic]private static CardItem? selectingNativeUse;
    private void AttachCrackRules()
    {
        patches.Patch(AccessTools.Method(typeof(CommonCardItem),"TryUse"),
            prefix:new HarmonyMethod(typeof(NativeModes),nameof(BeforeCardUseRules)),finalizer:new HarmonyMethod(typeof(NativeModes),nameof(AfterCardUseRules)));
    }
    private static void BeforeCardUseRules(CardItem __instance,out CardItem? __state)
    {__state=selectingNativeUse;selectingNativeUse=__instance;}
    private static void AfterCardUseRules(CardItem? __state)=>selectingNativeUse=__state;
    private static bool Cracked(ExpeditionCardRules rule,IEnumerable<string> tags)=>
        tags.Contains(rule.TrackedTag,StringComparer.Ordinal);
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
    // Same transformation for hand, piled cards, display and copies. The special native use
    // substitution only protects a second physical card sharing the original adventure row.
    internal HashSet<string> CrackTags(string id,HashSet<string> source,CardItem? item)
    {
        var card=CurrentCrack(id);
        if(card==null||!Cracked(card.Rule,source))return source;
        var rule=card.Rule;
        var tags=card.Tags.Merge(source,new[]{rule.TemporaryTag},new[]{rule.TrackedTag});
        if(item!=null&&ReferenceEquals(selectingNativeUse,item)&&rule.TemporaryTag=="Fragmented"&&!source.Contains(rule.TemporaryTag)&&
            id!=item.dataConfig.InstanceID&&RoleTable.Instance is RoleTable owner&&
            owner.cardList.Concat(owner.UnCardList).Any(x=>ReferenceEquals(x,item.dataConfig)))
        {
            var copy=new HashSet<string>(tags,StringComparer.Ordinal);
            copy.Remove(rule.TemporaryTag);copy.Add("Burnout");return copy;
        }
        return tags;
    }
    internal void EndCardCracks(ScopeRef? closing=null)
    {
        if(closing.HasValue&&!crackScope.Equals(closing))return;
        crackScope=null;cracks.Clear();countedPlays.Clear();
    }
}
