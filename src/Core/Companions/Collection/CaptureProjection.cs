using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions.Collection
{
    internal sealed partial class CompanionCaptureService
    {
        private sealed class OfferRow
        {
            public string Save="",Policy="",Signature="",Collection="",Target="",Instance="",Species="",Name="",Battle="",Variant="";
            public int Chance,Points;public bool Reserved;
            internal CaptureOffer Offer(ScopeRef battle)=>new CaptureOffer(battle,Save,Policy,Signature,Collection,Target,Instance,Species,Name,Chance,Points,Reserved);
        }
        private IEnumerable<OfferRow> Rows(ScopeRef battle,string player,Rule rule)
        {
            var spec=rule.Spec;int points=Remaining(player,battle.InstanceId,rule.Id,spec.AttemptPoints);
            foreach(var t in targets.Values.Where(t=>t.Battle==battle.InstanceId&&native.TryGetValue(t.Id,out var original)&&Eligible(spec,original)))
                yield return new OfferRow{Save=save,Policy=rule.Id,Signature=rule.Signature,Collection=spec.Collection,Target=t.Id,Instance=t.Instance,Species=t.Enemy,Battle=t.Battle,Variant=t.Variant,
                    Name=t.Name,Chance=Chance(spec.BaseChance,spec.MissingHpBonus,t),Points=points,Reserved=Occupied(t.Id)};
        }
        private IEnumerable<CaptureOffer> Offers(ScopeRef battle,string player,Rule rule)=>Rows(battle,player,rule).Select(r=>r.Offer(battle));
        // File steps, individual identity and retry details are published only to the authenticated owner.
        private IReadOnlyDictionary<string,string> Project(ScopeRef scope,string member)
        {
            var fields=new Dictionary<string,string>(StringComparer.Ordinal);
            if(!enabled||book==null||!Host)return fields;
            if(scope.Kind==ScopeKind.Runtime)
            {
                fields["save"]=save;
                foreach(var order in book.Orders.Values.Where(r=>r.Player==member))fields["order/"+order.Id]=CaptureLedger.Json(RecheckPending(order));
            }
            else if(scope.Kind==ScopeKind.Battle)
            {
                foreach(var rule in rules.Values)foreach(var row in Rows(scope,member,rule))fields["offer/"+CaptureLedger.Key(row.Policy,row.Target)]=CaptureLedger.Json(row);
                foreach(var order in book.Orders.Values.Where(r=>r.Battle==scope.InstanceId&&r.Retired&&RecheckPending(r).Work!="hold"))fields["retired/"+order.Target]=CaptureLedger.Json(ReplicaRetirement.From(order));
            }
            // An original last-enemy retirement can close the battle before its final delta is sent.
            // Retained handles remain scoped to that peer's original battle and cannot bind to a later enemy.
            if(scope.Kind==ScopeKind.Runtime)
                foreach(var order in book.Orders.Values.Where(r=>r.Retired&&r.RetiredAt>DateTime.UtcNow.AddMinutes(-1).Ticks&&RecheckPending(r).Work!="hold"))fields["retired/"+order.Target]=CaptureLedger.Json(ReplicaRetirement.From(order));
            return fields;
        }
        private void Apply(ScopeRef scope,IReadOnlyDictionary<string,string?> changed)
        {
            var member=network.CurrentMembership;if(Host||!member.Connected||member.LocalMember!=scopes.LocalPlayer.Id)return;
            if(scope.Kind==ScopeKind.Runtime&&changed.TryGetValue("save",out var authoritySave)&&authoritySave!=save)
            {
                if(authoritySave!=null&&!CaptureLedger.DigestId(authoritySave))return;
                inbox.Clear();sends.Clear();save=authoritySave??"";
            }
            foreach(var pair in changed)
            {
                if(pair.Key.StartsWith("order/",StringComparison.Ordinal)&&scope.Kind==ScopeKind.Runtime)
                {
                    string id=pair.Key.Substring(6);if(pair.Value==null){inbox.Remove(id);continue;}
                    var row=CaptureLedger.Parse<CaptureOrder>(pair.Value);
                    if(row.Id!=id||row.Player!=member.LocalMember||row.Host!=member.HostMember||row.Save!=save||!CaptureLedger.DigestId(row.Save)||row.Id!=CaptureLedger.Id(row.Save,row.Player,row.Intent)||row.Individual!=CaptureLedger.Key(row.Player,row.Collection,row.Id))continue;
                    inbox[id]=row;
                }
                else if(pair.Key.StartsWith("offer/",StringComparison.Ordinal)&&scope.Kind==ScopeKind.Battle)
                {
                    if(pair.Value==null){replicaOffers.Remove(pair.Key);continue;}
                    var row=CaptureLedger.Parse<OfferRow>(pair.Value);if(!CaptureLedger.DigestId(row.Target)||!CaptureLedger.DigestId(row.Save)||!CaptureLedger.DigestId(row.Signature)||pair.Key!="offer/"+CaptureLedger.Key(row.Policy,row.Target))continue;
                    replicaOffers[pair.Key]=row.Offer(scope);
                    RememberOffer(scope,row);
                }
                else if(pair.Key.StartsWith("retired/",StringComparison.Ordinal)&&pair.Value!=null)
                {
                    var fact=CaptureLedger.Parse<ReplicaRetirement>(pair.Value);
                    if(fact.Host==member.HostMember&&CaptureLedger.DigestId(fact.Save)&&(fact.Save==save||scope.Kind==ScopeKind.Battle&&save.Length==0)&&CaptureLedger.DigestId(fact.Receipt)&&CaptureLedger.DigestId(fact.Target)&&pair.Key=="retired/"+fact.Target)
                        RememberRetirement(scope,fact);
                }
            }
            nextTick=0;
        }
        private void BindReplicas()
        {
            if(Battle is not ScopeRef battle){ProcessReplicaRetirements(null);return;}
            var offers=replicaOffers.Values.Where(o=>o.Battle.Equals(battle)&&!native.ContainsKey(o.Target)).GroupBy(o=>o.Target).Select(g=>g.First()).ToArray();
            if(offers.Length!=0)
            {
                var snapshot=effects.GetCombatSnapshot(battle);
                if(snapshot.IsSuccess)foreach(var offer in offers)
                {
                    if(observedOffers.TryGetValue(offer.Target,out var previous)&&previous.Superseded)continue;
                    var unit=snapshot.Value.Units.FirstOrDefault(u=>u.Team==CombatTeam.Enemies&&u.InstanceId==offer.NativeInstance&&!u.Dead);
                    if(unit==null)continue;
                    if(native.Any(p=>p.Key!=offer.Target&&p.Value.Matches(unit.Unit)&&p.Value.Live))continue;
                    var found=NativeCaptureTarget.Bind(effects,unit.Unit);
                    if(found.IsSuccess&&found.Value.Definition==offer.Species&&rules.TryGetValue(offer.Policy,out var declared)&&Eligible(declared.Spec,found.Value)){native.Add(offer.Target,found.Value);nativeScopes[offer.Target]=battle;}
                }
            }
            ProcessReplicaRetirements(battle);
        }
    }
}
