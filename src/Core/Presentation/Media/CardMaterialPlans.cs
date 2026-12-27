using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    private string cardMaterialField="";
    private void RegisterMaterialSettings()
    {
        var r=preferences.RegisterSetting(new SettingSpec("Media.CardMaterial.Parameters","卡牌材质的个人参数",SettingValueKind.Text,
            JsonConvert.SerializeObject("{}")));
        if(!r.IsSuccess)throw new InvalidOperationException(r.Error.Message);
        cardMaterialField=r.Value;
        settings.BindTextValidator(owner,cardMaterialField,(_,_,json)=>MaterialSettings(json).IsSuccess?string.Empty:null);
    }
    private static bool Finite(float f)=>!float.IsNaN(f)&&!float.IsInfinity(f);
    private static bool ValidCardMaterial(PresentationDefinition definition)
    {
        var m=definition.CardMaterial;
        if(m==null)return definition.Slot!=PresentationSlot.CardMaterial;
        bool MaterialPath(string path)=>Name(path,180)&&!Path.IsPathRooted(path)&&!path.Contains('\\')&&
            path.Split('/').All(x=>x.Length>0&&x!="."&&x!="..");
        bool Property(string p)=>Id(p)&&p.StartsWith("_",StringComparison.Ordinal);
        return definition.Slot==PresentationSlot.CardMaterial&&Enum.IsDefined(typeof(CardMaterialLayer),m.Layer)&&Pinned(m.Bundle)&&ValidMapping(m.Suggested)&&
            definition.AlternativeResources.Count==0&&MaterialPath(m.UiMaterial)&&MaterialPath(m.MeshMaterial)&&Property(m.TextureProperty)&&
            new[]{m.UiPass,m.MeshPass,m.PipelineTag}.All(v=>v!=null&&(v.Length==0||Name(v)))&&
            m.Numbers.Count<=64&&m.Colors.Count<=32&&m.Parameters.Count<=16&&m.TextureProperty!="_MainTex"&&
            m.Numbers.All(k=>Property(k.Key)&&Finite(k.Value))&&m.Colors.All(k=>Property(k.Key)&&ValidTint(k.Value))&&
            !m.Numbers.Keys.Intersect(m.Colors.Keys,StringComparer.Ordinal).Any()&&!m.Numbers.ContainsKey(m.TextureProperty)&&!m.Colors.ContainsKey(m.TextureProperty)&&
            m.Parameters.All(p=>p!=null&&m.Numbers.TryGetValue(p.Property,out var initial)&&Name(p.Title)&&Finite(p.Minimum)&&Finite(p.Maximum)&&
                p.Minimum<=initial&&initial<=p.Maximum&&Finite(p.Step)&&p.Step>0&&p.Maximum>p.Minimum)&&
            m.Parameters.Select(p=>p.Property).Distinct(StringComparer.Ordinal).Count()==m.Parameters.Count;
    }
    internal Result<string> CardMaterialFile(ScopeRef scope,Asset primary,CardMaterialStyle plan)
    {
        var root=content.GetPublishedResource(owner,primary.Resource,scope);
        if(root==null||root.Identity.Sha256!=primary.Digest||root.Identity.Version.ToString()!=primary.Version||!root.Descriptor.Dependencies.Contains(plan.Bundle))
            return Fail<string>(CoreErrorCode.SourceUnavailable,"原效果纹理与登记的材质包没有共同的发布凭据。");
        var data=content.ResourceStore.Dependency(plan.Bundle);
        return !data.IsSuccess||data.Value.Descriptor.Kind!=ResourceKind.Other?Fail<string>(CoreErrorCode.SourceUnavailable,"确切版本的材质包不可用。"):
            content.ResourceStore.PresentationFile(data.Value);
    }
    internal CardMaterialStyle? MaterialStyle(Asset asset)=>definitions.TryGetValue(asset.Id,out var declaration)?declaration.Spec.CardMaterial:null;
    internal Result<IReadOnlyDictionary<string,float>> MaterialValueMap(ScopeRef scope,string subject,string id,CardTryOn? trial=null)
    {
        var values=MaterialValues(owner,scope,subject,id,trial);
        return values.IsSuccess?Result<IReadOnlyDictionary<string,float>>.Success(values.Value.Values):Result<IReadOnlyDictionary<string,float>>.Failure(values.Error);
    }
    private static Result<JObject> MaterialSettings(string? original)
    {
        try
        {
            if(original==null)return Result<JObject>.Success(new JObject());
            if(JToken.Parse(original) is JValue j&&j.Type==JTokenType.String&&JToken.Parse((string)j!) is JObject root&&
                root.Properties().All(p=>p.Value is JObject bySubject&&bySubject.Properties().All(s=>s.Value is JObject values&&values.Properties()
                    .All(v=>(v.Value.Type is JTokenType.Float or JTokenType.Integer)&&Finite((float)v.Value)))))
                return Result<JObject>.Success(root);
        }
        catch(Exception ex) when(ex is JsonException or OverflowException or FormatException){}
        return Fail<JObject>(CoreErrorCode.InvalidInput,"当前个人材质参数损坏，原值已保留。");
    }
    private static float? Override(JObject root,string subject,string id,CardMaterialParameter parameter)
    {
        var number=(float?)root[id]?[subject]?[parameter.Property];
        return number.HasValue&&number.Value>=parameter.Minimum&&number.Value<=parameter.Maximum?number:null;
    }
    internal Result<CardMaterialValues> MaterialValues(SessionAccess actor,ScopeRef scope,string subject,string id,CardTryOn? trial=null)
    {
        var guard=actor.CheckRead(scope);if(!guard.IsSuccess)return Result<CardMaterialValues>.Failure(guard.Error);
        if(actor.HasLocalPlayer&&Name(subject)&&id==VisualScope.Recommended)
        {
            var trialStyle=new CardTryOn(subject,subject,layers:new Dictionary<PresentationSlot,string?>
                {{PresentationSlot.CardMaterial,VisualScope.Recommended}});
            var proposed=Choices(scope,PresentationSlot.CardMaterial,subject,null,trial:trialStyle);
            if(!proposed.IsSuccess)return Result<CardMaterialValues>.Failure(proposed.Error);
            if(proposed.Value.Effective is not {} effect||effect==VisualScope.Recommended)
                return Fail<CardMaterialValues>(CoreErrorCode.SourceUnavailable,"当前对象没有可调整的推荐特效。");
            id=effect;
        }
        if(!actor.HasLocalPlayer||!Name(subject)||!Name(id)||!definitions.TryGetValue(id,out var declaration)||declaration.Spec.CardMaterial is not CardMaterialStyle m||
            declaration.Spec.Subject!="*"&&declaration.Spec.Subject!=subject)return Fail<CardMaterialValues>(CoreErrorCode.SourceUnavailable,"当前视角或材质声明不存在。");
        var state=preferences.GetEffectiveSetting(cardMaterialField,scope);if(!state.IsSuccess)return Result<CardMaterialValues>.Failure(state.Error);
        var rows=MaterialSettings(state.Value.PlayerJson);if(!rows.IsSuccess)return Result<CardMaterialValues>.Failure(rows.Error);
        var current=m.Numbers.ToDictionary(n=>n.Key,n=>n.Value,StringComparer.Ordinal);
        foreach(var p in m.Parameters)
        {
            float? Read(string key)
            {
                if(trial!=null&&key==trial.Target)
                {
                    if(trial.TunedEffect==id&&trial.Values.TryGetValue(p.Property,out var n)&&Finite(n)&&n>=p.Minimum&&n<=p.Maximum)
                        return n;
                    if(trial.ResetParameters)return null;
                }
                return Override(rows.Value,key,id,p);
            }
            var specific=Read(subject);
            foreach(string rule in content.CardRuleKeys(subject))specific??=Read(rule);
            current[p.Property]=specific??Read("*")??current[p.Property];
        }
        return Result<CardMaterialValues>.Success(new CardMaterialValues(scope,actor.LocalPlayer.Id,subject,id,AtomicFileStore.Key(declaration.Signature),
            state.Value.Revision,m.Parameters,current));
    }
    private sealed partial class Api
    {
        public Result<CardParameterOverrides> ReadCardParameters(ScopeRef scope)
        {
            var guard=actor.CheckRead(scope);
            if(!guard.IsSuccess)return Result<CardParameterOverrides>.Failure(guard.Error);
            if(!actor.HasLocalPlayer)return Fail<CardParameterOverrides>(CoreErrorCode.NotAuthorized,"未连接本机个人档。");
            var state=world.preferences.GetEffectiveSetting(world.cardMaterialField,scope);
            if(!state.IsSuccess)return Result<CardParameterOverrides>.Failure(state.Error);
            var rows=MaterialSettings(state.Value.PlayerJson);
            if(!rows.IsSuccess)return Result<CardParameterOverrides>.Failure(rows.Error);
            var subjects=from effect in rows.Value.Properties()
                         from target in ((JObject)effect.Value).Properties()
                         from key in ((JObject)target.Value).Properties()
                         select (target.Name,effect.Name,key.Name);
            return Result<CardParameterOverrides>.Success(new CardParameterOverrides(scope,actor.LocalPlayer.Id,state.Value.Revision,subjects));
        }
        public Result<StepId> ClearCardParameters(IStagingContext transaction,CardParameterOverrides original,string subject)
        {
            if(transaction==null||original==null||!actor.HasLocalPlayer||original.Player!=actor.LocalPlayer.Id||
                !transaction.Scope.Equals(original.Scope)||!original.Subjects.Contains(subject))
                return Fail<StepId>(CoreErrorCode.NotAuthorized,"当前档案、预览对象或作用域已改变。");
            var guard=world.operations.ValidateStaging(actor,transaction);if(!guard.IsSuccess)return Result<StepId>.Failure(guard.Error);
            var settings=world.settings.Bind(actor);var current=settings.GetEffectiveSetting(world.cardMaterialField,original.Scope,transaction);
            if(!current.IsSuccess)return Result<StepId>.Failure(current.Error);
            // Multiple subjects can share this field. Merge staged data, but validate the baseline in Set/ClearPlayerOverride.
            var rows=MaterialSettings(current.Value.PlayerJson);if(!rows.IsSuccess)return Result<StepId>.Failure(rows.Error);
            foreach(var member in rows.Value.Properties().ToArray())
            {
                var children=(JObject)member.Value;children.Remove(subject);
                if(children.Count==0)member.Remove();
            }
            return rows.Value.Count==0?settings.ClearPlayerOverride(transaction,world.cardMaterialField,original.Revision):
                settings.SetPlayerOverride(transaction,world.cardMaterialField,original.Revision,JsonConvert.SerializeObject(rows.Value.ToString(Formatting.None)));
        }
        public Result<CardMaterialValues> GetCardMaterialValues(ScopeRef scope,string subject,string presentation)
        {
            var values=world.MaterialValues(actor,scope,subject,presentation);
            if(!values.IsSuccess)return values;
            var choices=GetPresentationChoices(scope,PresentationSlot.CardMaterial,subject);
            if(choices.IsSuccess)values.Value.PreviewedSource=choices.Value.Options.FirstOrDefault(p=>p.Id==values.Value.Presentation);
            return values;
        }
        public Result<StepId> StageCardMaterialValue(IStagingContext transaction,CardMaterialValues original,string property,float? value)
        {
            if(transaction==null||original==null||!actor.HasLocalPlayer||original.Player!=actor.LocalPlayer.Id||!transaction.Scope.Equals(original.Scope))
                return Fail<StepId>(CoreErrorCode.NotAuthorized,"当前个人档、作用域或参数预览已改变。");
            var guard=world.operations.ValidateStaging(actor,transaction);if(!guard.IsSuccess)return Result<StepId>.Failure(guard.Error);
            var now=GetCardMaterialValues(original.Scope,original.Subject,original.Presentation);if(!now.IsSuccess)return Result<StepId>.Failure(now.Error);
            if(now.Value.Revision.Value!=original.Revision.Value||now.Value.DeclarationVersion!=original.DeclarationVersion||
                value.HasValue&&!now.Value.MatchesSource(original))
                return Fail<StepId>(CoreErrorCode.StaleRevision,"材质声明或本人参数已更新。");
            var p=now.Value.Parameters.FirstOrDefault(x=>x.Property==property);
            if(p==null||value.HasValue&&(!Finite(value.Value)||value.Value<p.Minimum||value.Value>p.Maximum))
                return Fail<StepId>(CoreErrorCode.InvalidInput,"该材质属性未开放或数值超出声明范围。");
            var settings=world.settings.Bind(actor);var current=settings.GetEffectiveSetting(world.cardMaterialField,original.Scope,transaction);
            if(!current.IsSuccess)return Result<StepId>.Failure(current.Error);
            var rows=MaterialSettings(current.Value.PlayerJson);if(!rows.IsSuccess)return Result<StepId>.Failure(rows.Error);
            var root=rows.Value;var members=root[original.Presentation] as JObject??new JObject();
            var row=members[original.Subject] as JObject??new JObject();
            if(value.HasValue)row[property]=value.Value;else row.Remove(property);
            if(row.Count==0)members.Remove(original.Subject);else members[original.Subject]=row;
            if(members.Count==0)root.Remove(original.Presentation);else root[original.Presentation]=members;
            return root.Count==0?settings.ClearPlayerOverride(transaction,world.cardMaterialField,original.Revision):
                settings.SetPlayerOverride(transaction,world.cardMaterialField,original.Revision,JsonConvert.SerializeObject(root.ToString(Formatting.None)));
        }
    }
}
