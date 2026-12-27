using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class RecordChange
    {
        public string Adventure="",Actor="",Provider="",Career="",Field="",Action="",Parent="",Before="",After="",Operation="",Value="",Phase="",OriginalBody="",ActualBody="";
        public int Fields,Hp,Maximum;
        internal string Identity()=>RecordHash(new[]{Adventure,Actor,Provider,Career,Field,Action,Parent,Before,After,OriginalBody});
        internal string Evidence()=>RecordHash(new object[]{Operation,Fields,Hp,Maximum,ActualBody,After});
        internal bool Valid()=>Operation==Identity()&&WalletNative.Digest(Action)&&WalletNative.Digest(Before)&&After==ContentHash(Value)&&
            Value.Length<=524288&&ValidId(Field)&&ValidId(Provider)&&ValidId(Career)&&ValidId(Actor)&&ValidId(Adventure)&&
            (Parent==""||WalletNative.Digest(Parent))&&Field.StartsWith(Provider+".",StringComparison.Ordinal);
    }
    private sealed class RecordJournal
    {
        public string Adventure="",Actor="",Field="",Head="";public string? LastValue;
        public List<string> Completed=new();
        public List<RecordChange> Pending=new();
        [JsonIgnore] internal string Path="",FileHash="";
        [JsonIgnore] internal NetworkReceiptPoll? Ticket;
        [JsonIgnore] internal string TicketFor="",LastReason="";
    }
    private sealed class RecordRequest {public string Actor="",Adventure="",Field="",Operation="",Evidence="";}
    private sealed class RecordAnchor {public string Actor="",Adventure="",Field="",Operation="",After="",Evidence="",Value="";public HealthProof? Health;}
    private const string AnchorPrefix="Aura.Core.Record.Anchor.",SignalPrefix="Aura.Core.Record.Proposal.";
    private readonly Dictionary<(string Save,string Actor,string Field),RecordJournal> personalJournals=new();
    private readonly Dictionary<string,RecordChange> originalRecordInputs=new(StringComparer.Ordinal);
    private readonly Dictionary<ScopeRef,string> recordAdventureViews=new();
    private readonly Dictionary<(ScopeRef Scope,string Field),string> recordHeadViews=new();
    private IDisposable? recordAdventureLease;
    private TimeSpan recordPoll;
    private static string RecordHash(object value)=>AtomicFileStore.Key(JsonConvert.SerializeObject(value,Formatting.None));
    private static string ContentHash(string? value)=>RecordHash(new[]{value});
    private static string AnchorKey(string field)=>AnchorPrefix+AtomicFileStore.Key(field);
    private static string OperationKey(string op)=>"Aura.Core.Record.Done."+op;
    private static string SignalKey(string field)=>SignalPrefix+AtomicFileStore.Key(field);
    private static string? Held(RoleTable role,string field)=>role.SpecialVarMap.TryGetValue(field,out var value)?value:null;
    private static void Put(RoleTable role,string field,string? value){if(value==null)role.SpecialVarMap.Remove(field);else role.SpecialVarMap[field]=value;}
    private RecordJournal PersonalJournal(string adventure,string player,string field)
    {
        var key=(adventure,player,field);
        if(personalJournals.TryGetValue(key,out var held))return held;
        string id=RecordHash(new[]{adventure,player,field});
        string path=AtomicFileStore.Resolve(cards.RecordDataRoot,"Records/Combat/"+id.Substring(0,28)+".json");
        var result=new RecordJournal{Adventure=adventure,Actor=player,Field=field,Path=path};
        byte[]? bits=null;
        try{bits=File.ReadAllBytes(path);}catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        if(bits!=null)
        {
            var wrapper=JObject.Parse(AtomicFileStore.ReadUtf8(bits));
            if(wrapper["data"] is not JObject data||(string?)wrapper["digest"]!=RecordHash(data))throw new IOException("The original personal record journal failed verification.");
            result=data.ToObject<RecordJournal>()??throw new IOException("Missing personal record journal.");
            if(result.Adventure!=adventure||result.Actor!=player||result.Field!=field||result.Pending.Any(c=>!c.Valid()||c.Actor!=player||c.Adventure!=adventure||c.Field!=field))
                throw new IOException("The original personal record journal belongs to another identity.");
            string parent=result.Head;
            foreach(var p in result.Pending){if(p.Parent!=parent)throw new IOException("The original personal record chain is incomplete.");parent=p.Operation;}
            result.Path=path;result.FileHash=AtomicFileStore.Digest(bits);
        }
        else if(RoleTable.Instance?.Id==player&&Held(RoleTable.Instance,AnchorKey(field)) is string nativeHead&&WalletNative.Digest(nativeHead))
        {result.Head=nativeHead;result.LastValue=Held(RoleTable.Instance,field);}
        personalJournals.Add(key,result);return result;
    }
    private void SavePersonal(RecordJournal j)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(j.Path)!);
        using var guard=new FileStream(j.Path+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        if(AtomicFileStore.Fingerprint(j.Path)!=j.FileHash)throw new IOException("Another process changed this original personal record.");
        var data=JObject.FromObject(j);
        var bytes=AtomicFileStore.Utf8(new JObject{["data"]=data,["digest"]=RecordHash(data)}.ToString(Formatting.None));
        AtomicFileStore.Write(j.Path,bytes);j.FileHash=AtomicFileStore.Digest(bytes);
    }
    private string? ReadPersonalRecord(RoleTable role,string adventure,string field,bool reconcile=true)
    {
        var book=PersonalJournal(adventure,role.Id,field);
        if(reconcile)RepairObserved(book,role);
        if(book.Pending.Any(r=>r.Phase!="Applied"))throw new InvalidOperationException("原面相操作的执行结果尚待对账。");
        if(book.Head.Length!=0&&(Held(role,AnchorKey(field))!=book.Head||book.LastValue!=Held(role,field)))throw new InvalidOperationException("原角色与已确认的冒险记录来自不同进度。");
        return book.Pending.LastOrDefault()?.Value??Held(role,field);
    }
    private bool ChangePersonalRecord(RoleTable role,string adventure,string source,string provider,string action,string field,string? expected,string value,
        CareerStatusFields fields,Func<bool> apply,Func<string> observe)
    {
        var j=PersonalJournal(adventure,role.Id,field);
        if(j.Completed.Contains(action)||j.Pending.Any(r=>r.Action==action&&r.After==ContentHash(value)&&r.Phase=="Applied"))return false;
        if(expected!=ReadPersonalRecord(role,adventure,field))throw new InvalidOperationException("原面相记录已改变。");
        var delta=new RecordChange{Adventure=adventure,Actor=role.Id,Provider=provider,Career=source,Field=field,Action=action,
            Parent=j.Pending.LastOrDefault()?.Operation??j.Head,Before=ContentHash(expected),After=ContentHash(value),Value=value,Fields=(int)fields,
            OriginalBody=fields==CareerStatusFields.None?"":observe(),Phase="Applying"};
        delta.Operation=delta.Identity();
        j.Pending.Add(delta);
        try{SavePersonal(j);}catch{j.Pending.Remove(delta);throw;}
        bool applied=apply();
        if(!applied)
        {
            if(fields==CareerStatusFields.None||observe()==delta.OriginalBody){j.Pending.Remove(delta);SavePersonal(j);}
            else RecordReason(j,delta,"原生交换仅部分生效，保留原单待核。");
            return false;
        }
        delta.Hp=role.San;delta.Maximum=role.MaxSan;delta.ActualBody=fields==CareerStatusFields.None?"":observe();delta.Phase="Applied";
        if(fields!=CareerStatusFields.None)Put(role,FactKey(delta.Operation),NativeRecordFact(delta));
        StartHealth(role,delta);
        try{SavePersonal(j);}catch{delta.Phase="Applying";throw;}
        Diag.For(log, "career.record-applied")?.Write(("actor", role.Id), ("operation", delta.Operation), ("waiting", "original-save"));
        SyncPersonal(j,role);
        return true;
    }
    private static string NativeRecordFact(RecordChange change)=>new JArray(change.Operation,change.Hp,change.Maximum,change.ActualBody,change.Evidence()).ToString(Formatting.None);
    private void RepairObserved(RecordJournal book,RoleTable role)
    {
        foreach(var step in book.Pending.Where(r=>r.Phase=="Applying"))
        {
            if(step.Fields==0){step.Hp=role.San;step.Maximum=role.MaxSan;}
            else
            {
                string? raw=Held(role,FactKey(step.Operation));if(raw==null)continue;
                var f=JArray.Parse(raw);
                if(f.Count!=5||(string?)f[0]!=step.Operation||f[1].Type!=JTokenType.Integer||f[2].Type!=JTokenType.Integer||!WalletNative.Digest((string?)f[3]))continue;
                step.Hp=(int)f[1];step.Maximum=(int)f[2];step.ActualBody=(string)f[3]!;
                if((string?)f[4]!=step.Evidence())continue;
            }
            step.Phase="Applied";try{SavePersonal(book);}catch{step.Phase="Applying";throw;}
        }
    }
    private void ConfigurePersonalRecords()
    {
        InstallRecordNativeHooks();
        recordAdventureLease=network.RegisterMemberProjection("Career.PersonalRecordSave.v1",(scope,member)=>
        {
            var result=new Dictionary<string,string>();
            if(scope.Kind==ScopeKind.Adventure&&IsFieldAuthority&&GameSaveManager.GetNowSave() is SaveInfo save&&RecordAdventureId(save) is string id&&id.Length>0)
            {
                NativeWriteReceipt.Check(save);
                result["save"]=id;
                PublishMaximumOrders(save,member,result);
                foreach(var item in save.GameVars.Where(x=>x.Key.StartsWith(AnchorPrefix,StringComparison.Ordinal)))
                {
                    var anchor=JsonConvert.DeserializeObject<RecordAnchor>(item.Value);
                    if(anchor!=null&&anchor.Actor==member&&anchor.Adventure==id&&item.Key==HostAnchor(member,anchor.Field)&&
                        save.roleTable?.TryGetValue(member,out var role)==true&&Held(role,AnchorKey(anchor.Field))==anchor.Operation&&ContentHash(Held(role,anchor.Field))==anchor.After)
                        result["head/"+anchor.Field]=anchor.Operation+"/"+anchor.After;
                }
            }
            return result;
        },(scope,delta)=>{
            if(scope.Kind!=ScopeKind.Adventure)return;
            ReceiveMaximumOrders(scope,delta);
            if(delta.TryGetValue("save",out var id)){if(string.IsNullOrWhiteSpace(id))recordAdventureViews.Remove(scope);else recordAdventureViews[scope]=id!;}
            foreach(var pair in delta.Where(x=>x.Key.StartsWith("head/",StringComparison.Ordinal)))
            {var key=(scope,pair.Key.Substring(5));if(pair.Value==null)recordHeadViews.Remove(key);else recordHeadViews[key]=pair.Value;}
        });
        var registered=commands.RegisterNetworkAction<RecordRequest>(new NetworkActionSpec("CommitPersonalCombatRecord",1,ScopeKind.Adventure,NetworkInitiator.RoomMember,
            "Record.OriginalRole.v1","Record.OriginalSave.v1","Record.NativeSeal.v1"),c=>CheckRecordInput(c,false),(st,c)=>
            {
                var result=transactions.StageNativeStep(system,st,"record."+c.Payload.Operation,()=>CheckRecordInput(c,false),()=>
                {
                    var committed=CheckRecordInput(c,true);
                    if(!committed.IsSuccess)throw new InvalidOperationException(committed.Error.Message);
                });
                return result.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Operation):Result<string>.Failure(result.Error);
            });
        if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
        scopes.Released+=ReleaseRecordScope;
    }
    private void ReleaseRecordScope(ScopeRef scope)
    {ReleaseMaximumOrders(scope);recordAdventureViews.Remove(scope);if(scope.Kind==ScopeKind.Adventure){originalRecordInputs.Clear();observedHealth.Clear();durableHealthRead.Clear();trackedHealthKeys.Clear();trackedHealthRole=null;personalJournals.Clear();foreach(var key in recordHeadViews.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())recordHeadViews.Remove(key);}}
    private string PersonalAdventureId(ScopeRef adventure)=>IsFieldAuthority?RecordAdventureId(GameSaveManager.GetNowSave()):
        recordAdventureViews.TryGetValue(adventure,out var actual)?actual:"";
    private void TickPersonalRecords()
    {
        if(RuntimeClock.Elapsed<recordPoll)return;recordPoll=RuntimeClock.AfterMilliseconds(500);
        if(!scopes.ProfileReady||!system.HasLocalPlayer||RoleTable.Instance is not RoleTable role||role.Id!=system.LocalPlayer.Id)return;
        var adventures=scopes.OfKind(ScopeKind.Adventure);if(adventures.Count!=1)return;
        string id=PersonalAdventureId(adventures[0]);
        if(string.IsNullOrWhiteSpace(id))return;
        PollMaximumOrders(adventures[0],role,id);
        foreach(string field in declarations.Values.SelectMany(d=>d.Spec.PersonalRecordFields).Append(MaximumRecordField).Distinct().ToArray())
        {
            try{
                var j=PersonalJournal(id,role.Id,field);
                if(!IsFieldAuthority&&j.Head.Length!=0&&j.LastValue!=null&&Held(role,AnchorKey(field))!=j.Head&&
                    recordHeadViews.TryGetValue((adventures[0],field),out var confirmed)&&confirmed==j.Head+"/"+ContentHash(j.LastValue))
                {Put(role,field,j.LastValue);Put(role,AnchorKey(field),j.Head);}
                SyncPersonal(j,role);
            }
            catch(Exception error){Diag.For(log, "career.record-unavailable")?.Write(("field", field), ("reason", error.GetBaseException()));}
        }
    }
    private void SyncPersonal(RecordJournal j,RoleTable role)
    {
        RepairObserved(j,role);
        var delta=j.Pending.FirstOrDefault();if(delta==null||delta.Phase!="Applied"||j.Actor!=role.Id||RoleTable.Instance!=role)return;
        var adventures=scopes.OfKind(ScopeKind.Adventure);if(adventures.Count!=1)return;
        var scope=adventures[0];var room=network.CurrentMembership;
        string actual=IsFieldAuthority?RecordAdventureId(GameSaveManager.GetNowSave()):recordAdventureViews.TryGetValue(scope,out var known)?known:"";
        if(actual!=j.Adventure)return;
        var request=new RecordRequest{Adventure=j.Adventure,Actor=role.Id,Field=j.Field,Operation=delta.Operation,Evidence=delta.Evidence()};
        if(IsFieldAuthority)
        {
            originalRecordInputs[delta.Operation]=delta;
            var done=CommitRecord(role.Id,scope,request,true);
            if(done.IsSuccess)ConfirmRecord(j,role,delta);
            else RecordReason(j,delta,done.Error.Message);
            return;
        }
        if(!room.Connected||room.LocalMember!=role.Id)return;
        if(j.Ticket is {} poll&&j.TicketFor==delta.Operation)
        {
            if(!poll.SameParties(room))return;
            var reply=poll.Read(commands,room,allowRosterChange:true);
            if(!scopes.IsLive(scope)||!poll.SameParties(network.CurrentMembership))return;
            if(!reply.IsSuccess||reply.Value.Status==OperationStatus.Accepted)
            {
                // The verified host seal can arrive ahead of the receipt.
                if(recordHeadViews.TryGetValue((scope,j.Field),out var head)&&
                    head==delta.Operation+"/"+delta.After){j.Ticket=null;ConfirmRecord(j,role,delta);}
                return;
            }
            if(reply.Value.Status==OperationStatus.Committed){j.Ticket=null;ConfirmRecord(j,role,delta);return;}
            if(reply.Value.Error!=null)RecordReason(j,delta,reply.Value.Error.Message);
            if(reply.Value.Status!=OperationStatus.Rejected)return;
            j.Ticket=null;
        }
        string mark=SignalKey(j.Field);string? prior=Held(role,mark);
        try{role.SpecialVarMap[mark]=JsonConvert.SerializeObject(delta,Formatting.None);PlayerManager.Instance?.CmdSyncRoleTable(role);}
        finally{Put(role,mark,prior);}
        var ticket=commands.SubmitNetworkAction(new NetworkActionRequest<RecordRequest>(system.Provider.Value+"/CommitPersonalCombatRecord",1,scope,
            "rec/"+delta.Operation+"/"+Guid.NewGuid().ToString("N"),request));
        if(ticket.IsSuccess){j.Ticket=new NetworkReceiptPoll(ticket.Value,room,RuntimeClock.Elapsed);j.TicketFor=delta.Operation;}
    }
    private void RecordReason(RecordJournal j,RecordChange c,string reason)
    {
        if(j.LastReason==reason)return;j.LastReason=reason;
        Diag.For(log, "career.record-pending")?.Write(("actor", j.Actor), ("operation", c.Operation), ("reason", reason));
    }
    private void ConfirmRecord(RecordJournal j,RoleTable role,RecordChange change)
    {
        Put(role,j.Field,change.Value);Put(role,AnchorKey(j.Field),change.Operation);
        j.Head=change.Operation;j.LastValue=change.Value;j.Pending.RemoveAt(0);j.Completed.Add(change.Action);j.LastReason="";
        try{SavePersonal(j);}catch{personalJournals.Remove((j.Adventure,j.Actor,j.Field));throw;}
        RetireHealth(role,j,change);
        Diag.For(log, "career.record-committed")?.Write(("actor", j.Actor), ("operation", change.Operation), ("native", "verified"));
        if(active.TryGetValue(change.Career,out var actor)&&Live(actor))Send(actor,CareerMoment.PersonalRecordSettled,change.Field);
    }
    private void ClosePersonalRecords(){scopes.Released-=ReleaseRecordScope;recordAdventureLease?.Dispose();recordNativeHooks?.UnpatchAll(HealthPatches);recordAdventureViews.Clear();recordHeadViews.Clear();personalJournals.Clear();originalRecordInputs.Clear();observedHealth.Clear();durableHealthRead.Clear();trackedHealthKeys.Clear();trackedHealthRole=null;}
}
