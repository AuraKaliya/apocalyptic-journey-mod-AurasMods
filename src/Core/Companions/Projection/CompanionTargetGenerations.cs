using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Newtonsoft.Json;

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        // The host token follows the native generation and form. Peers bind it to their own locally observed generation.
        private sealed class CardTargetIdentity
        {
            public string Instance="",Definition="",Variant="",Token="";
            [JsonIgnore] internal long LocalGeneration,PreviousGeneration;
        }
        private readonly Dictionary<(ScopeRef Battle,string Instance),CardTargetIdentity> cardTargets=new Dictionary<(ScopeRef,string),CardTargetIdentity>();
        private static bool UsesTarget(CompanionCardEffectKind kind)=>kind==CompanionCardEffectKind.ControlTarget||kind==CompanionCardEffectKind.BorrowTarget;
        private static string Variant(OtherObj model)=>model.dataConfig?.data!=null&&model.dataConfig.data.TryGetValue("VariantId",out var variant)&&Named(variant)?variant:model.Id;
        internal string? IdentifyTargetGeneration(ScopeRef battle,string definition,string instance)
        {
            if(closed||!cardRules.TryGetValue(definition,out var rule)||!UsesTarget(rule.Spec.Kind))return null;
            return OriginalCardTarget(battle,instance);
        }
        private string? OriginalCardTarget(ScopeRef battle,string instance)
        {
            if(!scopes.IsLive(battle)||native is not NativeCompanions bridge)return null;
            var state=snapshot(battle);if(!state.IsSuccess)return null;
            var live=state.Value.Units.FirstOrDefault(u=>u.InstanceId==instance&&!u.Dead&&u.CurHp>0);
            if(live==null||!bridge.TryUnit(instance,out var model)||model is not Enemy&&model is not Partner)return null;
            return BindCardTarget(battle,live,model)?.Token;
        }
        private CardTargetIdentity? BindCardTarget(ScopeRef battle,CombatUnitSnapshot live,OtherObj model)
        {
            var key=(battle,live.InstanceId);string variant=Variant(model);cardTargets.TryGetValue(key,out var row);
            if(scopes.IsAuthority)
            {
                if(row!=null&&row.LocalGeneration==live.Unit.Generation&&row.Definition==model.Id&&row.Variant==variant)return row;
                row=new CardTargetIdentity{Instance=live.InstanceId,Definition=model.Id,Variant=variant,LocalGeneration=live.Unit.Generation,
                    Token=Hash("CompanionCardTarget",battle.InstanceId,live.InstanceId,Invariant(live.Unit.Generation),model.Id,variant,Guid.NewGuid().ToString("N"))};
                cardTargets[key]=row;dirty=true;return row;
            }
            if(row==null||!Digest(row.Token)||row.Definition!=model.Id||row.Variant!=variant||row.PreviousGeneration==live.Unit.Generation||
                row.LocalGeneration!=0&&row.LocalGeneration!=live.Unit.Generation)return null;
            row.LocalGeneration=live.Unit.Generation;return row;
        }
        private void RefreshCardTargets(ScopeRef battle)
        {
            if(native is not NativeCompanions bridge||(actionTables.Count==0&&!cardRules.Values.Any(r=>UsesTarget(r.Spec.Kind))&&FamiliarHitTargets?.Invoke()!=true&&NeedsWorkshopBodies?.Invoke()!=true))return;
            var state=snapshot(battle);if(!state.IsSuccess)return;
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var live in state.Value.Units.Where(u=>!u.Dead&&u.CurHp>0))
                if(bridge.TryUnit(live.InstanceId,out var model)&&(model is Enemy||model is Partner))
                {seen.Add(live.InstanceId);BindCardTarget(battle,live,model);}
            if(scopes.IsAuthority)foreach(var k in cardTargets.Keys.Where(k=>k.Battle.Equals(battle)&&!seen.Contains(k.Instance)).ToArray())
            {cardTargets.Remove(k);dirty=true;}
        }
        internal Func<bool>? FamiliarHitTargets;
        internal Func<bool>? NeedsWorkshopBodies;
        internal string WorkshopBody(ScopeRef scope,StatusManager target)=>target.fatherObject is OtherObj?TargetToken(scope,target):OriginalPlayerBodyStamp(scope,target);
        internal string WorkshopWriter(StatusManager target)=>NativeIntentOwner(target);
        internal string FamiliarHitTarget(ScopeRef battle,StatusManager target)=>TargetToken(battle,target);
        private void AcceptCardTarget(ScopeRef battle,string instance,string? json)
        {
            if(!Named(instance))return;
            var key=(battle,instance);cardTargets.TryGetValue(key,out var old);
            if(json==null){if(old!=null)old.Token="";return;}
            var next=JsonConvert.DeserializeObject<CardTargetIdentity>(json);
            if(next==null||!Digest(next.Token)||next.Instance!=instance||!Named(next.Definition)||!Named(next.Variant)||old?.Token==next.Token)return;
            if(old!=null&&old.Definition==next.Definition&&old.Variant==next.Variant)next.PreviousGeneration=old.LocalGeneration;
            cardTargets[key]=next;
        }
    }
}
