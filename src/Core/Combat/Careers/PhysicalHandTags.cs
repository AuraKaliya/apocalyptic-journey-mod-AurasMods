using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Combat.Cards;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        internal string[] SeatSingleUseTags(ScopeRef scope,string id)=>
            physicalTags.TryGetValue((scope,id),out var tags)
                ?tags.SingleUse().Where(tag=>cards.Source is not NativeCombatCards host||!host.HasAddedTag(id,tag)).ToArray()
                :Array.Empty<string>();
        private readonly Dictionary<(ScopeRef Scope,string Physical),PhysicalTagSources> physicalTags=new();
        private PhysicalTagSources TagsOf(ScopeRef scope,string physical)=>
            physicalTags.TryGetValue((scope,physical),out var value)?value:physicalTags[(scope,physical)]=new();
        private void ApplyPhysicalTags(ScopeRef scope,string physical,string fact,Marked mark)
        {
            if(TagsOf(scope,physical).Add(fact,mark.Tags,mark.Once))cards.RefreshHandTags(physical);
        }
        private Action? CaptureTagUse(ScopeRef scope,string physical,IReadOnlyCollection<string> effective)
        {
            if(!physicalTags.TryGetValue((scope,physical),out var tags)||tags.CaptureUse(effective) is not {} consume)return null;
            return ()=>{
                if(!physicalTags.TryGetValue((scope,physical),out var current)||current!=tags||!cards.Current.Equals(scope))return;
                consume();
                cards.RefreshHandTags(physical);
            };
        }
        private void ReleasePhysicalTags(ScopeRef scope)
        {
            ReleaseGuidance(scope);
            foreach(var key in physicalTags.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())physicalTags.Remove(key);
        }
        private void ClosePhysicalTags(){CloseGuidance();physicalTags.Clear();}
    }
}
