using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class StatusLimit
    {
        internal StatusManager Body=null!;
        internal object Epoch=null!;
        internal string Source="";
        internal int Maximum;
    }
    private readonly Dictionary<(ScopeRef Scope,string Choice,string Binding),StatusLimit> statusLimits=new();
    private void CloseStatusLimit(ScopeRef scope)
    {foreach(var key in statusLimits.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())statusLimits.Remove(key);}

    // The native constructor and each subsequent Level write consult the same per-instance getter.
    private int OriginalStatusLimit(BuffItemConfig instance,int native)
    {
        if(instance.status is not StatusManager body||!ReferenceEquals(body,FightPlayer.Instance?.Status)||
            !ReferenceEquals(body.fatherObject,FightPlayer.Instance)||FightUI.IsReset||FightManager.Instance is not FightManager fight||fight.IsFake||
            RoleTable.Instance?.Id!=body.InstanceId||!host.HasLocalPlayer||host.LocalPlayer.Id!=body.InstanceId||
            battleCards.Current is not ScopeRef scope||!scopes.IsLive(scope)||fight.statuses==null||
            !fight.statuses.TryGetValue(body.InstanceId,out var actual)||!ReferenceEquals(body,actual))return native;
        string id=instance.BuffId;
        if(!statusRules.Values.Any(r=>r.Spec.GrantedStatus==id&&r.Spec.Rule==FamiliarStatusReactionKind.MultiplyOriginalGrant))return native;
        if(TrainingAdventure() is not ScopeRef adventure||TrainingSelection(adventure) is not Selection choice||choice.Training==null)return native;
        int limit=native;
        foreach(var rule in statusRules.Values.Where(r=>r.Spec.GrantedStatus==id&&r.Spec.Rule==FamiliarStatusReactionKind.MultiplyOriginalGrant))
        {
            if(!choice.Training.TryGetValue(rule.Spec.Plan,out string source))continue;
            var key=(scope,choice.Operation,rule.Signature);
            if(!statusLimits.TryGetValue(key,out var held))
            {
                var snapshot=BindTraining(host).GetRunSnapshot(adventure,rule.Spec.Plan);
                if(!snapshot.IsSuccess||!sourceHistory.TryGetValue(source,out var catalog))continue;
                int maximum=0;
                foreach(var selected in snapshot.Value.Blessings)
                {
                    if(!catalog.Traits.TryGetValue(selected.Id,out var trait))continue;
                    foreach(var row in trait.Effects.Where(e=>(string?)e["kind"]==rule.Spec.EffectKind))
                        if(int.TryParse((string?)row["parameters"]?["cap"],NumberStyles.Integer,CultureInfo.InvariantCulture,out int cap)&&cap>0)
                            maximum=Math.Max(maximum,cap);
                }
                held=new StatusLimit{Body=body,Epoch=fight.TempVarsMap,Maximum=maximum,Source=maximum>0?benefits.OpeningBuffVersion(id):""};
                statusLimits.Add(key,held);
            }
            if(held.Maximum>limit&&ReferenceEquals(held.Body,body)&&ReferenceEquals(held.Epoch,fight.TempVarsMap)&&
                benefits.OpeningBuffConfigMatches(body,id,held.Source,instance))limit=held.Maximum;
        }
        return limit;
    }
}
