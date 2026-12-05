using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using HarmonyLib;
using UnityEngine;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class TagSource
        {
            internal readonly HashSet<string> Tags,Once;
            internal TagSource(Marked award){Tags=new HashSet<string>(award.Tags,StringComparer.Ordinal);Once=new HashSet<string>(award.Once,StringComparer.Ordinal);}
        }
        private sealed class PhysicalTags
        {
            internal readonly Dictionary<string,TagSource> Sources=new Dictionary<string,TagSource>(StringComparer.Ordinal);
            private readonly HashSet<string> view=new HashSet<string>(StringComparer.Ordinal),last=new HashSet<string>(StringComparer.Ordinal),
                externalAdded=new HashSet<string>(StringComparer.Ordinal),externalRemoved=new HashSet<string>(StringComparer.Ordinal);
            internal HashSet<string> Merge(HashSet<string> native)
            {
                // Preserve other callers' edits to this particular control's returned tag set across subsequent reads.
                foreach(var added in view.Except(last)){externalRemoved.Remove(added);externalAdded.Add(added);}
                foreach(var removed in last.Except(view)){externalAdded.Remove(removed);externalRemoved.Add(removed);}
                view.Clear();view.UnionWith(native);view.UnionWith(externalAdded);view.ExceptWith(externalRemoved);
                foreach(var source in Sources.Values)view.UnionWith(source.Tags);
                last.Clear();last.UnionWith(view);return view;
            }
        }
        private const string PhysicalTagPatch="Aura.Core.Career.PhysicalHandTags";
        private Harmony? tagHarmony;
        private readonly Dictionary<(ScopeRef Scope,string Physical),PhysicalTags> physicalTags=new Dictionary<(ScopeRef,string),PhysicalTags>();
        private readonly Dictionary<GameObject,(ScopeRef Scope,string Physical,DataConfig Data)> taggedControls=new Dictionary<GameObject,(ScopeRef,string,DataConfig)>();
        private readonly Dictionary<(ScopeRef Scope,string Play),(string Physical,string[] Sources)> usedTagSources=new Dictionary<(ScopeRef,string),(string,string[])>();
        private void AttachPhysicalTags()
        {
            if(tagHarmony!=null)return;
            var harmony=new Harmony(PhysicalTagPatch);
            var method=AccessTools.PropertyGetter(typeof(CardItem),"Tags")??throw new MissingMethodException("CardItem.Tags");
            harmony.Patch(method,postfix:new HarmonyMethod(typeof(CareerRuleService),nameof(ReadPhysicalTags)));
            tagHarmony=harmony;
        }
        private static void ReadPhysicalTags(CardItem __instance,ref HashSet<string> __result)
        {
            var host=CareerScriptBridge.Current;
            if(host==null||__instance==null||__instance.dataConfig==null||__result==null||host.physicalTags.Count==0)return;
            try
            {
                var obj=__instance.gameObject;
                if(host.cards.Current is not ScopeRef scope)return;
                string? physical=host.cards.GetBattleCardId(__instance);
                if(physical==null&&host.taggedControls.TryGetValue(obj,out var existing)&&existing.Scope.Equals(scope)&&ReferenceEquals(existing.Data,__instance.dataConfig))
                    physical=existing.Physical;
                if(physical==null||!host.physicalTags.TryGetValue((scope,physical),out var tags))return;
                host.taggedControls[obj]=(scope,physical,__instance.dataConfig);
                __result=tags.Merge(__result);
            }
            catch(Exception e){host.log("event=career.card-tags-unavailable reason="+e.GetBaseException().Message);}
        }
        private void ApplyPhysicalTags(ScopeRef scope,string physical,CardItem item,string fact,Marked mark)
        {
            if(!physicalTags.TryGetValue((scope,physical),out var tags))physicalTags[(scope,physical)]=tags=new PhysicalTags();
            if(!tags.Sources.ContainsKey(fact))tags.Sources.Add(fact,new TagSource(mark));
            taggedControls[item.gameObject]=(scope,physical,item.dataConfig);item.DataUpdate();
        }
        private void ReserveHandMark(ScopeRef scope,string play,string physical)
        {
            if(physicalTags.TryGetValue((scope,physical),out var tags))
                usedTagSources[(scope,play)]=(physical,tags.Sources.Where(x=>x.Value.Once.Overlaps(x.Value.Tags)).Select(x=>x.Key).ToArray());
        }
        private void ConsumeHandMark(ScopeRef scope,string play,string physical)
        {
            if(!usedTagSources.TryGetValue((scope,play),out var captured)||captured.Physical!=physical)return;
            usedTagSources.Remove((scope,play));
            if(physicalTags.TryGetValue((scope,physical),out var tags))
                foreach(var key in captured.Sources)if(tags.Sources.TryGetValue(key,out var source))source.Tags.ExceptWith(source.Once);
        }
        private void ReleasePhysicalTags(ScopeRef scope)
        {
            foreach(var key in physicalTags.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())physicalTags.Remove(key);
            foreach(var key in usedTagSources.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())usedTagSources.Remove(key);
            foreach(var key in taggedControls.Where(k=>k.Value.Scope.Equals(scope)).Select(k=>k.Key).ToArray())taggedControls.Remove(key);
        }
        private void ClosePhysicalTags(){tagHarmony?.UnpatchAll(PhysicalTagPatch);tagHarmony=null;taggedControls.Clear();usedTagSources.Clear();physicalTags.Clear();}
    }
}
