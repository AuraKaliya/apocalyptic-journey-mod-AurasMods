using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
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
        private sealed partial class Api : ISettingsApi
        {
            private readonly SettingsService service;
            private readonly SessionAccess access;
            private readonly Dictionary<string,PlanState> plans=new Dictionary<string,PlanState>(StringComparer.Ordinal);
            private readonly Dictionary<string,PreviewState> previews=new Dictionary<string,PreviewState>(StringComparer.Ordinal);
            internal Api(SettingsService service,SessionAccess access)
            {
                this.service=service;this.access=access;
                void ClearProfile() { plans.Clear();previews.Clear(); }
                service.ProfileChanged+=ClearProfile;
                access.Observe(change=>{
                    if(change.Kind!=ScopeChangeKind.Closed) return;
                    foreach(var key in plans.Where(p=>p.Value.Scope.Equals(change.Scope)).Select(p=>p.Key).ToArray()) plans.Remove(key);
                    foreach(var key in previews.Where(p=>p.Value.Token.Scope.Equals(change.Scope)).Select(p=>p.Key).ToArray()) previews.Remove(key);
                });
                access.OnClose(()=>{
                    plans.Clear();previews.Clear();
                    service.ProfileChanged-=ClearProfile;
                    bool removed=false;
                    foreach(var pair in service.declarations.ToArray())
                    {
                        pair.Value.Holders.Remove(access);
                        if(pair.Value.Holders.Count==0) {service.declarations.Remove(pair.Key);removed=true;}
                    }
                    service.ReleaseDefaultOverrides(access);
                    if(removed)service.ResourcesChanged();
                });
            }
            public Result<string> RegisterSetting(SettingSpec spec) => Declare(spec,null,null);
            public Result<string> UpdateSetting(string key,Revision expectedDeclarationRevision,SettingSpec spec) => Declare(spec,key,expectedDeclarationRevision);
            private Result<string> Declare(SettingSpec spec,string? updating,Revision? expected)
            {
                var allowed=access.CheckControl();if(!allowed.IsSuccess)return Result<string>.Failure(allowed.Error);
                if(spec==null || !Segment(spec.LocalId) || string.IsNullOrWhiteSpace(spec.Title) ||
                    !Enum.IsDefined(typeof(SettingValueKind),spec.Kind) || !Enum.IsDefined(typeof(SettingWriter),spec.Writer) ||
                    (spec.RequiredScope.HasValue&&!Enum.IsDefined(typeof(ScopeKind),spec.RequiredScope.Value)) ||
                    ((spec.Minimum.HasValue||spec.Maximum.HasValue)&&spec.Kind!=SettingValueKind.Integer&&spec.Kind!=SettingValueKind.Number) ||
                    spec.Minimum>spec.Maximum || (spec.Choices.Count>0 && spec.Kind!=SettingValueKind.Text && spec.Kind!=SettingValueKind.Resource) ||
                    spec.Choices.Any(x=>x==null) || spec.Choices.Distinct(StringComparer.Ordinal).Count()!=spec.Choices.Count ||
                    (spec.ResourceKinds.Count!=0 && (spec.Kind!=SettingValueKind.Resource || spec.ResourceKinds.Any(k=>!Enum.IsDefined(typeof(ResourceKind),k)))) ||
                    (spec.ResourceTarget!=null&&(spec.Kind!=SettingValueKind.Resource||spec.ResourceKinds.Any(k=>!spec.ResourceTarget.Accepts(k)))) ||
                    (spec.Kind==SettingValueKind.Resource&&spec.Choices.Any(c=>!ResourceAddress(c))) ||
                    (spec.NativeResource!=null&&(spec.Kind!=SettingValueKind.Resource||!ResourceAddress(spec.NativeResource))))
                    return Result<string>.Failure(CoreErrorCode.InvalidInput,"Invalid setting declaration.");
                var valid=spec.Kind==SettingValueKind.Resource && spec.DefaultJson?.Trim()=="null"
                    ?Result<string>.Success("null"):Value(spec,spec.DefaultJson!);
                if(!valid.IsSuccess)return valid;
                string signature=Signature(spec,valid.Value),key=access.Provider.Value+"/"+spec.LocalId;
                bool exists=service.declarations.TryGetValue(key,out var resident);
                if(expected.HasValue)
                {
                    if(key!=updating||!exists||!resident!.Holders.ContainsKey(access))
                        return Result<string>.Failure(CoreErrorCode.NotAuthorized,"The caller does not own this declaration.");
                    if(!resident.Revision.Equals(expected.Value))return Result<string>.Failure(Stale(key,resident.Revision.Value));
                    if(resident.Signature==signature)
                    {
                        if(service.EnsureProviderSetting(access.Provider.Value,spec,valid.Value))
                            service.ResourcesChanged();
                        return Result<string>.Success(key);
                    }
                    if(resident.Holders.Count!=1)return Result<string>.Failure(CoreErrorCode.Conflict,"Other modules still hold the previous declaration.");
                    if(resident.Spec.Writer!=spec.Writer || resident.Spec.Kind!=spec.Kind || resident.Spec.VisibleToOtherProviders!=spec.VisibleToOtherProviders ||
                        resident.Spec.Manageable!=spec.Manageable || resident.Spec.RequiredScope!=spec.RequiredScope)
                        return Result<string>.Failure(CoreErrorCode.Conflict,"An existing setting keeps its type, ownership and visibility.");
                    var updated=new Declaration(signature,new Revision(++service.nextDeclaration));
                    updated.Holders.Add(access,spec);service.declarations[key]=updated;
                    service.EnsureProviderSetting(access.Provider.Value,spec,valid.Value);
                    service.ResourcesChanged();
                    return Result<string>.Success(key);
                }
                if(exists)
                {
                    if(resident!.Signature!=signature)return Result<string>.Failure(CoreErrorCode.Conflict,"Setting already has another declaration.");
                }
                else
                {
                    if(service.HasDifferentHistory(key,spec))return Result<string>.Failure(CoreErrorCode.Conflict,"A retained setting keeps its type, writer, scope and permissions.");
                    resident=new Declaration(signature,new Revision(++service.nextDeclaration));service.declarations.Add(key,resident);
                }
                resident.Holders.TryAdd(access,spec);
                bool configChanged=service.EnsureProviderSetting(access.Provider.Value,spec,valid.Value);
                if(!exists || configChanged)service.ResourcesChanged();
                return Result<string>.Success(key);
            }
            public Result<Unit> UnregisterSetting(string key)
            {
                var allowed=access.CheckControl();if(!allowed.IsSuccess)return allowed;
                if(!Qualified(key)||!service.declarations.TryGetValue(key,out var entry)||!entry.Holders.Remove(access))
                    return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"The caller does not hold this setting declaration.");
                if(entry.Holders.Count==0){service.declarations.Remove(key);service.ResourcesChanged();}
                return Result<Unit>.Success(Unit.Value);
            }
            private SettingWriter Writer(string key,ScopeRef scope,JObject? local=null)
            {
                if(service.shared.TryGetValue(scope,out var data) && data["values"]![key]!=null)return SettingWriter.Host;
                if(!service.declarations.TryGetValue(key,out var entry) || entry.Spec.Writer==SettingWriter.Personal)return SettingWriter.Personal;
                var personal=local==null?service.ReadBody(SettingWriter.Personal,scope):Result<JObject>.Success(local);
                return personal.IsSuccess && personal.Value["values"]![key]!=null?SettingWriter.Personal:SettingWriter.Host;
            }
            public Result<SettingSnapshot> GetEffectiveSetting(string key,ScopeRef scope,IStagingContext? ownDraft=null)
            {
                var live=access.CheckRead(scope);if(!live.IsSuccess)return Result<SettingSnapshot>.Failure(live.Error);
                if(!Qualified(key))return Result<SettingSnapshot>.Failure(CoreErrorCode.InvalidInput,"Settings use Provider/LocalId.");
                var writer=Writer(key,scope);
                if(ownDraft!=null)
                {
                    var staged=service.operations.ValidateStaging(access,ownDraft);
                    if(!staged.IsSuccess)return Result<SettingSnapshot>.Failure(staged.Error);
                    if(!scope.Equals(staged.Value))return Result<SettingSnapshot>.Failure(CoreErrorCode.NotAuthorized,"Draft belongs to another scope.");
                    if(service.drafts.TryGetValue((ownDraft.Operation,writer),out var overlay))
                        return service.Snapshot(access,key,scope,overlay.Body);
                }
                var body=service.ReadBody(writer,scope);
                return body.IsSuccess?service.Snapshot(access,key,scope,body.Value):Result<SettingSnapshot>.Failure(body.Error);
            }
            public Result<IReadOnlyList<SettingSnapshot>> ListSettings(ScopeRef scope)
            {
                var live=access.CheckRead(scope);if(!live.IsSuccess)return Result<IReadOnlyList<SettingSnapshot>>.Failure(live.Error);
                var local=service.ReadBody(SettingWriter.Personal,scope);
                if(!local.IsSuccess)return Result<IReadOnlyList<SettingSnapshot>>.Failure(local.Error);
                var host=service.ReadBody(SettingWriter.Host,scope).Value;
                var rows=new List<SettingSnapshot>();
                var retained=((JObject)local.Value["values"]!).Properties().Concat(((JObject)host["values"]!).Properties()).Select(p=>p.Name);
                var keys=service.declarations.Keys.Concat(retained).Distinct(StringComparer.Ordinal).OrderBy(k=>k,StringComparer.Ordinal).ToArray();
                foreach(string key in keys)
                {
                    var row=service.Snapshot(access,key,scope,Writer(key,scope,local.Value)==SettingWriter.Personal?local.Value:host);
                    if(row.IsSuccess) rows.Add(row.Value);
                    else if(row.Error.Code!=CoreErrorCode.ScopeClosed&&row.Error.Code!=CoreErrorCode.NotAuthorized)return Result<IReadOnlyList<SettingSnapshot>>.Failure(row.Error);
                }
                return Result<IReadOnlyList<SettingSnapshot>>.Success(rows.AsReadOnly());
            }
            public Result<IDisposable> ObserveSettings(ScopeRef scope,Action<IReadOnlyList<SettingSnapshot>> listener)
            {
                var initial=ListSettings(scope);
                if(!initial.IsSuccess)return Result<IDisposable>.Failure(initial.Error);
                if(listener==null)return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"Missing setting observer.");
                bool active=true;
                string Fingerprint(IReadOnlyList<SettingSnapshot> values) => access.LocalPlayer.Id+"/"+(values.Any(v=>v.Kind==SettingValueKind.Resource)?service.resourceRevision():0)+"/"+
                    new JArray(values.Select(v=>new JArray(v.Key,v.TargetId,v.Revision.Value,
                    v.DeclarationRevision.Value,new JValue(v.EffectiveJson),new JValue(v.PlayerJson),new JValue(v.DefaultOverrideJson),(int)v.Source,v.CanWrite,v.CanRequestHostChange,v.SelectedSourceAvailable))).ToString(Formatting.None);
                string previous=Fingerprint(initial.Value);
                void Send(IReadOnlyList<SettingSnapshot> values)
                {
                    try { using var guard=ExecutionGuard.Restrict(access);listener(values); }
                    catch(Exception ex){Diag.For(service.log, "settings.observer-failed")?.Write(("provider", access.Provider), ("reason", ex.GetBaseException()));}
                }
                void Changed()
                {
                    if(!active)return;
                    var next=ListSettings(scope);if(!next.IsSuccess)return;
                    string current=Fingerprint(next.Value);
                    if(current==previous)return;
                    previous=current;Send(next.Value);
                }
                Action? release=null;
                void ScopeEnded(ScopeRef ended){if(ended.Equals(scope))release!();}
                release=()=>{
                    if(!active)return;
                    active=false;service.Changed-=Changed;service.scopes.Released-=ScopeEnded;access.RemoveCleanup(release!);
                };
                service.Changed+=Changed;service.scopes.Released+=ScopeEnded;access.OnClose(release);
                Send(initial.Value);
                return Result<IDisposable>.Success(new ReleaseAction(release));
            }
            public Result<StepId> SetPlayerOverride(IStagingContext write,string key,Revision expected,string valueJson) =>
                valueJson==null?Result<StepId>.Failure(CoreErrorCode.InvalidInput,"Missing setting value."):Stage(write,new[]{new Change(key,expected,valueJson)});
            public Result<StepId> ClearPlayerOverride(IStagingContext write,string key,Revision expected) =>
                Stage(write,new[]{new Change(key,expected,null)});
            private sealed class Change
            {
                internal readonly string Key;
                internal readonly Revision Expected;
                internal readonly string? Json;
                internal readonly string? Release;
                internal Change(string key,Revision expected,string? json,string? release=null){Key=key;Expected=expected;Json=json;Release=release;}
            }
            private Result<StepId> Stage(IStagingContext write,IReadOnlyList<Change> changes)
            {
                var live=service.operations.ValidateStaging(access,write);if(!live.IsSuccess)return Result<StepId>.Failure(live.Error);
                var scope=live.Value;
                if(changes.Count==0 || changes.Any(c=>!Qualified(c.Key)))return Result<StepId>.Failure(CoreErrorCode.InvalidInput,"A setting key is missing or invalid.");
                var writer=Writer(changes[0].Key,scope);
                if(changes.Any(c=>Writer(c.Key,scope)!=writer))return Result<StepId>.Failure(CoreErrorCode.UnsupportedBoundary,"Choose one writer group.");
                var identity=(write.Operation,writer);
                var committed=service.ReadBody(writer,scope);if(!committed.IsSuccess)return Result<StepId>.Failure(committed.Error);
                bool existing=service.drafts.TryGetValue(identity,out var draft);
                draft??=new Draft(committed.Value,scope,access.LocalPlayer);
                var proposed=(JObject)draft.Body.DeepClone();
                var validators=new Dictionary<string,Func<Result<Unit>>>(StringComparer.Ordinal);
                foreach(var change in changes)
                {
                    var snap=service.Snapshot(access,change.Key,scope,proposed);
                    if(!snap.IsSuccess)return Result<StepId>.Failure(snap.Error);
                    if(!snap.Value.CanWrite)return Result<StepId>.Failure(CoreErrorCode.NotAuthorized,"The player cannot change this setting: "+change.Key);
                    long baseline=Version(draft.Baseline,change.Key);
                    if(!snap.Value.Revision.Equals(change.Expected) && !(draft.Preconditions.ContainsKey(change.Key)&&baseline==change.Expected.Value))
                        return Result<StepId>.Failure(Stale(change.Key,snap.Value.Revision.Value));
                    service.declarations.TryGetValue(change.Key,out var declared);
                    string? release=null;
                    string? previous=draft.Baseline["values"]?[change.Key]?["value"]?.ToString(Formatting.None);
                    if(change.Json!=null)
                    {
                        if(declared==null||!snap.Value.DeclarationAvailable)return Result<StepId>.Failure(CoreErrorCode.SourceUnavailable,"Setting provider is unavailable: "+change.Key);
                        var normalized=declared.Proposed(scope,previous,change.Json,out release);if(!normalized.IsSuccess)return Result<StepId>.Failure(normalized.Error);
                        if(declared.Spec.Kind==SettingValueKind.Resource)
                        {
                            var resource=(string)OperationJournal.Parse(normalized.Value)!;
                            var check=service.CheckResource(access,declared.Spec,resource,scope);
                            if(!check.IsSuccess)return Result<StepId>.Failure(check.Error);
                            release=service.Fingerprint(access,resource,scope);
                        }
                        if(change.Release!=null&&release!=change.Release)
                            return Result<StepId>.Failure(CoreErrorCode.StaleRevision,"The resource has changed since the preset preview.");
                        proposed["values"]![change.Key]=new JObject {["title"]=declared.Spec.Title,["kind"]=(int)declared.Spec.Kind,
                            ["manageable"]=declared.Spec.Manageable,["visible"]=declared.Spec.VisibleToOtherProviders,
                            ["writer"]=(int)declared.Spec.Writer,["requiredScope"]=new JValue((int?)declared.Spec.RequiredScope),["value"]=OperationJournal.Parse(normalized.Value)};
                    }
                    else ((JObject)proposed["values"]!).Remove(change.Key);
                    if(baseline==long.MaxValue)return Result<StepId>.Failure(CoreErrorCode.Conflict,"Setting revision exhausted.");
                    proposed["versions"]![change.Key]=baseline+1;
                    // The declaration, private profile and permissions must still be the same when the transaction commits.
                    var owner=draft.Player;
                    validators.Add(change.Key,()=>{
                        var allowed=access.CheckRead(scope);
                        if(!allowed.IsSuccess)return allowed;
                        if(!access.HasLocalPlayer || !owner.Equals(access.LocalPlayer) ||
                            (writer==SettingWriter.Host && !access.CanWrite(new OwnerRef(OwnerKind.Team,"party"),true)))
                            return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Setting owner or authority changed.");
                        service.declarations.TryGetValue(change.Key,out var current);
                        if(!ReferenceEquals(current,declared))return Result<Unit>.Failure(CoreErrorCode.Conflict,"Setting provider changed: "+change.Key);
                        if(change.Json!=null && !service.Available(access,declared!.Spec,change.Json,scope))
                            return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The selected resource disappeared.");
                        if(release!=null && change.Json!=null)
                        {
                            var currentRelease=declared!.Spec.Kind==SettingValueKind.Resource
                                ? service.Fingerprint(access,(string)OperationJournal.Parse(change.Json)!,scope)
                                : declared.AcceptedRevision?.Invoke(scope,previous,change.Json);
                            if(release!=currentRelease)
                                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The resource changed before commit.");
                        }
                        return Result<Unit>.Success(Unit.Value);
                    });
                }
                Result<Unit> Verify()
                {
                    foreach(var validate in draft.Preconditions.Values)
                    { var result=validate();if(!result.IsSuccess)return result; }
                    return Result<Unit>.Success(Unit.Value);
                }
                void Finish()=>service.drafts.Remove(identity);
                Result<StepId> step;
                if(writer==SettingWriter.Personal)
                {
                    var file=service.personal!;
                    var snapshot=service.storageApi!.ReadSystemFile(file);
                    if(!snapshot.IsSuccess)return Result<StepId>.Failure(snapshot.Error);
                    step=service.operations.StageSettingsFile(access,write,service.storage!,service.storageApi,file,snapshot.Value.Revision,proposed,Verify,Finish,service.ResourcesChanged);
                }
                else if(existing)step=Result<StepId>.Success(draft.Step);
                else
                {
                    var before=committed.Value;
                    step=service.operations.StageMemory(access,write,"Settings/Host/"+OperationJournal.ScopeKey(scope),()=>{
                        if(!JToken.DeepEquals(before,service.ReadBody(writer,scope).Value))
                            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"Shared settings changed before commit.");
                        return Verify();
                    },()=>service.shared[scope]=draft.Body,afterCommit:service.ResourcesChanged,onFinish:Finish);
                }
                if(!step.IsSuccess)return step;
                draft.Step=step.Value;draft.Body=proposed;
                foreach(var validator in validators)draft.Preconditions[validator.Key]=validator.Value;
                if(!existing)service.drafts.Add(identity,draft);
                foreach(var change in changes)
                {
                    var target=SettingTargets.For(change.Key,writer,scope,draft.Player);
                    service.operations.TrackSettingRevision(access,write,target,()=>Version(service.ReadBody(writer,scope).Value,change.Key));
                }
                return step;
            }
            public Result<DefaultOverrideDeclaration> DeclareDefaultOverride(string key,string valueJson) =>
                service.DeclareDefaultOverride(access,key,valueJson);
            public Result<Unit> WithdrawDefaultOverride(string key) =>
                service.WithdrawDefaultOverride(access,key);
            public Result<DefaultOverrideDeclaration?> GetDefaultOverride(string key) =>
                service.GetDefaultOverride(access,key);
            public Result<IReadOnlyList<DefaultOverrideDeclaration>> ListDefaultOverrides() =>
                service.ListDefaultOverrides(access);
            public Result<IDisposable> ObserveDefaultOverrides(Action<IReadOnlyList<DefaultOverrideDeclaration>> listener) =>
                service.ObserveDefaultOverrides(access,listener);
            public Result<Unit> ReloadConfig(string? provider=null)
            {
                var allowed=access.CheckControl();
                if(!allowed.IsSuccess)return allowed;
                if(provider!=null)
                {
                    if(!Segment(provider))return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Invalid provider ID.");
                    if(!string.Equals(provider,access.Provider.Value,StringComparison.Ordinal) && !IsDefaultOverrideManager(access))
                        return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Caller cannot reload another provider's config.");
                }
                if(service.ReloadProviderConfigs(provider))
                    service.ResourcesChanged();
                return Result<Unit>.Success(Unit.Value);
            }
        }
    }
}
