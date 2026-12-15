using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Settings
{
    public enum SettingValueKind { Boolean, Integer, Number, Text, Resource }
    public enum SettingWriter { Personal, Host }
    public enum SettingSource { PlayerOverride, DefaultOverride, ProviderDefault, Native, Unavailable }

    public sealed class DefaultOverrideDeclaration
    {
        public string Key { get; }
        public string ValueJson { get; }
        public Revision Revision { get; }
        public ProviderId Declarer { get; }
        public DefaultOverrideDeclaration(string key,string valueJson,Revision revision,ProviderId declarer)
        {
            Key=key ?? throw new ArgumentNullException(nameof(key));
            ValueJson=valueJson ?? throw new ArgumentNullException(nameof(valueJson));
            Revision=revision;
            Declarer=declarer;
        }
    }

    public static class SettingTargets
    {
        /// <summary>Use this key for the setting in OperationRequest.ExpectedRevisions.</summary>
        public static string For(string key,SettingWriter writer,ScopeRef scope,OwnerRef player)
        {
            static string Part(string value)=>value.Length.ToString(CultureInfo.InvariantCulture)+"#"+value;
            string origin=writer==SettingWriter.Personal?Part(player.Kind.ToString())+Part(player.Id):
                Part(scope.Kind.ToString())+Part(scope.InstanceId)+Part(scope.Generation.ToString(CultureInfo.InvariantCulture))+
                Part(scope.Owner.Kind.ToString())+Part(scope.Owner.Id);
            return "setting/"+Part(writer.ToString())+origin+Part(key);
        }
    }

    public sealed class SettingSpec
    {
        public string LocalId { get; }
        public string Title { get; }
        public SettingValueKind Kind { get; }
        public string DefaultJson { get; }
        public SettingWriter Writer { get; }
        public bool Manageable { get; }
        public bool VisibleToOtherProviders { get; }
        public string? NativeResource { get; }
        public decimal? Minimum { get; }
        public decimal? Maximum { get; }
        public IReadOnlyList<string> Choices { get; }
        public IReadOnlyList<ResourceKind> ResourceKinds { get; }
        /// <summary>Limits published choices by purpose and subject. Without a target only named choices and defaults are eligible.</summary>
        public ResourceTarget? ResourceTarget { get; }
        public ScopeKind? RequiredScope { get; }
        public SettingSpec(string localId,string title,SettingValueKind kind,string defaultJson,
            SettingWriter writer=SettingWriter.Personal,bool manageable=true,string? nativeResource=null,
            decimal? minimum=null,decimal? maximum=null,IEnumerable<string>? choices=null,ScopeKind? requiredScope=null,
            bool visibleToOtherProviders=true,IEnumerable<ResourceKind>? resourceKinds=null,ResourceTarget? resourceTarget=null)
        {
            LocalId=localId; Title=title; Kind=kind; DefaultJson=defaultJson; Writer=writer; Manageable=manageable; NativeResource=nativeResource;
            Minimum=minimum; Maximum=maximum; Choices=Array.AsReadOnly((choices??Array.Empty<string>()).ToArray()); RequiredScope=requiredScope;
            VisibleToOtherProviders=visibleToOtherProviders;
            ResourceKinds=Array.AsReadOnly((resourceKinds??Array.Empty<ResourceKind>()).Distinct().ToArray());
            ResourceTarget=resourceTarget;
        }
    }

    public sealed partial class SettingSnapshot
    {
        public string Key { get; }
        public string Title { get; }
        public SettingValueKind Kind { get; }
        public SettingWriter Writer { get; }
        public Revision Revision { get; }
        public string? PlayerJson { get; }
        public string? DefaultJson { get; }
        public string? EffectiveJson { get; }
        public SettingSource Source { get; }
        public bool DeclarationAvailable { get; }
        public bool SelectedSourceAvailable { get; }
        public bool CanWrite { get; }
        public bool CanRequestHostChange { get; internal set; }
        public IReadOnlyList<string> Choices { get; }
        public IReadOnlyList<ResourceKind> ResourceKinds { get; }
        public decimal? Minimum { get; }
        public decimal? Maximum { get; }
        public string? NativeResource { get; }
        public string TargetId { get; }
        public Revision DeclarationRevision { get; }
        public ResourceKind? EffectiveResourceKind { get; }
        public ResourceTarget? ResourceTarget { get; }
        public string? DefaultResource { get; internal set; }
        public string? DefaultOverrideJson { get; internal set; }
        public SettingSnapshot(string key,string title,SettingValueKind kind,SettingWriter writer,Revision revision,
            string? playerJson,string? defaultJson,string? effectiveJson,SettingSource source,bool declarationAvailable,bool selectedSourceAvailable,bool canWrite,
            IEnumerable<string>? choices=null,decimal? minimum=null,decimal? maximum=null,string? nativeResource=null,string targetId="",Revision declarationRevision=default,
            IEnumerable<ResourceKind>? resourceKinds=null,ResourceKind? effectiveResourceKind=null,ResourceTarget? resourceTarget=null)
        { Key=key;Title=title;Kind=kind;Writer=writer;Revision=revision;PlayerJson=playerJson;DefaultJson=defaultJson;EffectiveJson=effectiveJson;
          Source=source;DeclarationAvailable=declarationAvailable;SelectedSourceAvailable=selectedSourceAvailable;CanWrite=canWrite;
          Choices=Array.AsReadOnly((choices??Array.Empty<string>()).ToArray());Minimum=minimum;Maximum=maximum;NativeResource=nativeResource;
          TargetId=targetId;DeclarationRevision=declarationRevision;ResourceKinds=Array.AsReadOnly((resourceKinds??Array.Empty<ResourceKind>()).ToArray());EffectiveResourceKind=effectiveResourceKind;
          ResourceTarget=resourceTarget; }
    }

    public sealed class PresetChange
    {
        public string Key { get; }
        /// <summary>Null removes the player's override. Otherwise this is a complete JSON value in the declared type.</summary>
        public string? ValueJson { get; }
        public PresetChange(string key,string? valueJson) { Key=key;ValueJson=valueJson; }
    }
    public sealed class PresetData
    {
        public IReadOnlyList<PresetChange> Items { get; }
        public PresetData(IEnumerable<PresetChange> items) { Items=Array.AsReadOnly(items.ToArray()); }
    }
    public sealed class PresetRow
    {
        public string Key { get; }
        public SettingWriter? Writer { get; }
        public string? CurrentJson { get; }
        public string? ProposedJson { get; }
        public Revision Revision { get; }
        public bool SourceAvailable { get; }
        public CoreError? Blocked { get; }
        public bool RequiresHostRequest { get; }
        public PresetRow(string key,SettingWriter? writer,string? currentJson,string? proposedJson,Revision revision,bool sourceAvailable,CoreError? blocked)
            :this(key,writer,currentJson,proposedJson,revision,sourceAvailable,blocked,false){}
        public PresetRow(string key,SettingWriter? writer,string? currentJson,string? proposedJson,Revision revision,bool sourceAvailable,CoreError? blocked,bool requiresHostRequest)
        {Key=key;Writer=writer;CurrentJson=currentJson;ProposedJson=proposedJson;Revision=revision;SourceAvailable=sourceAvailable;Blocked=blocked;RequiresHostRequest=requiresHostRequest;}
    }
    public sealed class PresetPlanRef { public string Value { get; } public PresetPlanRef(string value) { Value=value; } }
    public sealed class PresetPlan : IDisposable
    {
        public PresetPlanRef Ref { get; }
        public ScopeRef Scope { get; }
        public IReadOnlyList<PresetRow> Rows { get; }
        private Action? release;
        public PresetPlan(PresetPlanRef reference,ScopeRef scope,IEnumerable<PresetRow> rows,Action release)
        { Ref=reference;Scope=scope;Rows=Array.AsReadOnly(rows.ToArray());this.release=release; }
        public void Dispose() { System.Threading.Interlocked.Exchange(ref release,null)?.Invoke(); }
    }
    public sealed class PresetGroupSelection
    {
        public SettingWriter Writer { get; }
        public IReadOnlyList<string> Keys { get; }
        public PresetGroupSelection(SettingWriter writer,IEnumerable<string> keys) { Writer=writer; Keys=Array.AsReadOnly(keys.ToArray()); }
    }
    public sealed class SettingPreview
    {
        public string Binding { get; }
        public string Key { get; }
        public string Resource { get; }
        public ScopeRef Scope { get; }
        public Revision Revision { get; }
        public SettingPreview(string binding,string key,string resource,ScopeRef scope,Revision revision)
        { Binding=binding;Key=key;Resource=resource;Scope=scope;Revision=revision; }
    }

    public interface ISettingsApi
    {
        Result<string> RegisterSetting(SettingSpec spec);
        Result<string> UpdateSetting(string key,Revision expectedDeclarationRevision,SettingSpec spec);
        Result<Unit> UnregisterSetting(string key);
        Result<IReadOnlyList<SettingSnapshot>> ListSettings(ScopeRef scope);
        Result<IDisposable> ObserveSettings(ScopeRef scope,Action<IReadOnlyList<SettingSnapshot>> listener);
        Result<SettingSnapshot> GetEffectiveSetting(string key, ScopeRef scope, IStagingContext? ownDraft=null);
        Result<StepId> SetPlayerOverride(IStagingContext write,string key,Revision expected,string valueJson);
        Result<StepId> ClearPlayerOverride(IStagingContext write,string key,Revision expected);
        Result<PresetData> ExportPreset(IEnumerable<string> keys,ScopeRef scope);
        Result<PresetPlan> PlanPresetImport(PresetData data,ScopeRef scope);
        Result<StepId> ApplyPreset(IStagingContext write,PresetPlanRef plan,PresetGroupSelection group);
        /// <summary>Submit a previewed shared group for authority validation. Read the original ticket through INetworkActionApi.</summary>
        Result<NetworkTicket> RequestSharedPreset(PresetPlanRef plan,PresetGroupSelection group,string intentId);
        Result<SettingPreview> BeginPreview(string binding,string key,string resource,ScopeRef scope,Revision expected);
        Result<string> CompletePreview(SettingPreview preview);
        Result<Unit> CancelPreview(string binding);
        Result<DefaultOverrideDeclaration> DeclareDefaultOverride(string key,string valueJson);
        Result<Unit> WithdrawDefaultOverride(string key);
        Result<DefaultOverrideDeclaration?> GetDefaultOverride(string key);
        Result<IReadOnlyList<DefaultOverrideDeclaration>> ListDefaultOverrides();
        Result<IDisposable> ObserveDefaultOverrides(Action<IReadOnlyList<DefaultOverrideDeclaration>> listener);
        Result<Unit> ReloadConfig(string? provider=null);
    }
}
