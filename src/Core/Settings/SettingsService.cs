using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Files;
using Aura.Core.State.Transactions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Settings
{
    internal sealed partial class SettingsService
    {
        private readonly ScopeCatalog scopes;
        private readonly OperationCoordinator operations;
        private readonly SystemFileStore files;
        private readonly Func<long> resourceRevision;
        private readonly Func<SessionAccess,string,ScopeRef,PublishedResource?>? resolvePublished;
        private readonly Func<SessionAccess,string,ScopeRef,ResourceKind?>? resolveNativeKind;
        private readonly Action<string> log;
        private readonly Dictionary<string,Declaration> declarations=new Dictionary<string,Declaration>(StringComparer.Ordinal);
        private readonly Dictionary<ScopeRef,JObject> shared=new Dictionary<ScopeRef,JObject>();
        private readonly Dictionary<(OperationId,SettingWriter),Draft> drafts=new Dictionary<(OperationId,SettingWriter),Draft>();
        private SessionAccess? storage;
        private ISystemFileApi? storageApi;
        private ISystemFileSession? personal;
        private OwnerRef player;
        private CoreError? storageError;
        private bool refreshing,closed;
        private bool lastAuthority,lastTeam;
        internal event Action? Changed;
        private event Action? ProfileChanged;
        private long nextDeclaration;
        private const string StorageKind="PersonalPreferences";
        private const string StorageDocument="Settings";

        internal SettingsService(ScopeCatalog scopes,OperationCoordinator operations,SystemFileStore files,
            Action<string> log,Func<long>? resourceRevision=null,
            Func<SessionAccess,string,ScopeRef,PublishedResource?>? resolvePublished=null,
            Func<SessionAccess,string,ScopeRef,ResourceKind?>? resolveNativeKind=null,
            string? dataRoot=null)
        {
            this.scopes=scopes;this.operations=operations;this.files=files;
            this.log=log;this.resourceRevision=resourceRevision??(()=>0);
            this.resolvePublished=resolvePublished;
            this.resolveNativeKind=resolveNativeKind;
            InitializeConfigRoot(dataRoot,files);
            scopes.Released+=ReleaseScope;
            RefreshProfile();
        }
        internal ISettingsApi Bind(SessionAccess access) => new Api(this,access);

        // A structured value stored as text must pass its owner's parser before a preview or write.
        internal void BindTextValidator(SessionAccess owner,string key,Func<ScopeRef,string?,string,string?> accepts)
        {
            if(!declarations.TryGetValue(key,out var field)||!field.Holders.ContainsKey(owner)||
                field.Spec.Kind!=SettingValueKind.Text||field.Spec.Writer!=SettingWriter.Personal)
                throw new InvalidOperationException("Expected an owned personal text field.");
            field.AcceptedRevision=accepts;
        }
        private sealed class Declaration
        {
            internal Func<ScopeRef,string?,string,string?>? AcceptedRevision;
            // Structured text can carry resource IDs. Freeze only the edited references, not unrelated old choices.
            internal Result<string> Proposed(ScopeRef scope,string? previous,string json,out string? release)
            {
                release=null;
                var normalized=Value(Spec,json);
                if(!normalized.IsSuccess||AcceptedRevision==null)return normalized;
                release=AcceptedRevision(scope,previous,normalized.Value);
                return release==null?Result<string>.Failure(CoreErrorCode.InvalidInput,"设置格式或所选素材已失效。"):normalized;
            }
            internal readonly string Signature;
            internal readonly Revision Revision;
            internal readonly Dictionary<SessionAccess,SettingSpec> Holders=new Dictionary<SessionAccess,SettingSpec>();
            internal SettingSpec Spec => Holders.OrderBy(h=>h.Key.Module.Value,StringComparer.Ordinal).First().Value;
            internal Declaration(string signature,Revision revision) { Signature=signature;Revision=revision; }
        }
        private sealed class Draft
        {
            internal StepId Step;
            internal JObject Body;
            internal readonly JObject Baseline;
            internal readonly ScopeRef Scope;
            internal readonly OwnerRef Player;
            internal readonly Dictionary<string,Func<Result<Unit>>> Preconditions=new Dictionary<string,Func<Result<Unit>>>(StringComparer.Ordinal);
            internal Draft(JObject body,ScopeRef scope,OwnerRef player) { Baseline=body;Body=(JObject)body.DeepClone();Scope=scope;Player=player; }
        }
        private void ReleaseScope(ScopeRef scope) { shared.Remove(scope); }
        internal void ResourcesChanged() { Changed?.Invoke(); network?.ProjectionsChanged(); }
        internal void RefreshProfile()
        {
            if(closed || refreshing) return;
            bool permissionsChanged=lastAuthority!=scopes.IsAuthority || lastTeam!=scopes.HasTeam();
            lastAuthority=scopes.IsAuthority;lastTeam=scopes.HasTeam();
            if(personal!=null && !personal.IsReadOnly && scopes.ProfileReady && player.Equals(scopes.LocalPlayer) && scopes.IsLive(personal.Scope))
            { if(permissionsChanged)Changed?.Invoke();return; }
            refreshing=true;
            try
            {
                ReloadProviderConfigs(null);
                bool changedOwner=storage!=null && (!scopes.ProfileReady || !player.Equals(scopes.LocalPlayer));
                if(changedOwner){ProfileChanged?.Invoke();shared.Clear();}
                storage?.Close();storage=null;personal=null;storageApi=null;storageError=null;
                if(!scopes.ProfileReady) return;
                player=scopes.LocalPlayer;
                // A slash is illegal in package provider identities; this file schema cannot be claimed by a MOD.
                storage=new SessionAccess(scopes,"Core/Settings","Preferences",log);
                operations.Bind(storage);
                storageApi=files.Bind(storage);
                var schema=storageApi.RegisterSystemFile(new SystemFileSchema(StorageKind,1,new[]{
                    new SystemFileField("values",FileValueKind.Object),new SystemFileField("versions",FileValueKind.Object)
                },validatorId:"Core.Settings.Preferences1",validate:ValidateDocument));
                if(!schema.IsSuccess) { storageError=schema.Error; return; }
                var id=new SystemFileId(StorageKind,StorageDocument,player);
                var opened=storageApi.OpenSystemFile(id);
                if(!opened.IsSuccess && opened.Error.Code==CoreErrorCode.SourceUnavailable)
                    opened=storageApi.CreateSystemFile(id,Empty().ToString(Formatting.None));
                if(opened.IsSuccess) personal=opened.Value;
                else storageError=opened.Error;
            }
            finally { refreshing=false;Changed?.Invoke(); }
        }
        internal void Close()
        {
            if(closed)return;
            closed=true;scopes.Released-=ReleaseScope;
            CloseNetwork();
            storage?.Close(); storage=null;personal=null;storageApi=null;shared.Clear();declarations.Clear();drafts.Clear();defaultOverrides.Clear();providerConfigs.Clear();Changed=null;ProfileChanged=null;DefaultOverridesChanged=null;
        }
        private static JObject Empty() => new JObject {["values"]=new JObject(),["versions"]=new JObject()};

        private static Result<Unit> ValidateDocument(string json)
        {
            var doc=(JObject)OperationJournal.Parse(json);
            var versions=(JObject)doc["versions"]!;
            foreach(var row in versions.Properties())
                if(!Qualified(row.Name) || row.Value.Type!=JTokenType.Integer || (long)row.Value<1)
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Invalid stored setting revision: " + row.Name);
            foreach(var row in ((JObject)doc["values"]!).Properties())
            {
                if(versions[row.Name]==null || row.Value is not JObject value || value["title"]?.Type!=JTokenType.String ||
                    value["kind"]?.Type!=JTokenType.Integer || !Enum.IsDefined(typeof(SettingValueKind),(int)value["kind"]!) ||
                    value["manageable"]?.Type!=JTokenType.Boolean || (value["visible"]!=null&&value["visible"]!.Type!=JTokenType.Boolean) ||
                    (value["writer"]!=null&&(value["writer"]!.Type!=JTokenType.Integer||(int)value["writer"]! !=(int)SettingWriter.Personal)) ||
                    (value["requiredScope"]!=null&&value["requiredScope"]!.Type!=JTokenType.Null &&
                        (value["requiredScope"]!.Type!=JTokenType.Integer||!Enum.IsDefined(typeof(ScopeKind),(int)value["requiredScope"]!))) || value["value"]==null)
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Invalid stored player override: "+row.Name);
                var kind=(SettingValueKind)(int)value["kind"]!;
                var checkedValue=Value(new SettingSpec("Stored",row.Name,kind,"null"),value["value"]!.ToString(Formatting.None));
                if(!checkedValue.IsSuccess)return Result<Unit>.Failure(checkedValue.Error);
            }
            return Result<Unit>.Success(Unit.Value);
        }
        private static bool Segment(string? id) => !string.IsNullOrWhiteSpace(id) && id==id.Trim() && !id.Any(c=>char.IsControl(c)||c=='/'||c=='\\');
        private static bool Qualified(string? key) => key?.Split('/') is string[] parts && parts.Length==2 && parts.All(Segment);
        private static bool ResourceAddress(string? value) => !string.IsNullOrWhiteSpace(value) &&
            (value.StartsWith("game:",StringComparison.Ordinal)?GameMedia.TryResolveAddress(value,out _,out _):Qualified(value));
        private static string Provider(string key) => key.Substring(0,key.IndexOf('/'));
        private static Result<string> Value(SettingSpec spec,string json)
        {
            try
            {
                JToken value=OperationJournal.Parse(json);
                bool valid=spec.Kind switch {
                    SettingValueKind.Boolean=>value.Type==JTokenType.Boolean,SettingValueKind.Integer=>value.Type==JTokenType.Integer,
                    SettingValueKind.Number=>value.Type==JTokenType.Integer||value.Type==JTokenType.Float,
                    SettingValueKind.Text=>value.Type==JTokenType.String,SettingValueKind.Resource=>value.Type==JTokenType.String && ResourceAddress((string?)value),
                    _=>false };
                if(!valid)return Result<string>.Failure(CoreErrorCode.InvalidInput,"Value does not match the setting type.");
                if(spec.Kind==SettingValueKind.Integer||spec.Kind==SettingValueKind.Number)
                {
                    decimal number=(decimal)value;
                    if(number<spec.Minimum || number>spec.Maximum) return Result<string>.Failure(CoreErrorCode.InvalidInput,"Value is outside the declared range.");
                }
                if(spec.Choices.Count>0 && !spec.Choices.Contains((string?)value,StringComparer.Ordinal))
                    return Result<string>.Failure(CoreErrorCode.InvalidInput,"Value is not a declared choice.");
                return Result<string>.Success(value.ToString(Formatting.None));
            }
            catch(Exception ex) when(ex is JsonException || ex is ArgumentException || ex is FormatException ||
                ex is OverflowException || ex is InvalidCastException || ex is System.IO.InvalidDataException)
            { return Result<string>.Failure(CoreErrorCode.InvalidInput,ex.Message); }
        }
        private static string Signature(SettingSpec spec,string normalized) => new JArray(spec.Title,(int)spec.Kind,normalized,(int)spec.Writer,
            spec.Manageable,new JValue(spec.NativeResource),new JValue(spec.Minimum),new JValue(spec.Maximum),new JArray(spec.Choices.OrderBy(x=>x,StringComparer.Ordinal)),
            new JValue((int?)spec.RequiredScope),spec.VisibleToOtherProviders,new JArray(spec.ResourceKinds.OrderBy(k=>k).Select(k=>(int)k)),
            new JValue((int?)spec.ResourceTarget?.Use),new JValue(spec.ResourceTarget?.Subject)).ToString(Formatting.None);
        private static long Version(JObject body,string key) => (long?)body["versions"]![key]??0;
        private static bool MatchesHistory(JObject saved,SettingSpec spec) =>
            (SettingValueKind)(int)saved["kind"]! == spec.Kind && ((SettingWriter?)((int?)saved["writer"])??SettingWriter.Personal)==spec.Writer &&
            ((bool?)saved["visible"]??true)==spec.VisibleToOtherProviders && (bool)saved["manageable"]! == spec.Manageable &&
            (ScopeKind?)(int?)saved["requiredScope"]==spec.RequiredScope;
        private bool HasDifferentHistory(string key,SettingSpec spec)
        {
            foreach(var state in shared.Values)
                if(state["values"]![key] is JObject saved && !MatchesHistory(saved,spec))return true;
            var local=ReadBody(SettingWriter.Personal,scopes.Root);
            return local.IsSuccess && local.Value["values"]![key] is JObject privateValue && !MatchesHistory(privateValue,spec);
        }
        private Result<JObject> ReadBody(SettingWriter writer,ScopeRef scope)
        {
            if(writer==SettingWriter.Host) return Result<JObject>.Success(shared.TryGetValue(scope,out var state)?state:Empty());
            if(!scopes.ProfileReady)return Result<JObject>.Success(Empty());
            if(!scopes.ProfileReady || storage==null || !player.Equals(scopes.LocalPlayer) || personal==null || storageApi==null)
                return Result<JObject>.Failure(storageError??new CoreError(CoreErrorCode.SourceUnavailable,"Local player settings are not ready."));
            var saved=storageApi.ReadSystemFile(personal);
            return saved.IsSuccess ? Result<JObject>.Success((JObject)OperationJournal.Parse(saved.Value.Json)) : Result<JObject>.Failure(saved.Error);
        }
        private Result<Unit> CheckResource(SessionAccess access,SettingSpec spec,string id,ScopeRef scope)
        {
            ResourceKind? actual;
            bool game=GameMedia.TryResolveAddress(id,out _,out _);
            if((game||spec.ResourceTarget==null)&&!spec.Choices.Contains(id,StringComparer.Ordinal)&&spec.NativeResource!=id&&DefaultResource(spec)!=id)
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Resource is outside the declared choices.");
            if(game)
            {
                actual=resolveNativeKind?.Invoke(access,id,scope);
                if(!actual.HasValue)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The game resource is unavailable: "+id);
                if(spec.ResourceTarget?.Accepts(actual.Value)==false)
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Game resource format is incompatible with the setting.");
            }
            else
            {
                var published=resolvePublished?.Invoke(access,id,scope);
                if(published==null)
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Resource is unavailable: "+id);
                if(!SettingSnapshot.MatchesPublished(spec.ResourceTarget,published.Descriptor))
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Resource is not selectable for this purpose and subject.");
                actual=published.Descriptor.Kind;
            }
            if(spec.ResourceKinds.Count!=0 && (!actual.HasValue || !spec.ResourceKinds.Contains(actual.Value)))
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Resource does not have any of the declared kinds: "+id);
            return Result<Unit>.Success(Unit.Value);
        }
        private static string? DefaultResource(SettingSpec? spec)=>spec?.Kind==SettingValueKind.Resource?
            (string?)OperationJournal.Parse(spec.DefaultJson):null;
        private ResourceKind? MediaKind(SessionAccess access,string id,ScopeRef scope) => GameMedia.TryResolveAddress(id,out _,out _)
            ?resolveNativeKind?.Invoke(access,id,scope):resolvePublished?.Invoke(access,id,scope)?.Descriptor.Kind;
        private string Fingerprint(SessionAccess access,string id,ScopeRef scope)
        {
            if(GameMedia.TryResolveAddress(id,out _,out _))return id+"#"+resolveNativeKind?.Invoke(access,id,scope);
            var published=resolvePublished?.Invoke(access,id,scope);
            return published==null?resourceRevision().ToString(System.Globalization.CultureInfo.InvariantCulture):
                published.Identity.Version+"/"+published.Identity.Sha256+"/"+published.Descriptor.Kind;
        }
        private bool Available(SessionAccess access,SettingSpec spec,string json,ScopeRef scope) =>
            spec.Kind!=SettingValueKind.Resource || OperationJournal.Parse(json) is JValue v && v.Type==JTokenType.String && CheckResource(access,spec,(string)v!,scope).IsSuccess;
        private Result<SettingSnapshot> Snapshot(SessionAccess access,string key,ScopeRef scope,JObject body)
        {
            declarations.TryGetValue(key,out var declaration);
            var spec=declaration?.Spec;
            var saved=body["values"]![key] as JObject;
            if(spec!=null && saved!=null && !MatchesHistory(saved,spec)){declaration=null;spec=null;}
            if(spec==null && saved==null) return Result<SettingSnapshot>.Failure(CoreErrorCode.SourceUnavailable,"Unknown setting: "+key);
            if(Provider(key)!=access.Provider.Value && (spec?.VisibleToOtherProviders==false || (bool?)saved?["visible"]==false))
                return Result<SettingSnapshot>.Failure(CoreErrorCode.NotAuthorized,"This setting is private to its provider.");
            ScopeKind? required=spec?.RequiredScope??(ScopeKind?)(int?)saved?["requiredScope"];
            if(required.HasValue && scope.Kind!=required.Value) return Result<SettingSnapshot>.Failure(CoreErrorCode.ScopeClosed,"Setting is unavailable in this scope.");
            string? chosen=saved?["value"]?.ToString(Formatting.None);
            bool usable=spec!=null && (chosen==null||Value(spec,chosen).IsSuccess && Available(access,spec,chosen,scope));
            string? declaredOverride=null;
            TryResolveDefaultOverride(access,key,spec,scope,out declaredOverride,out string? effectiveOverride);
            string? effective=null;
            var source=SettingSource.Unavailable;
            if(chosen!=null && usable){effective=chosen;source=SettingSource.PlayerOverride;}
            else if(effectiveOverride!=null){effective=effectiveOverride;source=SettingSource.DefaultOverride;}
            else if(TryResolveConfigDefault(access,spec,Provider(key),scope,false,out string? configEffective)){effective=configEffective;source=SettingSource.ProviderDefault;}
            else if(spec!=null && Available(access,spec,spec.DefaultJson,scope)){effective=spec.DefaultJson;source=SettingSource.ProviderDefault;}
            else if(spec?.NativeResource!=null && CheckResource(access,spec,spec.NativeResource,scope).IsSuccess)
            {effective=new JValue(spec.NativeResource).ToString(Formatting.None);source=SettingSource.Native;}
            bool canEdit=(spec?.Manageable ?? (bool)saved!["manageable"]!) || Provider(key)==access.Provider.Value;
            var writer=spec?.Writer??(SettingWriter?)((int?)saved?["writer"])??SettingWriter.Personal;
            bool authority=writer==SettingWriter.Personal ? personal!=null&&!personal.IsReadOnly :
                access.IsAuthority&&access.CanRead(new OwnerRef(OwnerKind.Team,"party"));
            return Result<SettingSnapshot>.Success(new SettingSnapshot(key,spec?.Title??(string)saved!["title"]!,spec?.Kind??(SettingValueKind)(int)saved!["kind"]!,
                writer,new Revision(Version(body,key)),chosen,spec?.DefaultJson,effective,source,spec!=null,usable,canEdit&&authority&&access.IsProfileReady,
                spec?.Choices,spec?.Minimum,spec?.Maximum,spec?.NativeResource,SettingTargets.For(key,writer,scope,access.LocalPlayer),declaration?.Revision??default,spec?.ResourceKinds,
                effective!=null&&spec?.Kind==SettingValueKind.Resource?MediaKind(access,(string)OperationJournal.Parse(effective)!,scope):null,spec?.ResourceTarget)
                {CanRequestHostChange=access.IsProfileReady&&GuestMayRequest(spec,scope),DefaultResource=DefaultResource(spec),DefaultOverrideJson=declaredOverride});
        }
        private static CoreError Stale(string key,long actual) => new CoreError(CoreErrorCode.StaleRevision,"The setting changed after it was displayed.","revision",actual,new[]{key});
    }
}
