using System;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Witch.UI.Window;

namespace AuraToolsExp.Dll.Features.BattleCapture;
internal static class NativeAdventureAssetCapture
{
    internal static JObject Export(BattleSnapshot source)
    {
        GameObject Load(string name)=>ResourceLoader.Load<GameObject>("UI/"+name)??ResourceLoader.Load<GameObject>("UI/Scene/"+name)??throw new NotSupportedException("Missing native UI asset: "+name);
        var map=Load("MapSelectUI");var destiny=Load("DestinyTreeUI");var fight=Load("FightUI");var effect=ResourceLoader.Load<GameObject>("UI/EffectList")??throw new NotSupportedException("Missing effect-list asset.");
        var player=source.Entities.SingleOrDefault(e=>e.Kind==EntityKind.Unit&&e.Fields.TryGetValue("unit/isFightPlayer",out var local)&&local.AsBoolean());var battle=source.Entities.Single(e=>e.Kind==EntityKind.Battle);
        var fields=new JObject();foreach(var field in battle.Fields.Where(p=>p.Key.StartsWith("debug/",StringComparison.Ordinal)||p.Key.StartsWith("enemy/debug",StringComparison.Ordinal)||p.Key.StartsWith("enemy/spawnStatusBar",StringComparison.Ordinal)||p.Key.StartsWith("presentation/",StringComparison.Ordinal)||p.Key.StartsWith("action/",StringComparison.Ordinal)))if(field.Value.Kind is not (StateValueKind.EntityReference or StateValueKind.ReferenceList))fields[field.Key]=NativeAdventureManifest.EncodeValue(field.Value);
        if(player!=null)foreach(var name in new[]{"presentation/statusBar/x","presentation/statusBar/y","ui/effects/templateBehaviours"})if(player.Fields.TryGetValue(name,out var value))fields["entry/player/"+name]=NativeAdventureManifest.EncodeValue(value);
        fields["entry/effects/behaviours"]=NativeAdventureManifest.EncodeValue(StateValue.Text(string.Join("\n",effect.GetComponentsInChildren<MonoBehaviour>(true).Where(c=>c!=null).Select(c=>c.GetType().FullName).OrderBy(n=>n,StringComparer.Ordinal))));
        return new JObject{["schema"]="aura.ordinary-adventure-assets.v1",["mapLayoutVisualCount"]=map.transform.Find("Map/NodeContent")?.childCount??throw new NotSupportedException("Missing native map layout."),["destinyBaseCost"]=(int)(BattleCaptureRuntime.Raw(destiny.GetComponent<DestinyTreeUI>(),"InitCost")??throw new NotSupportedException("Missing destiny cost.")),["handCapacity"]=(int)(BattleCaptureRuntime.Raw(fight.GetComponent<FightUI>(),"_cardTopCount")??throw new NotSupportedException("Missing hand-capacity asset.")),["diceCallbackType"]=typeof(Action<Dice.State>).FullName,["battleEntryAnchorsCaptured"]=player!=null&&fields.ContainsKey("enemy/spawnStatusBarX")&&fields.ContainsKey("enemy/spawnStatusBarY"),["fields"]=fields,["qualified"]=false};
    }
}
