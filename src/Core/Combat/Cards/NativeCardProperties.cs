using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using HarmonyLib;
using Aura.Core.Content.Catalog;
using Witch.Core;
using Witch.UI.Window;

namespace Aura.Core.Combat.Cards;

internal sealed partial class NativeCombatCards
{
    private const string PropertyPatch="Aura.Core.CardContributions";
    private Harmony? propertyHooks;
    private readonly Dictionary<string,PhysicalTagView> propertyViews=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> provenOrigins=new(StringComparer.Ordinal);
    private readonly Dictionary<string,(string[] Add,HashSet<string> Hide,string Suffix)> overlays=new(StringComparer.Ordinal);

    internal string? ProvenOrigin(string id)=>provenOrigins.TryGetValue(id,out var original)?original:null;

    private void EnsurePropertyHooks()
    {
        if(propertyHooks!=null)return;
        var method=AccessTools.PropertyGetter(typeof(CardItem),"Tags")??throw new MissingMethodException("CardItem.Tags");
        var harmony=new Harmony(PropertyPatch);
        harmony.Patch(method,postfix:new HarmonyMethod(typeof(NativeCombatCards),nameof(EffectiveTags)){priority=Priority.Last});
        propertyHooks=harmony;
        var check=AccessTools.Method(typeof(ScriptExecutor),nameof(ScriptExecutor.TagCheck),new[]{typeof(IDataConfig),typeof(string)})
            ??throw new MissingMethodException("ScriptExecutor.TagCheck");
        harmony.Patch(check,postfix:new HarmonyMethod(typeof(NativeCombatCards),nameof(CheckedTag)){priority=Priority.Last});
    }
    private static void EffectiveTags(CardItem __instance,ref HashSet<string> __result)
    {
        var h=current;
        if(h==null || __instance==null || __instance.dataConfig==null || __result==null)return;
        try
        {
            if(!h.IsLocalBattle(h.world.Player))return;
            var id=h.KnownControl(__instance);
            // Native use can still query Tags after removing the control from the hand.
            // Never transfer the binding to a pooled control with another data object.
            if(id==null&&h.bindings.TryGetValue(__instance.gameObject,out var prior)&&
                h.known.TryGetValue(prior,out var original)&&ReferenceEquals(original,__instance.dataConfig))id=prior;
            if(id!=null)__result=h.ProjectTags(id,__result,__instance);
        }
        catch(Exception error){Diag.For(h.world.Log,"combat.tags-unavailable")?.Write(("reason",error.GetBaseException()));}
    }
    // TagCheck refreshes the manager's raw set directly. Preserve the projection seat's
    // prefix result and leave shared native rows alone when no physical card is identifiable.
    private static void CheckedTag(IDataConfig __0,string __1,bool __runOriginal,ref bool __result)
    {
        var h=current;
        if(!__runOriginal||h==null||__0 is not DataConfig data)return;
        try
        {
            if(!h.IsLocalBattle(h.world.Player)||FightCardManager.Instance is not {} deck||
                !deck.CardTags.TryGetValue(data,out var raw)||raw==null)return;
            if(PhysicalTagView.UniqueReference(h.known,data) is string physical)__result=h.ProjectTags(physical,raw,null).Contains(__1);
        }
        catch(Exception error){Diag.For(h.world.Log,"combat.tags-unavailable")?.Write(("reason",error.GetBaseException()));}
    }
    internal bool HasAddedTag(string id,string tag)=>overlays.TryGetValue(id,out var row)&&row.Add.Contains(tag);
    // Resolve each layer once. A final suppression must win even for an innate or copied tag.
    private HashSet<string> ProjectTags(string id,HashSet<string> native,CardItem? item)
    {
        if(world.CareerPhysicalTags!=null)native=world.CareerPhysicalTags(id,native);
        if(world.ProjectModeTags!=null)native=world.ProjectModeTags(id,native,item);
        if(!overlays.TryGetValue(id,out var row) || row.Add.Length==0 && row.Hide.Count==0)return native;
        if(!propertyViews.TryGetValue(id,out var view))propertyViews.Add(id,view=new PhysicalTagView());
        return view.Merge(native,row.Add,row.Hide);
    }
    internal void RefreshHandTags(string id)
    {
        // Refresh is a view operation. CardItem.DataUpdate runs InitScript, so do not call it
        // merely to attach, withdraw or consume a tag.
        try
        {
            var item=ControlById(id);
            if(item!=null)DrawProperties(item,true);
        }
        catch(Exception error){Diag.For(world.Log,"combat.tags-unavailable")?.Write(("reason",error.GetBaseException()));}
    }
    internal static bool TryBattlePresentation(CardItem item,out HashSet<string> tags,out string suffix)
    {
        var h=current;
        tags=null!;suffix="";
        if(h==null||item==null||item.dataConfig==null||!h.IsLocalBattle(h.world.Player))return false;
        string? id;
        if(item is DisplayCard preview)
        {
            if(preview.GetComponentInParent<DeckUI>()==null)return false;
            id=PhysicalTagView.UniqueReference(h.known,item.dataConfig);
            if(id==null||!h.InPile(id))return false;
        }
        else if((id=h.KnownControl(item))==null)return false;
        // Reading CardItem.Tags during payment closes the native price window.
        tags=h.EffectiveTagSet(id,item.dataConfig,null);
        if(h.overlays.TryGetValue(id,out var row))suffix=row.Suffix;
        return true;
    }
    private void DrawProperties(CardItem item,bool force=false)
    {
        if(!TryBattlePresentation(item,out var tags,out var suffix))return;
        var data=item.dataConfig;
        bool Formatted(string key)=>data.Vars.TryGetValue(key,out var raw)&&raw!=null&&raw.IndexOfAny(NonCommaSeparators)>=0;
        if(!force&&suffix.Length==0&&!Formatted("Tag")&&!Formatted("SpecialTag")&&
           data.FaceKey("Icon")=="Icon"&&PhysicalTagView.MatchesNative(NativeTags(data),tags))return;
        NativeCardViews.ShowBattleMessage(item,tags,suffix);
    }
    private static readonly char[] NonCommaSeparators={'|','，',';','；'};
    internal void RefreshProperties(string id)
    {
        var rows=world.ActiveProperties?.List(id);
        if(rows==null || rows.Length==0){propertyViews.Remove(id);overlays.Remove(id);}
        else
        {
            var hidden=rows.Where(x=>x.Spec.Kind==CardContributionKind.SuppressTag).Select(x=>x.Spec.Value).ToHashSet(StringComparer.Ordinal);
            var added=rows.Where(x=>x.Spec.Kind==CardContributionKind.AddTag&&!hidden.Contains(x.Spec.Value)).Select(x=>x.Spec.Value).ToArray();
            var lines=rows.Where(x=>x.Spec.Kind==CardContributionKind.DescriptionLine).Select(x=>x.Spec.Value).ToArray();
            overlays[id]=(added,hidden,lines.Length==0?"":"\n"+string.Join("\n",lines));
        }
        if(!IsLocalBattle(world.Player))return;
        var item=ControlById(id);
        if(item!=null){DrawProperties(item,true);DrawCost(item,true);}
    }
}
