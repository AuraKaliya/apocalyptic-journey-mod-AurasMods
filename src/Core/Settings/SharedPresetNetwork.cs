using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Settings
{
    internal sealed partial class SettingsService
    {
        private NetworkActionService? network;
        private SessionAccess? networkOwner;
        private IDisposable? sharedProjection;
        private string replicaRoom="";
        private const string SharedProjection="Settings.Host";
        private const string SystemProvider="Core/Settings";
        internal void AttachNetwork(NetworkActionService transport)
        {
            if(ReferenceEquals(network,transport))return;
            if(network!=null)throw new InvalidOperationException("Settings network transport is already bound.");
            network=transport;
            networkOwner=new SessionAccess(scopes,SystemProvider,"SharedPreset",log);
            var settings=new Api(this,networkOwner);
            var commands=network.Bind(networkOwner);
            foreach(var kind in NetworkCommandWire.Scopes)
            {
                var spec=new NetworkActionSpec("ApplyPreset."+kind,1,kind,NetworkInitiator.RoomMember,
                    "PublicSharedFields.v1","ApplySharedPreset.v1","SharedSettings.v1");
                var registered=commands.RegisterNetworkAction<SharedPatch>(spec,settings.ValidateRemote,settings.ApplyRemote);
                if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
            }
            sharedProjection=network.RegisterProjection(SharedProjection,SnapshotPublic,AcceptProjection);
            network.MembershipChanged+=RoomChanged;
            RoomChanged(network.CurrentMembership);
        }
        private void CloseNetwork()
        {
            if(network!=null)network.MembershipChanged-=RoomChanged;
            sharedProjection?.Dispose();networkOwner?.Close();networkOwner=null;network=null;
        }
        private void RoomChanged(NetworkMembership membership)
        {
            string next=membership.Connected&&!membership.IsHost?membership.RoomId:"";
            if(replicaRoom==next)return;
            replicaRoom=next;shared.Clear();Changed?.Invoke();
        }
        private bool GuestMayRequest(SettingSpec? spec,ScopeRef scope) => network?.CurrentMembership.Connected==true &&
            !network.CurrentMembership.IsHost && !scopes.IsAuthority &&
            spec?.Writer==SettingWriter.Host && spec.Manageable && spec.VisibleToOtherProviders &&
            (!spec.RequiredScope.HasValue||spec.RequiredScope==scope.Kind) && NetworkCommandWire.Scopes.Contains(scope.Kind);
        private IReadOnlyDictionary<string,string> SnapshotPublic(ScopeRef scope)
        {
            var snapshot=new Dictionary<string,string>(StringComparer.Ordinal);
            if(!shared.TryGetValue(scope,out var state))return snapshot;
            foreach(var property in ((JObject)state["versions"]!).Properties())
            {
                string key=property.Name;
                var entry=state["values"]![key] as JObject;
                declarations.TryGetValue(key,out var declaration);
                if(declaration!=null && (!declaration.Spec.VisibleToOtherProviders||declaration.Spec.Writer!=SettingWriter.Host))continue;
                if(entry!=null && (bool?)entry["visible"]!=true || entry==null&&declaration==null)continue;
                snapshot[key]=new JObject{["revision"]=property.Value.DeepClone(),["entry"]=entry?.DeepClone()??JValue.CreateNull()}.ToString(Formatting.None);
            }
            return snapshot;
        }
        private void AcceptProjection(ScopeRef scope,IReadOnlyDictionary<string,string?> rows)
        {
            string? batch=network?.ActiveProjectionBatch;
            void Reject(CoreErrorCode code) => Diag.For(log,"settings.shared.rejected")?.Write(("scope",scope.InstanceId),
                ("batch",batch),("rejected",rows.Count),("code",code));
            if(network?.CurrentMembership.Connected!=true||network.CurrentMembership.IsHost||scopes.IsAuthority||!scopes.IsLive(scope))
            { Reject(CoreErrorCode.ScopeClosed);return; }
            if(!shared.TryGetValue(scope,out var previous))previous=Empty();
            var body=(JObject)previous.DeepClone();
            var values=(JObject)body["values"]!;var versions=(JObject)body["versions"]!;
            int applied=0,stale=0;
            try
            {
                foreach(var row in rows)
                {
                    string key=row.Key;
                    if(!Qualified(key)){Reject(CoreErrorCode.InvalidInput);return;}
                    if(row.Value==null)
                    {
                        bool removed=values.Remove(key);
                        if(versions.Remove(key)||removed)applied++;
                        continue;
                    }
                    var item=OperationJournal.Parse(row.Value) as JObject;
                    if(item?["revision"]?.Type!=JTokenType.Integer||item["entry"]==null){Reject(CoreErrorCode.InvalidInput);return;}
                    long version=(long)item["revision"]!;
                    if(version<1){Reject(CoreErrorCode.InvalidInput);return;}
                    if(version<Version(body,key)){stale++;continue;}
                    var entry=item["entry"] as JObject;
                    if(entry==null&&item["entry"]!.Type!=JTokenType.Null || entry!=null&&(
                        (int?)entry["writer"]!=(int)SettingWriter.Host||(bool?)entry["visible"]!=true||
                        entry["title"]?.Type!=JTokenType.String||entry["value"]==null)){Reject(CoreErrorCode.InvalidInput);return;}
                    if(version!=Version(body,key)||!JToken.DeepEquals(entry,values[key]))applied++;
                    if(entry==null)values.Remove(key);else values[key]=entry.DeepClone();
                    versions[key]=version;
                }
            }
            catch(Exception){Reject(CoreErrorCode.InvalidInput);throw;}
            if(stale>0)Diag.For(log,"settings.shared.stale")?.Write(("scope",scope.InstanceId),("batch",batch),
                ("stale",stale),("code",CoreErrorCode.StaleRevision));
            if(JToken.DeepEquals(body,previous))return;
            shared[scope]=body;
            Diag.For(log,"settings.shared.applied")?.Write(("scope",scope.InstanceId),("batch",batch),
                ("count",applied),("stale",stale),("unchanged",rows.Count-applied-stale));
            Changed?.Invoke();
        }
        internal sealed class SharedPatch
        {
            public SharedField[] Fields { get; set; }=Array.Empty<SharedField>();
        }
        internal sealed class SharedField
        {
            public string Key { get; set; }="";
            public long Revision { get; set; }=-1;
            public string Definition { get; set; }="";
            public string? Json { get; set; }
        }
        private sealed partial class Api
        {
            private INetworkActionApi? networkApi;
            // Bind an explicit resource choice to the release shown on the guest. A retry keeps the original digest.
            private static string DefinitionKey(Declaration declaration,string? release)=>
                AtomicFileStore.Key(release==null?declaration.Signature:declaration.Signature+"\n"+release);
            internal Result<Unit> ValidateRemote(NetworkActionContext<SharedPatch> action)
            {
                var fields=action.Payload.Fields;
                if(fields==null||fields.Length==0||fields.Length>64||fields.Any(f=>f==null||!Qualified(f.Key)||f.Revision<0)||
                    fields.Select(f=>f.Key).Distinct(StringComparer.Ordinal).Count()!=fields.Length)
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Select distinct, versioned shared settings.");
                foreach(var field in fields)
                {
                    if(!service.declarations.TryGetValue(field.Key,out var declared)||declared.Spec.Writer!=SettingWriter.Host||
                        !declared.Spec.Manageable||!declared.Spec.VisibleToOtherProviders)
                        return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"This field is not open to shared management.");
                    if(declared.Spec.RequiredScope.HasValue&&declared.Spec.RequiredScope!=action.Scope.Kind)
                        return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"The selected setting is outside the original scope.");
                    string? release=null;
                    if(declared.Spec.Kind==SettingValueKind.Resource&&field.Json!=null)
                    {
                        var valid=declared.Proposed(action.Scope,null,field.Json,out _);
                        if(!valid.IsSuccess)return Result<Unit>.Failure(valid.Error);
                        release=service.Fingerprint(access,(string)OperationJournal.Parse(valid.Value)!,action.Scope);
                    }
                    if(DefinitionKey(declared,release)!=field.Definition)
                        return Result<Unit>.Failure(CoreErrorCode.Conflict,"The host's setting declaration or selected resource differs: "+field.Key);
                    var current=GetEffectiveSetting(field.Key,action.Scope);
                    if(!current.IsSuccess)return Result<Unit>.Failure(current.Error);
                    if(current.Value.Revision.Value!=field.Revision)return Result<Unit>.Failure(Stale(field.Key,current.Value.Revision.Value));
                }
                return Result<Unit>.Success(Unit.Value);
            }
            internal Result<string> ApplyRemote(IStagingContext write,NetworkActionContext<SharedPatch> action)
            {
                var changed=Stage(write,action.Payload.Fields.Select(f=>new Change(f.Key,new Revision(f.Revision),f.Json)).ToArray());
                if(!changed.IsSuccess)return Result<string>.Failure(changed.Error);
                Diag.For(service.log,"settings.shared.staged")?.Write(("operation",write.Operation),("scope",action.Scope.InstanceId),("count",action.Payload.Fields.Length));
                var rows=new JArray();
                var draft=service.drafts[(write.Operation,SettingWriter.Host)].Body;
                foreach(var field in action.Payload.Fields)
                {
                    var actual=GetEffectiveSetting(field.Key,action.Scope,write);
                    if(!actual.IsSuccess)return Result<string>.Failure(actual.Error);
                    rows.Add(new JObject{["key"]=field.Key,["revision"]=actual.Value.Revision.Value,["effectiveJson"]=actual.Value.EffectiveJson,
                        ["entry"]=draft["values"]![field.Key]?.DeepClone()??JValue.CreateNull()});
                }
                return Result<string>.Success(new JObject{["rows"]=rows}.ToString(Formatting.None));
            }
            public Result<NetworkTicket> RequestSharedPreset(PresetPlanRef plan,PresetGroupSelection group,string intentId)
            {
                var control=access.CheckControl();if(!control.IsSuccess)return Result<NetworkTicket>.Failure(control.Error);
                if(service.network==null||!service.network.CurrentMembership.Connected||service.network.CurrentMembership.IsHost)
                    return Result<NetworkTicket>.Failure(CoreErrorCode.SourceUnavailable,"An authenticated remote host is required.");
                if(plan==null||!plans.TryGetValue(plan.Value,out var frozen)||!ReferenceEquals(frozen.Ref,plan)||!frozen.Owner.Equals(access.LocalPlayer)||
                    !access.CheckRead(frozen.Scope).IsSuccess)return Result<NetworkTicket>.Failure(CoreErrorCode.ScopeClosed,"The preset preview or its scope has ended.");
                if(group==null||group.Writer!=SettingWriter.Host||group.Keys.Count==0||group.Keys.Count>64||group.Keys.Distinct().Count()!=group.Keys.Count)
                    return Result<NetworkTicket>.Failure(CoreErrorCode.InvalidInput,"Select one nonempty group of shared settings.");
                var patch=new List<SharedField>();
                foreach(string key in group.Keys.OrderBy(k=>k,StringComparer.Ordinal))
                {
                    if(!frozen.Values.TryGetValue(key,out var item)||!item.Row.RequiresHostRequest||item.Row.Blocked!=null||
                        item.Definition==null||!service.declarations.TryGetValue(key,out var current)||!ReferenceEquals(current,item.Definition))
                        return Result<NetworkTicket>.Failure(CoreErrorCode.NotAuthorized,"Preview this shared field again: "+key);
                    patch.Add(new SharedField{Key=key,Revision=item.Row.Revision.Value,Definition=DefinitionKey(current,item.Release),Json=item.Row.ProposedJson});
                }
                var commands=networkApi??=service.network.Bind(access);
                string room=service.network.CurrentMembership.RoomId;
                using var correlation=Diag.Owner(service.log)?.Correlate(intentId);
                Diag.For(service.log,"settings.shared.requested")?.Write(("provider",access.Provider),("module",access.Module),
                    ("intent",intentId),("scope",frozen.Scope.InstanceId),("count",patch.Count));
                var sent=commands.SubmitNetworkAction(new NetworkActionRequest<SharedPatch>(SystemProvider+"/ApplyPreset."+frozen.Scope.Kind,1,
                    frozen.Scope,intentId,new SharedPatch{Fields=patch.ToArray()}));
                if(!sent.IsSuccess)return sent;
                IDisposable? observer=null;
                bool terminal=false;
                var watched=commands.ObserveNetworkResult(sent.Value,receipt=>{
                    if(receipt.Status==OperationStatus.Accepted)return;
                    terminal=true;observer?.Dispose();
                    if(receipt.Status!=OperationStatus.Committed||receipt.ResultJson==null||service.replicaRoom!=room||!service.scopes.IsLive(frozen.Scope))return;
                    var read=OperationJournal.Parse(receipt.ResultJson);
                    if(read["rows"] is not JArray rows)return;
                    var projection=new Dictionary<string,string?>(StringComparer.Ordinal);
                    foreach(var row in rows.OfType<JObject>())
                    {
                        string? key=(string?)row["key"];
                        if(key==null||!group.Keys.Contains(key)||!projection.TryAdd(key,row.ToString(Formatting.None)))return;
                    }
                    if(projection.Count==group.Keys.Count)service.AcceptProjection(frozen.Scope,projection);
                });
                if(watched.IsSuccess){observer=watched.Value;if(terminal)observer.Dispose();}
                return sent;
            }
        }
    }
}
