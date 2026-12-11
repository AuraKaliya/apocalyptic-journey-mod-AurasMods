using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private const string CounterPrefix="Aura.Core.Familiar.DefeatCounter.1/";
    private sealed class CounterOrder
    {
        public string Id="",Save="",Run="",Encounter="",Enemy="",Definition="",Variant="",Original="",Step="",Player="",Partner="",Choice="",Plan="",Source="",Release="",Field="",Status="";
        public string Stage="Eligibility",Site="",Prior="",Confirmation="",Snapshot="",StatusSource="";
        public string? Before;
        public long Birth,Sequence,Authorization;
        public int Amount,After;
        public SortedDictionary<string,int> Terms=new(StringComparer.Ordinal);
        internal string Identity()=>FamiliarTrainingStore.Key("defeat-counter",Save,Player,Encounter,Enemy,Definition,Variant,Birth,Choice,Plan,Release);
        // Unlike the stable physical encounter key, the audit retains the actual event and effect step.
        internal string Proposal()=>FamiliarTrainingStore.Key(Id,Original,Step,Player,Field,Site,new[]{Before},Prior,After,Authorization);
        internal string Address=>AdventureModeService.AwardAddress(CounterPrefix,Player,Sequence,Id);
        internal CounterOrder Copy()=>JsonConvert.DeserializeObject<CounterOrder>(JsonConvert.SerializeObject(this))!;
    }
    private sealed class CounterHead
    {
        public string Save="",Owner="",Field="",Order="",Proof="";
        public string? Value;
        public long Sequence,Revision;
        internal string Encode()=>JsonConvert.SerializeObject(this);
    }
    private sealed class CounterAttempt
    {
        public string Save="",Id="",Owner="",Site="",Proof="";
        public string? Before;
        public int After;
    }
    private readonly Dictionary<string,CounterOrder> counters=new(StringComparer.Ordinal),uncopiedCounters=new(StringComparer.Ordinal);
    private readonly Dictionary<string,long> badCounters=new(StringComparer.Ordinal);
    private readonly HashSet<string> invalidCounterIds=new(StringComparer.Ordinal);
    private SaveInfo? counterFile;private string counterSave="";
    private bool InsideCounter;
    private string lastCounterError="";
    private static int OriginalCount(string? raw)=>int.TryParse(raw,NumberStyles.Integer,CultureInfo.InvariantCulture,out int n)?Math.Max(0,n):0;
    private static string CounterMarker(string field)=>"Aura.Core.Familiar.CounterHead.1/"+AtomicFileStore.Key(field);
    private static string DiskHead(string member,string field)=>CounterMarker(field)+"/"+AtomicFileStore.Key(member);
    private static string? RawCounter(RoleTable role,string field)=>role.SpecialVarMap.TryGetValue(field,out var value)?value:null;
    private static void RawCounter(RoleTable role,string field,string? value)
    {if(value==null)role.SpecialVarMap.Remove(field);else role.SpecialVarMap[field]=value;}
    private static CounterHead? ReadCounterHead(string? text,string save,string member,string field)
    {
        if(text==null)return null;
        var h=JsonConvert.DeserializeObject<CounterHead>(text)??throw new InvalidDataException("计数角色章缺失。");
        if(h.Save!=save||h.Owner!=member||h.Field!=field||!Signed(h.Order)||!Signed(h.Proof)||h.Sequence<=0||h.Revision<=0)
            throw new InvalidDataException("计数角色章的存档或所有者不符。");
        return h;
    }
    private static bool SameHead(CounterHead? a,CounterHead? b)=>a?.Encode()==b?.Encode();
    private static string CounterHeadId(CounterHead? value)=>value==null?"":FamiliarTrainingStore.Key(value);
    private static void VerifyOrder(CounterOrder o,string save,string address)
    {
        if(o.Save!=save||o.Address!=address||o.Id!=o.Identity()||!Signed(o.Encounter)||!Signed(o.Choice)||!Signed(o.Source)||!Signed(o.Release)||
            !Key(o.Player)||!Key(o.Status)||!Key(o.Field)||!Key(o.Original)||!Key(o.Step)||o.Birth<1||o.Sequence<1||o.Terms==null||
            o.Terms.Any(t=>!Key(t.Key)||t.Value<=0)||o.Stage is not ("Eligibility" or "Ready" or "Authorized" or "Done" or "Unselected")||
            o.Stage is "Authorized" or "Done"&&(!Signed(o.Site)||o.Authorization<1||o.Amount<=0||o.After!=(int)Math.Min(int.MaxValue,(long)OriginalCount(o.Before)+o.Amount)))
            throw new InvalidDataException("击退计数的原存档凭据损坏。");
    }
    private bool OpenCounterFile(SaveInfo save)
    {
        string id=WalletNative.SaveId(save);if(ReferenceEquals(counterFile,save)&&id==counterSave)return true;
        counters.Clear();badCounters.Clear();invalidCounterIds.Clear();confirmedCounterHeads.Clear();
        foreach(var pair in save.GameVars.Where(p=>p.Key.StartsWith(CounterPrefix,StringComparison.Ordinal)))
            try
            {
                var row=JsonConvert.DeserializeObject<CounterOrder>(pair.Value)??throw new InvalidDataException("原单为空。");
                VerifyOrder(row,id,pair.Key);counters.Add(row.Id,row);
            }
            catch(Exception ex){AdventureModeService.BlockDamagedOrder(pair.Key,CounterPrefix,badCounters,invalidCounterIds);CounterIssue(pair.Key+" "+ex.GetBaseException().Message);}
        RecoverCounterOrigins(save);counterFile=save;counterSave=id;return true;
    }
    private void CaptureCounter(SaveInfo save,CounterOrder row)
    {
        OpenCounterFile(save);
        if(invalidCounterIds.Contains(row.Id)||counters.ContainsKey(row.Id)||uncopiedCounters.ContainsKey(row.Id))return;
        uncopiedCounters[row.Id]=row;
        try{SaveCapturedCounter(save,row);}
        catch(Exception e){CounterIssue(row.Id+" "+e.GetBaseException().Message);}
    }
    private void SaveCapturedCounter(SaveInfo save,CounterOrder row)
    {
        if(row.Save!=WalletNative.SaveId(save))return;
        if(!counters.ContainsKey(row.Id))
        {
            ArchiveCounter(row,false);
            row.Sequence=checked(counters.Values.Where(o=>o.Player==row.Player).Select(o=>o.Sequence).DefaultIfEmpty().Max()+1);
            SaveCounter(save,row);
        }
        uncopiedCounters.Remove(row.Id);
    }
    private void SaveCounter(SaveInfo save,CounterOrder row,RoleTable? terminal=null)
    {
        VerifyOrder(row,WalletNative.SaveId(save),row.Address);
        string json=JsonConvert.SerializeObject(row);var vars=save.GameVars;
        string head=DiskHead(row.Player,row.Field);vars.TryGetValue(row.Address,out var previous);vars.TryGetValue(head,out var prior);
        vars[row.Address]=json;
        if(terminal!=null)vars[head]=terminal.SpecialVarMap[CounterMarker(row.Field)];
        try
        {
            NativeAdventureSave.Write(save);
            var disk=WalletNative.ReadAdventure(save).Data;
            if((string?)disk["GameVars"]?[row.Address]!=json||terminal!=null&&
                ((string?)disk["GameVars"]?[head]!=vars[head]||(string?)disk["roleTable"]?[row.Player]?["SpecialVarMap"]?[CounterMarker(row.Field)]!=vars[head]||
                 (string?)disk["roleTable"]?[row.Player]?["SpecialVarMap"]?[row.Field]!=RawCounter(terminal,row.Field)))
                throw new IOException("原冒险与本人的实际计数尚未共同落盘。");
        }
        catch
        {
            if(previous==null)vars.Remove(row.Address);else vars[row.Address]=previous;
            if(terminal!=null){if(prior==null)vars.Remove(head);else vars[head]=prior;}
            throw;
        }
        counters[row.Id]=row;network.ProjectionsChanged();
    }
    private void CheckEligibility(SaveInfo save,CounterOrder r)
    {
        var disk=WalletNative.ReadAdventure(save).Data;
        var seat=controllers.OriginalCounterSeat(save,disk,r.Encounter,r.Player,r.Choice);
        if(!seat.HasValue)return;
        if(!seat.Value){var closed=r.Copy();closed.Stage="Unselected";SaveCounter(save,closed);return;}
        var entry=new TrainingLoadout{Player=r.Player,Choice=r.Choice,Catalog=r.Plan};
        if(!save.GameVars.TryGetValue(entry.Field,out var raw)||(string?)disk["GameVars"]?[entry.Field]!=raw)return;
        var selection=JsonConvert.DeserializeObject<TrainingLoadout>(raw);
        if(selection?.Player!=r.Player||selection.Profile!=r.Player||selection.Choice!=r.Choice||selection.Catalog!=r.Plan||selection.Signature!=r.Source||
            selection.Run!=r.Run||selection.Partner!=r.Partner)throw new InvalidDataException("计数许可与原出发单不同。");
        var next=r.Copy();long amount=selection.Growth.Concat(new[]{selection.Final}).Distinct(StringComparer.Ordinal).Sum(id=>(long)(r.Terms.TryGetValue(id,out var n)?n:0));
        next.Amount=(int)Math.Min(int.MaxValue,amount);next.Stage=next.Amount==0?"Unselected":"Ready";SaveCounter(save,next);
    }
    private CounterOrder? NextCounter(string member)=>counters.Values.Where(r=>r.Player==member&&r.Stage is not ("Done" or "Unselected")&&!invalidCounterIds.Contains(r.Id)&&
        (!badCounters.TryGetValue(AdventureModeService.AwardOwnerKey(member),out long barrier)||r.Sequence<barrier)).OrderBy(r=>r.Sequence).FirstOrDefault();
    private void CounterIssue(string reason)
    {if(lastCounterError!=reason){lastCounterError=reason;Diag.For(log, "familiar.counter-pending")?.Write(("reason", reason));}}
    private CounterAttempt Attempt(CounterOrder row,bool claim)
    {
        if(trainingRoot==null||!host.HasLocalPlayer||row.Player!=host.LocalPlayer.Id)throw new InvalidOperationException("原玩家私人文件未就绪。");
        string path=CounterAttemptPath(row);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var guard=new FileStream(path+".lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        CounterAttempt a;
        try{a=ReadCounterAttempt(path);}
        catch(FileNotFoundException) when(row.Site.Length==0&&claim)
        {
            a=new CounterAttempt{Save=row.Save,Owner=row.Player,Id=row.Id,Site=AtomicFileStore.Key(Guid.NewGuid().ToString("N"))};WriteCounterAttempt(path,a);
        }
        if(a.Save!=row.Save||a.Owner!=row.Player||a.Id!=row.Id||!Signed(a.Site)||row.Site!=""&&a.Site!=row.Site)
            throw new InvalidDataException("计数原单已绑定其他存档或本人凭据。");
        return a;
    }
    private string CounterAttemptPath(CounterOrder r)=>AtomicFileStore.Resolve(trainingRoot!,"Familiars/Counters/"+r.Id.Substring(0,28)+".json");
    private static CounterAttempt ReadCounterAttempt(string path)
    {
        var data=JObject.Parse(AtomicFileStore.ReadUtf8(File.ReadAllBytes(path)));
        if((int?)data["schema"]!=1||data["attempt"] is not JObject body||FamiliarTrainingStore.Key(body)!=(string?)data["digest"])
            throw new InvalidDataException("私人计数回执损坏。");
        return body.ToObject<CounterAttempt>()!;
    }
    private static void WriteCounterAttempt(string path,CounterAttempt attempt)
    {
        var data=JObject.FromObject(attempt);var envelope=new JObject{["schema"]=1,["attempt"]=data,["digest"]=FamiliarTrainingStore.Key(data)};
        AtomicFileStore.Write(path,AtomicFileStore.Utf8(envelope.ToString(Formatting.None)));
    }
    private void MarkCounterAttempt(CounterOrder r,CounterAttempt evidence)
    {
        string path=CounterAttemptPath(r);
        using var guard=new FileStream(path+".lock",FileMode.Open,FileAccess.Write,FileShare.None);
        var disk=ReadCounterAttempt(path);
        if(disk.Save!=r.Save||disk.Owner!=r.Player||disk.Id!=r.Id||disk.Site!=r.Site||disk.Proof.Length>0&&disk.Proof!=r.Proposal())
            throw new InvalidDataException("本人已进入另一代计数许可。");
        evidence.Proof=r.Proposal();evidence.Before=r.Before;evidence.After=r.After;WriteCounterAttempt(path,evidence);
    }
}
