using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Settings
{
    internal sealed partial class SettingsService
    {
        private sealed partial class Api
        {
            private sealed class PlanState
            {
                internal readonly PresetPlanRef Ref;
                internal readonly OwnerRef Owner;
                internal readonly ScopeRef Scope;
                internal readonly Dictionary<string,(PresetRow Row,Declaration? Definition)> Values;
                internal PlanState(PresetPlanRef reference,OwnerRef owner,ScopeRef scope,Dictionary<string,(PresetRow,Declaration?)> values)
                {Ref=reference;Owner=owner;Scope=scope;Values=values;}
            }
            private sealed class PreviewState
            {
                internal readonly SettingPreview Token;
                internal readonly OwnerRef Owner;
                internal readonly Declaration Definition;
                internal readonly string Resources;
                internal PreviewState(SettingPreview token,OwnerRef owner,Declaration definition,string resources)
                {Token=token;Owner=owner;Definition=definition;Resources=resources;}
            }
            public Result<PresetData> ExportPreset(IEnumerable<string> keys,ScopeRef scope)
            {
                var live=access.CheckRead(scope);if(!live.IsSuccess)return Result<PresetData>.Failure(live.Error);
                if(keys==null)return Result<PresetData>.Failure(CoreErrorCode.InvalidInput,"Missing setting selection.");
                var changes=new List<PresetChange>();
                foreach(string key in keys.Distinct(StringComparer.Ordinal))
                {
                    var item=GetEffectiveSetting(key,scope);if(!item.IsSuccess)return Result<PresetData>.Failure(item.Error);
                    changes.Add(new PresetChange(key,item.Value.PlayerJson));
                }
                return Result<PresetData>.Success(new PresetData(changes));
            }
            public Result<PresetPlan> PlanPresetImport(PresetData data,ScopeRef scope)
            {
                var live=access.CheckRead(scope);if(!live.IsSuccess)return Result<PresetPlan>.Failure(live.Error);
                if(!access.HasLocalPlayer)return Result<PresetPlan>.Failure(CoreErrorCode.SourceUnavailable,"A local profile is required to plan a preset.");
                if(data==null || data.Items.Any(i=>i==null||!Qualified(i.Key)) || data.Items.Select(i=>i.Key).Distinct(StringComparer.Ordinal).Count()!=data.Items.Count)
                    return Result<PresetPlan>.Failure(CoreErrorCode.InvalidInput,"Preset keys must be distinct provider-qualified IDs.");
                var rows=new List<PresetRow>();
                var frozen=new Dictionary<string,(PresetRow,Declaration?)>(StringComparer.Ordinal);
                foreach(var item in data.Items)
                {
                    var current=GetEffectiveSetting(item.Key,scope);
                    service.declarations.TryGetValue(item.Key,out var declaration);
                    var spec=declaration?.Spec;
                    var view=current.IsSuccess?current.Value:null;
                    CoreError? error=current.IsSuccess?null:current.Error;
                    if(error?.Code==CoreErrorCode.NotAuthorized){spec=null;declaration=null;}
                    string? proposed=item.ValueJson;
                    bool available=spec!=null;
                    if(error==null && proposed!=null)
                    {
                        if(spec==null)error=new CoreError(CoreErrorCode.SourceUnavailable,"The setting provider is unavailable.");
                        else
                        {
                            var value=Value(spec,proposed);
                            if(!value.IsSuccess) error=value.Error;
                            else
                            {
                                proposed=value.Value;
                                if(spec.Kind==SettingValueKind.Resource)
                                {
                                    var actual=service.CheckResource(access,spec,(string)OperationJournal.Parse(proposed)!,scope);
                                    available=actual.IsSuccess;if(!actual.IsSuccess)error=actual.Error;
                                }
                            }
                        }
                    }
                    bool request=error==null && view?.CanWrite==false && service.GuestMayRequest(spec,scope);
                    if(error==null && view?.CanWrite==false && !request)error=new CoreError(CoreErrorCode.NotAuthorized,"This group requires its declared writer.");
                    var row=new PresetRow(item.Key,view?.Writer??spec?.Writer,view?.EffectiveJson,proposed,view?.Revision??new Revision(0),available,error,request);
                    rows.Add(row);frozen.Add(item.Key,(row,declaration));
                }
                var reference=new PresetPlanRef(Guid.NewGuid().ToString("N"));
                plans.Add(reference.Value,new PlanState(reference,access.LocalPlayer,scope,frozen));
                return Result<PresetPlan>.Success(new PresetPlan(reference,scope,rows,()=>plans.Remove(reference.Value)));
            }
            public Result<PresetPlan> PlanLegacyImport(SystemFileId destination,byte[] selectedSource,ScopeRef scope)
            {
                var allowed=access.CheckControl();if(!allowed.IsSuccess)return Result<PresetPlan>.Failure(allowed.Error);
                var live=access.CheckRead(scope);if(!live.IsSuccess)return Result<PresetPlan>.Failure(live.Error);
                if(!access.HasLocalPlayer || !destination.Owner.Equals(access.LocalPlayer))
                    return Result<PresetPlan>.Failure(CoreErrorCode.NotAuthorized,"Choose the current player's profile for this import.");
                var imported=sourceFiles.ImportLegacySystemFile(destination,selectedSource);
                if(!imported.IsSuccess)return Result<PresetPlan>.Failure(imported.Error);
                try
                {
                    var read=sourceFiles.ReadSystemFile(imported.Value);if(!read.IsSuccess)return Result<PresetPlan>.Failure(read.Error);
                    var payload=OperationJournal.Parse(read.Value.Json);
                    var changes=new List<PresetChange>();
                    foreach(var pair in service.declarations.Where(p=>Provider(p.Key)==access.Provider.Value).OrderBy(p=>p.Key,StringComparer.Ordinal))
                    {
                        var owner=pair.Value.Holders.OrderBy(h=>h.Key.Module.Value,StringComparer.Ordinal).First();
                        var binding=owner.Value.Legacy;
                        if(binding==null || binding.FileKind!=destination.Kind || (binding.Document!=null&&binding.Document!=destination.Document))continue;
                        JToken? token=payload;
                        foreach(string segment in binding.Pointer.Substring(1).Split('/'))
                            token=(token as JObject)?[segment.Replace("~1","/").Replace("~0","~")];
                        if(token==null)continue;
                        string value=token.ToString(Formatting.None);
                        if(binding.Convert!=null)
                        {
                            Result<string> converted;
                            try{using var guard=ExecutionGuard.Restrict(owner.Key);converted=binding.Convert(value);}
                            catch(Exception ex){return Result<PresetPlan>.Failure(CoreErrorCode.InvalidInput,binding.ConverterId+": "+ex.Message);}
                            if(converted==null)return Result<PresetPlan>.Failure(CoreErrorCode.InvalidInput,"Legacy converter returned no result.");
                            if(!converted.IsSuccess)return Result<PresetPlan>.Failure(converted.Error);
                            value=converted.Value;
                        }
                        changes.Add(new PresetChange(pair.Key,value));
                    }
                    if(changes.Count==0)return Result<PresetPlan>.Failure(CoreErrorCode.SourceUnavailable,"No registered setting accepts this legacy document.");
                    return PlanPresetImport(new PresetData(changes),scope);
                }
                finally{sourceFiles.CloseSystemFile(imported.Value,DirtyFilePolicy.Discard);}
            }
            public Result<StepId> ApplyPreset(IStagingContext write,PresetPlanRef plan,PresetGroupSelection group)
            {
                var live=service.operations.ValidateStaging(access,write);if(!live.IsSuccess)return Result<StepId>.Failure(live.Error);
                if(plan==null || !plans.TryGetValue(plan.Value,out var original) || !ReferenceEquals(original.Ref,plan) ||
                    !original.Scope.Equals(live.Value) || !original.Owner.Equals(access.LocalPlayer))
                    return Result<StepId>.Failure(CoreErrorCode.ScopeClosed,"The preset plan or its player/scope has ended.");
                if(group==null || group.Keys.Count==0 || group.Keys.Distinct(StringComparer.Ordinal).Count()!=group.Keys.Count)
                    return Result<StepId>.Failure(CoreErrorCode.InvalidInput,"Select distinct fields from one preset group.");
                var changes=new List<Change>();
                foreach(string key in group.Keys)
                {
                    if(!Qualified(key) || !original.Values.TryGetValue(key,out var frozen) || frozen.Row.Writer!=group.Writer)
                        return Result<StepId>.Failure(CoreErrorCode.InvalidInput,"The selected field does not belong to this preset group.");
                    if(frozen.Row.Blocked!=null)return Result<StepId>.Failure(frozen.Row.Blocked);
                    service.declarations.TryGetValue(key,out var current);
                    if(!ReferenceEquals(current,frozen.Definition))return Result<StepId>.Failure(CoreErrorCode.Conflict,"The setting declaration changed; re-preview this group.");
                    changes.Add(new Change(key,frozen.Row.Revision,frozen.Row.ProposedJson));
                }
                return Stage(write,changes);
            }
            public Result<SettingPreview> BeginPreview(string binding,string key,string resource,ScopeRef scope,Revision expected)
            {
                var live=access.CheckRead(scope);if(!live.IsSuccess)return Result<SettingPreview>.Failure(live.Error);
                if(string.IsNullOrWhiteSpace(binding)||!Qualified(key)||!ResourceAddress(resource))return Result<SettingPreview>.Failure(CoreErrorCode.InvalidInput,"A view binding and valid resource address are required.");
                if(!access.HasLocalPlayer)return Result<SettingPreview>.Failure(CoreErrorCode.SourceUnavailable,"Preview requires a local player.");
                var setting=GetEffectiveSetting(key,scope);if(!setting.IsSuccess)return Result<SettingPreview>.Failure(setting.Error);
                if(!setting.Value.Revision.Equals(expected))return Result<SettingPreview>.Failure(Stale(key,setting.Value.Revision.Value));
                if(!service.declarations.TryGetValue(key,out var declaration) || declaration.Spec.Kind!=SettingValueKind.Resource)
                    return Result<SettingPreview>.Failure(CoreErrorCode.InvalidInput,"Only a live resource setting supports preview.");
                var valid=Value(declaration.Spec,new JValue(resource).ToString(Formatting.None));if(!valid.IsSuccess)return Result<SettingPreview>.Failure(valid.Error);
                var actual=service.CheckResource(access,declaration.Spec,resource,scope);
                if(!actual.IsSuccess)return Result<SettingPreview>.Failure(actual.Error);
                var token=new SettingPreview(binding,key,resource,scope,expected);
                previews[binding]=new PreviewState(token,access.LocalPlayer,declaration,service.Fingerprint(access,resource,scope));
                return Result<SettingPreview>.Success(token);
            }
            public Result<string> CompletePreview(SettingPreview preview)
            {
                var allowed=access.CheckRead(access.Runtime);if(!allowed.IsSuccess)return Result<string>.Failure(allowed.Error);
                if(preview==null || !previews.TryGetValue(preview.Binding,out var request) || !ReferenceEquals(request.Token,preview))
                    return Result<string>.Failure(CoreErrorCode.ScopeClosed,"This view binding was closed or reused.");
                previews.Remove(preview.Binding);
                if(!request.Owner.Equals(access.LocalPlayer)||!access.HasLocalPlayer)return Result<string>.Failure(CoreErrorCode.ScopeClosed,"The preview's local profile ended.");
                var live=GetEffectiveSetting(preview.Key,preview.Scope);if(!live.IsSuccess)return Result<string>.Failure(live.Error);
                if(!live.Value.Revision.Equals(preview.Revision))return Result<string>.Failure(Stale(preview.Key,live.Value.Revision.Value));
                if(!service.declarations.TryGetValue(preview.Key,out var definition)||!ReferenceEquals(definition,request.Definition)||
                    !service.CheckResource(access,definition.Spec,preview.Resource,preview.Scope).IsSuccess ||
                    service.Fingerprint(access,preview.Resource,preview.Scope)!=request.Resources)
                    return Result<string>.Failure(CoreErrorCode.StaleRevision,"Preview source or resource revision changed.");
                return Result<string>.Success(preview.Resource);
            }
            public Result<Unit> CancelPreview(string binding)
            {
                var live=access.CheckRead(access.Runtime);if(!live.IsSuccess)return live;
                if(string.IsNullOrWhiteSpace(binding))return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Missing view binding.");
                previews.Remove(binding);return Result<Unit>.Success(Unit.Value);
            }
        }
    }
}
