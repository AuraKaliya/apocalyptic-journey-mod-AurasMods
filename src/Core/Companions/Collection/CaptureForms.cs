using System;
using System.Linq;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;

namespace Aura.Core.Companions.Collection
{
    internal sealed partial class CompanionCaptureService
    {
        private readonly Dictionary<(ScopeRef,string),Rule> history=new Dictionary<(ScopeRef,string),Rule>();
        private readonly Dictionary<(ScopeRef,string),CaptureOffer[]> paidOffers=new Dictionary<(ScopeRef,string),CaptureOffer[]>();
        internal string[] FreezePaidPolicies(ScopeRef battle,OwnerRef who,string play,string definition,string? target)
        {
            if(target==null||!who.Equals(owner.LocalPlayer)||!native.TryGetValue(target,out var body))return Array.Empty<string>();
            var options=new List<CaptureOffer>();
            foreach(var rule in rules.Values.Where(r=>r.Spec.RequiredCard==definition&&Eligible(r.Spec,body,true)))
            {
                var rows=Host&&book!=null?Offers(battle,who.Id,rule):replicaOffers.Values.Where(r=>r.Battle.Equals(battle)&&r.Policy==rule.Id&&r.Signature==rule.Signature);
                var offer=rows.FirstOrDefault(r=>r.Target==target);if(offer==null)continue;
                options.Add(offer);history[(battle,rule.Signature)]=rule;
            }
            if(options.Count==0)return Array.Empty<string>();
            paidOffers[(battle,play)]=options.ToArray();
            if(options.Count>128){Diag.For(log, "capture.policy-conflict")?.Write(("play", play), ("count", options.Count));return Array.Empty<string>();}
            return options.Select(p=>p.Signature).OrderBy(s=>s,StringComparer.Ordinal).ToArray();
        }
        private Rule? Issued(ScopeRef battle,Proposal p)
        {
            if(rules.TryGetValue(p.Policy,out var current)&&current.Signature==p.Signature)return current;
            return p.Play!=null&&history.TryGetValue((battle,p.Signature),out var old)&&old.Id==p.Policy&&old.Spec.RequiredCard!=null?old:null;
        }
        private static bool ValidForms(CapturePolicy policy)=>policy.TerminalProfiles.Count<=512&&
            policy.TerminalProfiles.All(p=>p!=null&&Named(p.Enemy)&&Named(p.Variant)&&Enum.IsDefined(typeof(CaptureRetirementMode),p.Mode)&&
                (p.DictionaryEntry==null||Named(p.DictionaryEntry)&&p.DictionaryEntry!="*")&&p.SuppressSuccessors.Count<=128&&p.SuppressSuccessors.All(x=>Named(x)&&x!="*"))&&
            policy.TerminalProfiles.GroupBy(p=>(p.Enemy,p.Variant)).All(g=>g.Count()==1);
        internal static CaptureTerminalProfile? Form(CapturePolicy policy,string enemy,string variant)
        {
            if(policy.TerminalProfiles.Count==0)return policy.Enemy==enemy&&policy.Variant==variant?
                new CaptureTerminalProfile(enemy,variant,CaptureRetirementMode.RemoveOriginal):null;
            CaptureTerminalProfile? best=null;int priority=-1;
            foreach(var p in policy.TerminalProfiles)
            {
                if(p.Enemy!="*"&&p.Enemy!=enemy||p.Variant!="*"&&p.Variant!=variant)continue;
                int score=(p.Enemy==enemy?2:0)+(p.Variant==variant?1:0);
                if(score>priority){priority=score;best=p;if(score==3)break;}
            }
            return best;
        }
        internal Func<string,bool> HasOriginalFrames=_=>false;
        private bool Eligible(CapturePolicy spec,NativeCaptureTarget target,bool localReader=false)
        {
            var form=Form(spec,target.Definition,target.Variant);
            if(form==null||!target.Supports(form.Mode))return false;
            return (!spec.RequireOriginalArtwork||target.HasOriginalArtwork(form.DictionaryEntry,HasOriginalFrames))&&
                (!localReader||!spec.RequireOwnerDictionaryUnlock||target.OwnerHasUnlocked(form.DictionaryEntry??target.Definition));
        }
        private Result<Unit> CheckOwnForm(string policy,string target)
        {
            if(!rules.TryGetValue(policy,out var source)||!native.TryGetValue(target,out var body)||!Eligible(source.Spec,body,true))
                return Fail<Unit>(CoreErrorCode.SourceUnavailable,"原敌已离场、未在本人的图鉴解锁，或缺少原图鉴与待机资源。");
            return Ok();
        }
    }
}
