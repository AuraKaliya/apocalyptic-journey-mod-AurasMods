using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using HarmonyLib;
using TMPro;
using Witch.Core;
using Witch.UI.Window;

namespace Aura.Core.Combat.Cards;

internal sealed partial class NativeCombatCards
{
    private const string PropertyPatch="Aura.Core.CardContributions";
    private Harmony? propertyHooks;
    private readonly Dictionary<string,PhysicalTagView> propertyViews=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> provenOrigins=new(StringComparer.Ordinal);
    private readonly Dictionary<string,(TMP_Text Text,string Rendered,string Base)> displayedLines=new(StringComparer.Ordinal);
    private readonly Dictionary<string,(string[] Add,HashSet<string> Hide,string Suffix)> overlays=new(StringComparer.Ordinal);
    private bool hasProperties;

    internal string? ProvenOrigin(string id)=>provenOrigins.TryGetValue(id,out var original)?original:null;

    internal void EnsurePropertyHooks()
    {
        if(propertyHooks!=null)return;
        var method=AccessTools.PropertyGetter(typeof(CardItem),"Tags")??throw new MissingMethodException("CardItem.Tags");
        var harmony=new Harmony(PropertyPatch);
        harmony.Patch(method,postfix:new HarmonyMethod(typeof(NativeCombatCards),nameof(EffectiveTags)){priority=Priority.Last});
        propertyHooks=harmony;
    }
    private static void EffectiveTags(CardItem __instance,ref HashSet<string> __result)
    {
        var h=current;
        if(h==null || !h.hasProperties || __instance==null || __instance.dataConfig==null || __result==null)return;
        try
        {
            if(!h.IsLocalBattle(h.world.Player))return;
            var id=h.KnownControl(__instance);
            if(id!=null)__result=h.MergeTags(id,__result);
        }
        catch(Exception error){Diag.For(h.world.Log,"combat.tags-unavailable")?.Write(("reason",error.GetBaseException()));}
    }
    private HashSet<string> MergeTags(string id,HashSet<string> native)
    {
        if(!overlays.TryGetValue(id,out var row) || row.Add.Length==0 && row.Hide.Count==0)return native;
        if(!propertyViews.TryGetValue(id,out var view))propertyViews.Add(id,view=new PhysicalTagView());
        return view.Merge(native,row.Add,row.Hide);
    }
    private void DrawProperties(CardItem item)
    {
        if(!hasProperties && displayedLines.Count==0)return;
        if(!IsLocalBattle(world.Player) || KnownControl(item) is not string id)return;
        var text=item.transform.Find("Front/字体/msgTxt")?.GetComponent<TMP_Text>();
        if(text==null)return;
        string original=text.text??"";
        if(displayedLines.TryGetValue(id,out var last) && ReferenceEquals(last.Text,text) && original==last.Rendered)
            original=last.Base;
        string suffix=overlays.TryGetValue(id,out var row)?row.Suffix:"";
        if(suffix.Length==0)displayedLines.Remove(id);else displayedLines[id]=(text,original+suffix,original);
        if(text.text!=original+suffix)text.text=original+suffix;
    }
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
        hasProperties=overlays.Count!=0;
        if(!IsLocalBattle(world.Player))return;
        var item=ControlById(id);
        if(item!=null){item.DataUpdate();DrawProperties(item);DrawCost(item,true);}
    }
}
