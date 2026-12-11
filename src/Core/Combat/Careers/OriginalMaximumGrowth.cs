using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private const string MaximumRecordField="Core.OriginalMaximum",MaximumSource="Core.SettlementGrowth";
    private const string MaximumIssued="Aura.Core.Maximum.Issued/",MaximumDone="Aura.Core.Maximum.Completed/";
    private sealed class MaximumOrder
    {
        public string Adventure="",Player="",Seat="",Source="",Choice="",Signature="",Action="";
        public int Before,After,Percent,Flat;
        public long Sequence;
        internal string Identity()=>RankHash(Adventure,Player,Seat,Source,Choice,Signature);
        internal string Value()=>JsonConvert.SerializeObject(new object[]{Action,Before,After});
        internal bool Valid()=>Adventure.Length>0&&ValidId(Player)&&ValidId(Source)&&WalletNative.Digest(Choice)&&WalletNative.Digest(Signature)&&
            Seat.Length>0&&Before>=1&&Percent>=0&&Percent<=1000&&Flat>=0&&After==Target(Before,Percent,Flat)&&Action==Identity()&&Sequence>0;
        internal static int Target(int basis,int percent,int flat)=>(int)Math.Min(int.MaxValue,(long)basis+flat+((long)basis*percent+99)/100);
    }
    private readonly Dictionary<(ScopeRef Scope,string Id),MaximumOrder> maximumOrders=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),string> maximumRetryEvidence=new();
    private readonly Dictionary<string,MaximumOrder> unsavedMaximum=new(StringComparer.Ordinal);
    private readonly HashSet<string> maximumDisk=new(StringComparer.Ordinal);
    private string maximumArchive="";
    private readonly Dictionary<string,string> maximumWait=new(StringComparer.Ordinal);
    private static string? MaximumCompletionKey(RecordChange d)=>d.Career==MaximumSource&&d.Field==MaximumRecordField&&d.Provider=="Core"?MaximumDone+d.Action:null;
    private bool RecordSourceAvailable(SaveInfo save,RecordChange delta)
    {
        if(MaximumCompletionKey(delta)==null)return declarations.TryGetValue(delta.Career,out var owner)&&owner.Provider==delta.Provider&&owner.Spec.PersonalRecordFields.Contains(delta.Field);
        if(!save.GameVars.TryGetValue(MaximumIssued+delta.Action,out var raw))return false;
        var order=JsonConvert.DeserializeObject<MaximumOrder>(raw);
        return order!=null&&order.Valid()&&order.Adventure==delta.Adventure&&order.Player==delta.Actor&&order.Action==delta.Action&&
            order.Value()==delta.Value&&order.After==delta.Maximum&&delta.Fields==(int)CareerStatusFields.Health;
    }
    internal void SealMaximumGrowth(OriginalBody original,string choice,string signature,int percent,int flat)
    {
        if(!SameBenefitBody(original))return;
        var save=original.Save;
        var order=new MaximumOrder{Adventure=RecordAdventureId(save),Player=original.Player,Seat=original.Seat,Source=original.Track,
            Choice=choice,Signature=signature,Percent=percent,Flat=flat};
        order.Action=order.Identity();string key=MaximumIssued+order.Action;
        if(!save.GameVars.TryGetValue(key,out var raw))
        {
            int current=original.Body.MaxHp;
            if(current<1)throw new InvalidOperationException("The original body maximum is unavailable.");
            var earlier=ReadMaximumOrders(save,original.Player).OrderBy(x=>x.Sequence).ToArray();
            var pending=earlier.Where(x=>!save.GameVars.ContainsKey(MaximumDone+x.Action)).ToArray();
            foreach(var p in pending)
            {
                if(current==p.Before)current=p.After;
            }
            order.Before=current;order.After=MaximumOrder.Target(current,percent,flat);
            order.Sequence=earlier.Length==0?1:checked(earlier[earlier.Length-1].Sequence+1);
            if(!order.Valid())throw new InvalidOperationException("The original settlement identity is incomplete.");
            raw=JsonConvert.SerializeObject(order);
            unsavedMaximum[order.Action]=order;
            try{ArchiveMaximum(order);}catch(Exception e){Diag.For(log, "maximum.archive-pending")?.Write(("operation", order.Action), ("reason", e.GetBaseException()));}
            save.GameVars[key]=raw;
        }
        RestoreMaximumArchive(save);
        network.ProjectionsChanged();
        if(system.HasLocalPlayer&&system.LocalPlayer.Id==original.Player&&scopes.OfKind(ScopeKind.Adventure).Count==1)
            PollMaximumOrders(scopes.OfKind(ScopeKind.Adventure)[0],RoleTable.Instance,order.Adventure);
    }
    private static IEnumerable<MaximumOrder> ReadMaximumOrders(SaveInfo save,string member)
    {
        foreach(var entry in save.GameVars.Where(x=>x.Key.StartsWith(MaximumIssued,StringComparison.Ordinal)))
        {
            var order=JsonConvert.DeserializeObject<MaximumOrder>(entry.Value);
            if(order==null||!order.Valid()||entry.Key!=MaximumIssued+order.Action||order.Adventure!=RecordAdventureId(save))
                throw new InvalidOperationException("Invalid original maximum receipt.");
            if(order.Player==member)yield return order;
        }
    }
    private string MaximumDirectory(string id)=>AtomicFileStore.Resolve(cards.RecordDataRoot,"Records/Settlement/"+RecordHash(new[]{system.LocalPlayer.Id,id}));
    private void ArchiveMaximum(MaximumOrder order)
    {
        string path=Path.Combine(MaximumDirectory(order.Adventure),order.Action+".json");
        var data=JObject.FromObject(order);string digest=RecordHash(data);
        if(File.Exists(path))
        {
            var stored=JObject.Parse(AtomicFileStore.ReadUtf8(File.ReadAllBytes(path)));
            if((string?)stored["digest"]!=digest||!JToken.DeepEquals(data,stored["data"]))throw new IOException("The original settlement archive disagrees with this order.");
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFileStore.Write(path,AtomicFileStore.Utf8(new JObject{["data"]=data,["digest"]=digest}.ToString(Formatting.None)));
    }
    private void RestoreMaximumArchive(SaveInfo save)
    {
        string id=RecordAdventureId(save);if(!IsFieldAuthority||!system.HasLocalPlayer||id.Length==0)return;
        string path=MaximumDirectory(id);
        if(maximumArchive!=path)
        {
            if(Directory.Exists(path))foreach(string file in Directory.EnumerateFiles(path,"*.json"))
            {
                var stored=JObject.Parse(AtomicFileStore.ReadUtf8(File.ReadAllBytes(file)));
                var data=stored["data"] as JObject;var item=data?.ToObject<MaximumOrder>();
                if(item==null||data==null||!item.Valid()||item.Adventure!=id||Path.GetFileNameWithoutExtension(file)!=item.Action||(string?)stored["digest"]!=RecordHash(data))
                    throw new IOException("Invalid original settlement archive.");
                unsavedMaximum[item.Action]=item;
            }
            foreach(var member in save.roleTable.Keys)
                foreach(var item in ReadMaximumOrders(save,member))
                    if(!save.GameVars.ContainsKey(MaximumDone+item.Action))unsavedMaximum.TryAdd(item.Action,item);
            maximumArchive=path;
        }
        var backlog=unsavedMaximum.Values.Where(x=>x.Adventure==id).ToArray();if(backlog.Length==0)return;
        var disk=WalletNative.ReadAdventure(save).Data;bool write=false;
        foreach(var item in backlog)
        {
            string key=MaximumIssued+item.Action,raw=JsonConvert.SerializeObject(item);
            string? saved=(string?)disk["GameVars"]?[key];
            if(saved!=null&&saved!=raw)throw new IOException("The saved native settlement differs from its original.");
            save.GameVars[key]=raw;write|=saved==null;
        }
        if(write){NativeAdventureSave.Write(save);disk=WalletNative.ReadAdventure(save).Data;}
        foreach(var item in backlog)
        {
            if((string?)disk["GameVars"]?[MaximumIssued+item.Action]!=JsonConvert.SerializeObject(item))throw new IOException("The original settlement is waiting for its native save.");
            maximumDisk.Add(item.Action);unsavedMaximum.Remove(item.Action);
        }
        network.ProjectionsChanged();
    }
    private static string? VerifiedMaximumBefore(JObject disk,MaximumOrder order)
    {
        if((string?)disk["GameVars"]?[MaximumIssued+order.Action]!=JsonConvert.SerializeObject(order)||disk["GameVars"]?[MaximumDone+order.Action]!=null||
            disk["roleTable"]?[order.Player] is not JObject role||(int?)role["maxSan"]!=order.Before||role["san"]?.Type!=JTokenType.Integer||
            role["SpecialVarMap"] is not JObject vars)return null;
        string before=RecordHash(new[]{order.Player,order.Before.ToString(System.Globalization.CultureInfo.InvariantCulture),((int)role["san"]!).ToString(System.Globalization.CultureInfo.InvariantCulture)});
        var step=new RecordChange{Adventure=order.Adventure,Actor=order.Player,Provider="Core",Career=MaximumSource,Field=MaximumRecordField,Action=order.Action,
            Parent=(string?)vars[AnchorKey(MaximumRecordField)]??"",Before=ContentHash((string?)vars[MaximumRecordField]),After=ContentHash(order.Value()),OriginalBody=before};
        string operation=step.Identity();return vars[FactKey(operation)]==null&&disk["GameVars"]?[OperationKey(operation)]==null?operation:null;
    }
    private void PublishMaximumOrders(SaveInfo save,string member,IDictionary<string,string> target)
    {
        JObject? original=null;
        foreach(var order in ReadMaximumOrders(save,member).Where(x=>!save.GameVars.ContainsKey(MaximumDone+x.Action)&&maximumDisk.Contains(x.Action)))
        {
            target["maximum/"+order.Action]=JsonConvert.SerializeObject(order);
            original??=WalletNative.ReadAdventure(save).Data;
            if(VerifiedMaximumBefore(original,order) is string before)target["maximum-before/"+order.Action]=before;
        }
    }
    private void ReceiveMaximumOrders(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
    {
        var room=network.CurrentMembership;if(!room.Connected||room.IsHost)return;
        foreach(var p in delta.Where(x=>x.Key.StartsWith("maximum-before/",StringComparison.Ordinal)))
        {
            var key=(scope,p.Key.Substring("maximum-before/".Length));
            if(WalletNative.Digest(p.Value))maximumRetryEvidence[key]=p.Value!;else maximumRetryEvidence.Remove(key);
        }
        foreach(var p in delta.Where(x=>x.Key.StartsWith("maximum/",StringComparison.Ordinal)))
        {
            var key=(scope,p.Key.Substring(8));if(p.Value==null){maximumOrders.Remove(key);continue;}
            var o=JsonConvert.DeserializeObject<MaximumOrder>(p.Value);
            if(o!=null&&o.Player==room.LocalMember&&o.Valid()&&key.Item2==o.Action)maximumOrders[key]=o;
        }
    }
    private void ReleaseMaximumOrders(ScopeRef scope)
    {
        if(scope.Kind!=ScopeKind.Adventure)return;
        foreach(var key in maximumOrders.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())maximumOrders.Remove(key);
        foreach(var key in maximumRetryEvidence.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())maximumRetryEvidence.Remove(key);
        maximumWait.Clear();maximumArchive="";maximumDisk.Clear();
    }
    private void PollMaximumOrders(ScopeRef adventure,RoleTable role,string id)
    {
        try
        {
            if(!ReferenceEquals(role,RoleTable.Instance)||role?.SpecialVarMap==null||!system.HasLocalPlayer||role.Id!=system.LocalPlayer.Id)return;
            var save=IsFieldAuthority?GameSaveManager.GetNowSave():null;
            if(save!=null)RestoreMaximumArchive(save);
            var all=save!=null?ReadMaximumOrders(save,role.Id).Where(x=>maximumDisk.Contains(x.Action)&&!save.GameVars.ContainsKey(MaximumDone+x.Action)):
                maximumOrders.Where(x=>x.Key.Scope.Equals(adventure)).Select(x=>x.Value);
            var order=all.Where(x=>x.Adventure==id&&x.Player==role.Id).OrderBy(x=>x.Sequence).FirstOrDefault();
            if(order==null)return;
            StatusManager? body=null;
            if(cards.Current is ScopeRef fight)
            {
                if(!fieldSlots.TryGetValue(fight,out var slot)||slot.Nonce!=order.Seat||FightManager.Instance is not FightManager original||original.IsFake||
                    original.fightType!=FightType.Win&&original.fightType!=FightType.Escape&&original.fightType!=FightType.None||!original.statuses.TryGetValue(role.Id,out body)||
                    !ReferenceEquals(body,FightPlayer.Instance?.Status))return;
            }
            if(body==null&&FightManager.Instance is FightManager intervening&&intervening.fightType!=FightType.None&&intervening.fightType!=FightType.Win&&intervening.fightType!=FightType.Escape)return;
            var journal=PersonalJournal(id,role.Id,MaximumRecordField);
            RepairObserved(journal,role);
            string Observe()=>RecordHash(new[]{role.Id,role.maxSan.ToString(System.Globalization.CultureInfo.InvariantCulture),role.san.ToString(System.Globalization.CultureInfo.InvariantCulture)});
            if(journal.Completed.Contains(order.Action))return;
            var pending=journal.Pending.FirstOrDefault(x=>x.Action==order.Action);
            if(pending!=null)
            {
                if(pending.Phase!="Applying")return;
                string? proof=save!=null?VerifiedMaximumBefore(WalletNative.ReadAdventure(save).Data,order):
                    maximumRetryEvidence.TryGetValue((adventure,order.Action),out var verified)?verified:null;
                if(proof!=pending.Operation||pending.OriginalBody!=Observe()||Held(role,FactKey(pending.Operation))!=null||
                    (Held(role,AnchorKey(MaximumRecordField))??"")!=pending.Parent||ContentHash(Held(role,MaximumRecordField))!=pending.Before)
                {RecordReason(journal,pending,"原成长步骤的存档、本人实值或操作印章尚待核对。");return;}
                journal.Pending.Remove(pending);
                try{SavePersonal(journal);}catch{journal.Pending.Add(pending);throw;}
            }
            string? before=ReadPersonalRecord(role,id,MaximumRecordField);
            if(role.maxSan!=order.Before||body!=null&&body.MaxHp!=order.Before)
            {
                if(!maximumWait.ContainsKey(order.Action))
                {maximumWait[order.Action]=id;Diag.For(log, "original.maximum-wait")?.Write(
                    ("player", role.Id), ("operation", order.Action), ("expected", order.Before),
                    ("actual", role.maxSan));}
                return;
            }
            ChangePersonalRecord(role,id,MaximumSource,"Core",order.Action,MaximumRecordField,before,order.Value(),CareerStatusFields.Health,()=>
            {
                // Both native setters have their own healing and listeners. Persist their observed result.
                try
                {
                    if(body!=null){body.MaxHp=order.After;body.UpdateStatus(true);}
                    else role.MaxSan=order.After;
                }
                catch(Exception error)
                {
                    Diag.For(log, "original.maximum-native-callback")?.Write(("player", role.Id), ("operation", order.Action), ("reason", error.GetBaseException()));
                }
                return ReferenceEquals(role,RoleTable.Instance)&&role.maxSan==order.After&&role.san<=role.maxSan&&
                    (body==null||ReferenceEquals(body,FightPlayer.Instance?.Status)&&body.MaxHp==order.After);
            },Observe);
            maximumWait.Remove(order.Action);
        }
        catch(Exception e){Diag.For(log, "original.maximum-delivery-pending")?.Write(("player", role?.Id), ("reason", e.GetBaseException()));}
    }
}
