using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    private string? materialPreset;
    private sealed partial class Api:ICardMaterialPresetBinding
    {
        public Result<Unit> BindMaterialPreset(string settingKey)
        {
            var ok=actor.CheckControl();
            if(!ok.IsSuccess)return ok;
            if(!actor.ToolRuntime())return Fail<Unit>(CoreErrorCode.NotAuthorized,"仅工具会话可绑定个人材质预设。");
            string prefix=actor.Provider.Value+"/";
            if(settingKey==null||!settingKey.StartsWith(prefix,StringComparison.Ordinal)||
                !CatalogRules.Identifier(settingKey.Substring(prefix.Length)))
                return Fail<Unit>(CoreErrorCode.InvalidInput,"个人材质预设必须属于当前工具。");
            if(world.materialPreset!=null)return world.materialPreset==settingKey?Ok():
                Fail<Unit>(CoreErrorCode.Conflict,"已绑定个人材质预设。");
            world.materialPreset=settingKey;
            actor.OnClose(()=>world.materialPreset=null);
            return Ok();
        }
    }

    // Rebuild the exact prior declaration. An unrelated change to titles, mapping, passes or parameters
    // must invalidate the preset even if both original files still have the same digests.
    private static string? ChangePreset(Declaration next,string previous,string saved)
    {
        var spec=next.Spec;
        if(spec.CardMaterial is not {} m||!ResourceId.TryParse(spec.Resource,out var image))return null;
        var bundle=new PublishedResourceRef(new ResourceId(new ProviderId(previous),m.Bundle.Id.LocalId),
            m.Bundle.Version,m.Bundle.Sha256);
        var material=new CardMaterialStyle(bundle,m.Layer,m.UiMaterial,m.MeshMaterial,m.TextureProperty,
            m.Numbers,m.Colors,m.Parameters,m.Suggested,m.UiPass,m.MeshPass,m.PipelineTag);
        string oldId=previous+"/"+spec.LocalId;
        var prior=new PresentationDefinition(spec.LocalId,spec.Title,spec.Slot,spec.Subject,previous+"/"+image.LocalId,
            spec.IsDefault,spec.Priority,spec.Seconds).WithCardMaterial(material);
        string prefix=CardMaterialValues.PresetIdentity(oldId,AtomicFileStore.Key(JsonConvert.SerializeObject(prior)));
        if(!saved.StartsWith(prefix,StringComparison.Ordinal))return null;
        string payload=saved.Substring(prefix.Length);
        var values=payload.Split('|');
        if(values.Length!=m.Parameters.Count)return null;
        for(int i=0;i<values.Length;i++)
            if(!float.TryParse(values[i],NumberStyles.Float,CultureInfo.InvariantCulture,out var v)||!Finite(v)||
                v<m.Parameters[i].Minimum||v>m.Parameters[i].Maximum)return null;
        return CardMaterialValues.PresetIdentity(next.Id,AtomicFileStore.Key(next.Signature))+payload;
    }

    // Upgrade only personal choices. Exact room, recording and publication references never pass through here.
    internal void RecoverPreferences(string previous,string successor)
    {
        if(!owner.HasLocalPlayer || content.ResourceStore.HasWorkRoom || closed)return;
        var scope=owner.Runtime;
        var prefix=previous+"/";
        var originals=content.BindResources(owner);
        var reviewed=new Dictionary<PublishedResourceRef,bool>();
        bool SameOriginal(PublishedResourceRef reference)
        {
            if(reviewed.TryGetValue(reference,out var same))return same;
            reviewed.Add(reference,false);
            if(reference.Id.Provider.Value!=successor)return false;
            var oldId=new ResourceId(new ProviderId(previous),reference.Id.LocalId);
            var old=new PublishedResourceRef(oldId,reference.Version,reference.Sha256);
            var archived=originals.ResolveResource(old,scope);
            var live=originals.ResolveResource(reference.Id,scope);
            if(!archived.IsSuccess||!live.IsSuccess||!live.Value.Identity.Equals(reference))return false;
            var a=archived.Value.Descriptor;var b=live.Value.Descriptor;
            if(a.Kind!=b.Kind||a.Policy!=b.Policy||a.PackagePath!=b.PackagePath||!a.Usages.SequenceEqual(b.Usages)||
                a.Dependencies.Count!=b.Dependencies.Count)return false;
            for(int i=0;i<b.Dependencies.Count;i++)
            {
                var prior=a.Dependencies[i];var dep=b.Dependencies[i];
                if(prior.Id.Provider.Value!=previous||prior.Id.LocalId!=dep.Id.LocalId||
                    prior.Version!=dep.Version||prior.Sha256!=dep.Sha256||!SameOriginal(dep))return false;
            }
            return reviewed[reference]=true;
        }
        bool Verified(string address)
        {
            if(!ResourceId.TryParse(address,out var id))return false;
            var next=originals.ResolveResource(id,scope);
            return next.IsSuccess&&SameOriginal(next.Value.Identity);
        }
        string? Match(string? old,PresentationSlot slot,string subject)
        {
            if(old==null||!old.StartsWith(prefix,StringComparison.Ordinal)||definitions.ContainsKey(old))return null;
            var local=old.Substring(prefix.Length);
            var eligible=definitions.Values.Where(d=>d.Spec.Slot==slot&&d.Spec.LocalId==local).Take(2).ToArray();
            if(eligible.Length!=1)return null;
            var candidate=eligible[0];var spec=candidate.Spec;
            if(candidate.Id==successor+"/"+local)
            {
                if(!Verified(spec.Resource)||!spec.AlternativeResources.All(Verified)||
                    spec.ReducedMotionResource is {} quiet&&!Verified(quiet))return null;
            }
            else if(candidate.Id!=owner.Provider.Value+"/"+local||!NativeAddress(spec.Resource))return null;
            var available=Bind(owner).GetPresentationChoices(scope,slot,subject);
            return available.IsSuccess&&available.Value.Options.Count(o=>o.Available&&o.Id==candidate.Id)==1?candidate.Id:null;
        }

        var updates=new List<(SettingSnapshot Field,string Json)>();
        foreach(var field in fields)
        {
            var row=preferences.GetEffectiveSetting(field.Value,scope);
            if(!row.IsSuccess||row.Value.PlayerJson is not {} text||!text.Contains(prefix))continue;
            if(field.Key.Subject=="*")
            {
                if(Match(JsonConvert.DeserializeObject<string>(text),field.Key.Slot,"*") is {} updated)
                    updates.Add((row.Value,JsonConvert.SerializeObject(updated)));
                continue;
            }
            var rows=SubjectSelections(text);
            if(!rows.IsSuccess)continue;
            bool changed=false;
            foreach(var selection in rows.Value.Properties().ToArray())
                if(Match((string?)selection.Value,field.Key.Slot,selection.Name) is {} selected)
                {selection.Value=selected;changed=true;}
            if(changed)updates.Add((row.Value,JsonConvert.SerializeObject(rows.Value.ToString(Formatting.None))));
        }
        var parameters=preferences.GetEffectiveSetting(cardMaterialField,scope);
        if(parameters.IsSuccess&&MaterialSettings(parameters.Value.PlayerJson) is {IsSuccess:true} map)
        {
            bool changed=false;
            foreach(var group in map.Value.Properties().ToArray())
            {
                var targets=((JObject)group.Value).Properties().ToArray();
                if(targets.Length==0||Match(group.Name,PresentationSlot.CardMaterial,targets[0].Name) is not {} id||
                    map.Value[id]!=null||targets.Any(t=>Match(group.Name,PresentationSlot.CardMaterial,t.Name)!=id))continue;
                map.Value[id]=group.Value.DeepClone();group.Remove();changed=true;
            }
            if(changed)updates.Add((parameters.Value,JsonConvert.SerializeObject(map.Value.ToString(Formatting.None))));
        }
        if(materialPreset!=null&&preferences.GetEffectiveSetting(materialPreset,scope) is {IsSuccess:true} preset&&
            preset.Value.Kind==SettingValueKind.Text&&preset.Value.PlayerJson is {} raw&&
            JsonConvert.DeserializeObject<string>(raw) is {Length:>0} saved)
        {
            foreach(var next in definitions.Values.Where(d=>d.Spec.Slot==PresentationSlot.CardMaterial&&
                d.Id.StartsWith(successor+"/",StringComparison.Ordinal)))
            {
                if(ChangePreset(next,previous,saved) is not {} changed||
                    Match(prefix+next.Spec.LocalId,PresentationSlot.CardMaterial,next.Spec.Subject)!=next.Id)continue;
                updates.Add((preset.Value,JsonConvert.SerializeObject(changed)));
                break;
            }
        }
        if(updates.Count==0)return;
        var api=operations.Bind(owner);
        var start=api.BeginOperation(new OperationRequest(scope,Guid.NewGuid().ToString("N"),owner.LocalPlayer,"Media.ProviderTransfer"));
        if(!start.IsSuccess||!start.Value.IsNew)return;
        var tx=start.Value.Transaction!;
        foreach(var update in updates)
        {
            var staged=preferences.SetPlayerOverride(tx,update.Field.Key,update.Field.Revision,update.Json);
            if(staged.IsSuccess)continue;
            api.Cancel(tx,CancelReason.Requested);
            Diag.For(log,"media.transfer-rejected")?.Write(("field",update.Field.Key),("reason",staged.Error.Message));
            return;
        }
        var done=api.Commit(tx);
        bool confirmed=done.IsSuccess&&done.Value.Status==OperationStatus.Committed&&updates.All(u=>
            preferences.GetEffectiveSetting(u.Field.Key,scope) is {IsSuccess:true} check&&check.Value.PlayerJson==u.Json);
        Diag.For(log,"media.provider-transfer")?.Write(("source",previous),("target",successor),
            ("fields",updates.Count),("confirmed",confirmed));
    }
}
