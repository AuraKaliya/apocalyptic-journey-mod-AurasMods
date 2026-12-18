using System;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    internal bool RequiresProgressionOwner(string card)=>rankTracks.Values.Any(r=>
        r.Spec.SourceCard==card&&r.Holders.Any(h=>h.IsActive));

    internal CareerRule? SeatFormRule(string card)=>declarations.Values.FirstOrDefault(d=>
        (d.Spec.FormSource==card||d.Spec.FormTemplate==card)&&d.Handlers.Keys.Any(k=>k.IsActive))?.Spec;

    internal CareerRule? SeatFormCareer(string career)=>declarations.TryGetValue(career,out var rule)&&
        rule.Automatic.Keys.Any(k=>k.IsActive)&&GameConfigManager.Instance.AllowedRow(DataType.Career,career)!=null
        ?rule.Spec:null;

    // Read on the original player's endpoint only. A host must not substitute its own unlocks.
    internal string[] UnlockedSeatForms()=>declarations.Values
        .Where(d=>d.Automatic.Keys.Any(k=>k.IsActive)&&FormDefinition(d.Spec.Career)!=null)
        .Select(d=>d.Spec.Career).OrderBy(k=>k,StringComparer.Ordinal).ToArray();

    internal string? SeatFormTarget(ScopeRef battle,OwnerRef player,string physical,string definition)=>
        SeatFormRule(definition)?.FormTemplate==definition?CaptureFormTarget(battle,player,physical,definition):null;
}
