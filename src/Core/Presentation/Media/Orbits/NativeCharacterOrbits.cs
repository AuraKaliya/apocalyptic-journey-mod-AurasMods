using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using UnityEngine;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private sealed class BodyOrbit
    {
        internal ScopeRef Scope;
        internal FightManager Fight=null!;
        internal object Epoch=null!;
        internal StatusManager Body=null!;
        internal FightObject Actor=null!;
        internal DataConfig Career=null!;
        internal SpriteRenderer Renderer=null!;
        internal string Player="",Subject="";
        internal MediaService.OrbitRule Rule=null!;
        internal NativeOrbitMaterials? Art;
        internal BodyOrbitRenderer? View;
        internal long ResourceRevision;
    }
    private readonly EffectBundleLibrary effectBundles=new();
    private readonly Dictionary<StatusManager,BodyOrbit> bodyOrbits=new();
    private readonly HashSet<(ScopeRef Scope,string Play)> orbitPlayIds=new();
    private bool OriginalOrbit(BodyOrbit o)
    {
        return battle.Equals(o.Scope)&&scopes.IsLive(o.Scope)&&owner.HasLocalPlayer&&owner.LocalPlayer.Id==o.Player&&
            ReferenceEquals(FightManager.Instance,o.Fight)&&ReferenceEquals(o.Fight.TempVarsMap,o.Epoch)&&!o.Fight.IsFake&&!FightUI.IsReset&&
            o.Fight.fightType is not (FightType.Win or FightType.Loss or FightType.Escape)&&o.Body!=null&&o.Actor!=null&&o.Renderer!=null&&
            o.Body.gameObject.activeInHierarchy&&o.Fight.statuses.TryGetValue(o.Body.InstanceId,out var held)&&ReferenceEquals(held,o.Body)&&
            ReferenceEquals(o.Actor.Status,o.Body)&&ReferenceEquals(o.Body.fatherObject,o.Actor)&&ReferenceEquals(FightSkinCareer(o.Fight,o.Body),o.Career)&&
            o.Renderer.transform.parent==o.Body.transform&&o.Renderer.transform.name=="body"&&media.HasOrbit(o.Rule);
    }
    private void ReleaseOrbits(ScopeRef? scope)
    {
        foreach(var o in bodyOrbits.Values.Where(o=>!scope.HasValue||o.Scope.Equals(scope.Value)).ToArray())DropOrbit(o);
        if(scope.HasValue)orbitPlayIds.RemoveWhere(key=>key.Scope.Equals(scope.Value));else orbitPlayIds.Clear();
        media.ClearOrbitConflicts(scope);
    }
    private void DropOrbit(BodyOrbit orbit)
    {
        if(orbit.View!=null){orbit.View.gameObject.SetActive(false);UnityEngine.Object.Destroy(orbit.View.gameObject);}
        orbit.Art?.Dispose();bodyOrbits.Remove(orbit.Body);
    }
    private void DrawCharacterOrbits()
    {
        foreach(var o in bodyOrbits.Values.ToArray())if(!OriginalOrbit(o))DropOrbit(o);
        if(!media.HasOrbitRules||!owner.HasLocalPlayer||battle is not ScopeRef scope||!scopes.IsLive(scope)||FightUI.IsReset||
            FightManager.Instance is not FightManager fight||fight.IsFake||fight.statuses==null||fight.fightType is FightType.Win or FightType.Loss or FightType.Escape)return;
        foreach(var body in fight.statuses.Values.ToArray())
        {
            if(body==null||!body.gameObject.activeInHierarchy||body.fatherObject is not FightObject actor||!ReferenceEquals(actor.Status,body)||
                FightSkinCareer(fight,body) is not DataConfig career||!career.data.TryGetValue("Id",out var id))continue;
            bodyOrbits.TryGetValue(body,out var previous);
            var rule=media.SelectOrbit(scope,id,previous?.Rule);
            var renderer=body.transform.Find("body")?.GetComponent<SpriteRenderer>();
            if(rule==null||renderer==null){if(previous!=null)DropOrbit(previous);continue;}
            long revision=media.SceneryResourceRevision;
            if(previous!=null&&previous.Rule==rule&&previous.Renderer==renderer&&previous.ResourceRevision==revision)continue;
            if(previous!=null)DropOrbit(previous);
            var next=new BodyOrbit{Scope=scope,Fight=fight,Epoch=fight.TempVarsMap,Body=body,Actor=actor,Career=career,Player=owner.LocalPlayer.Id,
                Subject=id,Renderer=renderer,Rule=rule,ResourceRevision=revision};
            bodyOrbits.Add(body,next);
            GameObject? node=null;
            try
            {
                var art=new NativeOrbitMaterials(media,scope,rule.Spec,effectBundles);next.Art=art;
                node=new GameObject("Aura.CharacterOrbit."+rule.Id);node.transform.SetParent(renderer.transform,false);node.layer=renderer.gameObject.layer;
                next.View=node.AddComponent<BodyOrbitRenderer>();
                next.View.Configure(renderer,art,()=>OriginalOrbit(next)&&media.SceneryResourceRevision==next.ResourceRevision&&
                    ReferenceEquals(media.SelectOrbit(scope,id,next.Rule),next.Rule));
                Diag.For(log, "presentation.character-orbit")?.Write(
                    ("player", body.InstanceId), ("career", id), ("source", rule.Id),
                    ("revision", rule.Revision));
            }
            catch(Exception e)
            {
                if(node!=null){node.SetActive(false);UnityEngine.Object.Destroy(node);}
                next.View=null;next.Art?.Dispose();next.Art=null;
                Diag.For(log, "presentation.character-orbit-unavailable")?.Write(("player", body.InstanceId), ("source", rule.Id), ("reason", e.GetBaseException()));
            }
        }
    }
    private void HearOrbitPayment(ScopeRef scope,OwnerRef buyer,string play,string action,StatusManager? original,string birth)
    {
        var fight=FightManager.Instance;
        if(!battle.Equals(scope)||!scopes.IsLive(scope)||action.Length==0||!media.HasOrbitRules||
            fight==null||fight.IsFake||FightUI.IsReset||!fight.statuses.TryGetValue(buyer.Id,out var body)||
            (original!=null?!ReferenceEquals(original,body):birth.Length==0||cardPayments.VisualBodyStamp?.Invoke(scope,body)!=birth)||
            !orbitPlayIds.Add((scope,buyer.Id+"/"+play)))return;
        if(!bodyOrbits.ContainsKey(body))DrawCharacterOrbits();
        if(bodyOrbits.TryGetValue(body,out var orbit)&&orbit.Scope.Equals(scope)&&OriginalOrbit(orbit)&&orbit.View!=null&&
            ReferenceEquals(media.SelectOrbit(scope,orbit.Subject,orbit.Rule),orbit.Rule))orbit.View.BoostForAction(action);
    }
}
