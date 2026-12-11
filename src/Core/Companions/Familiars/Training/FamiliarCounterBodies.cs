using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using Data.Save;
using Newtonsoft.Json;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    internal string FamiliarCounterActor(ScopeRef battle,StatusManager body)=>IntentPlayerStamp(battle,body);
}

internal sealed partial class FamiliarSelectionService
{
    private sealed class CounterDisplay
    {
        public string Order="",Owner="",Room="",Source="",Field="",Status="",Version="",Proof="";
        public long Members,Sequence;
    }
    private readonly Dictionary<(ScopeRef Scope,string Id),(StatusManager Body,object Parent)> originalCounterBodies=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),CounterOrder> waitingCounterStatus=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),CounterDisplay> displayCounters=new();
    private readonly HashSet<(ScopeRef Scope,string Id)> shownCounterStatus=new();
    private void StampLocalCounter(RoleTable role)
    {
        if(!scopes.ProfileReady||role.Id!=host.LocalPlayer.Id||!ReferenceEquals(role,RoleTable.Instance))return;
        foreach(var pair in role.SpecialVarMap.Where(p=>p.Key.StartsWith("Aura.Core.Familiar.CounterHead.1/",StringComparison.Ordinal)).ToArray())
        {
            var info=JsonConvert.DeserializeObject<CounterHead>(pair.Value);
            if(info==null||info.Owner!=role.Id||pair.Key!=CounterMarker(info.Field))continue;
            var valid=ReadCounterHead(pair.Value,info.Save,role.Id,info.Field)!;
            string? now=RawCounter(role,info.Field);if(valid.Value==now)continue;
            valid.Value=now;valid.Revision=checked(valid.Revision+1);role.SpecialVarMap[pair.Key]=valid.Encode();
        }
    }
    internal static void StampCounterUpload(RoleTable role)
    {if(current is FamiliarSelectionService s&&role!=null)s.StampLocalCounter(role);}
    internal static bool ProtectCounterUpload(RoleTable role,string? sender)
    {
        if(current is not FamiliarSelectionService s||!s.scopes.IsAuthority||!s.scopes.ProfileReady||!s.host.HasLocalPlayer||s.trainingRoot==null||!Mirror.NetworkServer.active||
            role==null||WalletNative.CurrentSave() is not SaveInfo save||!s.OpenCounterFile(save))return true;
        var orders=s.counters.Values.Where(r=>r.Player==role.Id&&r.Stage is "Authorized" or "Done").ToArray();
        if(orders.Length==0)return true;
        if(sender!=null&&sender!=role.Id)return false;
        if(ReferenceEquals(RoleTable.Instance,role)&&role.Id==s.host.LocalPlayer.Id)s.StampLocalCounter(role);
        foreach(var group in orders.GroupBy(o=>o.Field,StringComparer.Ordinal))
            s.ProtectCounterField(save,role,sender==role.Id||ReferenceEquals(role,RoleTable.Instance)&&role.Id==s.host.LocalPlayer.Id,group.Key,group);
        return true;
    }
    private void ProtectCounterField(SaveInfo save,RoleTable incoming,bool owner,string field,IEnumerable<CounterOrder> orders)
    {
        string id=WalletNative.SaveId(save),member=incoming.Id,marker=CounterMarker(field);
        var key=(id,member,field);
        confirmedCounterHeads.TryGetValue(key,out var latest);
        if(latest==null)
        {
            string? start=save.GameVars.TryGetValue(DiskHead(member,field),out var stored)?stored:null;
            latest=ReadCounterHead(start,id,member,field);
            if(latest!=null)
            {
                var disk=WalletNative.ReadAdventure(save).Data;
                var marks=disk["roleTable"]?[member]?["SpecialVarMap"];
                var physical=ReadCounterHead((string?)marks?[marker],id,member,field);
                if(physical!=null&&physical.Order==latest.Order&&physical.Proof==latest.Proof&&physical.Revision>=latest.Revision&&physical.Value==(string?)marks?[field])
                    latest=physical;
                confirmedCounterHeads[key]=latest;
            }
        }
        var next=ReadCounterHead(RawCounter(incoming,marker),id,member,field);
        bool authorized=next!=null&&next.Value==RawCounter(incoming,field)&&orders.Any(o=>o.Sequence==next.Sequence&&o.Id==next.Order&&o.Proposal()==next.Proof&&
            (next.Revision>1||next.Value==o.After.ToString(CultureInfo.InvariantCulture)));
        if(authorized&&(latest==null||next!.Sequence>latest.Sequence||latest.Order==next!.Order&&next.Revision>latest.Revision)&&owner)
        {confirmedCounterHeads[key]=next!;return;}
        if(authorized&&SameHead(latest,next))return;
        if(latest!=null){RawCounter(incoming,field,latest.Value);RawCounter(incoming,marker,latest.Encode());}
        else if(next!=null)throw new InvalidDataException("缺少与原领用匹配的本人角色凭据。");
    }
    private string CounterActor(ScopeRef scope,StatusManager body)
    {
        if(network.CurrentMembership.Connected)return controllers.FamiliarCounterActor(scope,body);
        int generation=benefits.OriginalBodyBirth(scope,body);return generation>0?FamiliarTrainingStore.Key(scope.InstanceId,body.InstanceId,generation):"";
    }
    private void OfferCounterStatus(CounterOrder r)
    {
        if(battleCards.Current is ScopeRef scope&&originalCounterBodies.ContainsKey((scope,r.Id)))waitingCounterStatus[(scope,r.Id)]=r;
    }
    private void SendCounterStatuses(ScopeRef scope)
    {
        if(!scopes.IsAuthority||!familiarFights.TryGetValue(scope,out var fight)||!CurrentBattle(fight))return;
        foreach(var item in waitingCounterStatus.Where(p=>p.Key.Scope.Equals(scope)).ToArray())
        {
            var r=item.Value;var saved=originalCounterBodies[item.Key];
            if(controllers.OriginalFamiliarEncounter(scope,fight.Save)!=r.Encounter||!fight.Original.statuses.TryGetValue(r.Player,out var body)||
                body==null||body.CurHp<=0||!ReferenceEquals(body,saved.Body)||!ReferenceEquals(body.fatherObject,saved.Parent)||!Signed(r.StatusSource))
            {
                waitingCounterStatus.Remove(item.Key);Diag.For(log, "familiar.counter-status-unavailable")?.Write(("order", r.Id), ("reason", "OriginalBodyOrStatusEnded"));continue;
            }
            string source=CounterActor(scope,body);if(source.Length==0)continue;
            var m=network.CurrentMembership;displayCounters[item.Key]=new CounterDisplay{Order=r.Id,Sequence=r.Sequence,Owner=r.Player,Room=m.RoomId,Members=m.Generation,
                Source=source,Field=r.Field,Status=r.Status,Version=r.StatusSource,Proof=r.Proposal()};
            waitingCounterStatus.Remove(item.Key);network.ProjectionsChanged();
        }
    }
    private IReadOnlyDictionary<string,string> PublishCounterDisplay(ScopeRef s,string member)=>displayCounters.Where(k=>k.Key.Scope.Equals(s)&&k.Value.Owner==member)
        .ToDictionary(k=>k.Key.Id,k=>JsonConvert.SerializeObject(k.Value),StringComparer.Ordinal);
    private void ReceiveCounterDisplay(ScopeRef s,IReadOnlyDictionary<string,string?> changes)
    {
        if(s.Kind!=ScopeKind.Battle||scopes.IsAuthority)return;
        foreach(var p in changes)
        {
            if(p.Value==null){displayCounters.Remove((s,p.Key));continue;}
            var w=JsonConvert.DeserializeObject<CounterDisplay>(p.Value);
            if(w!=null&&w.Owner==network.CurrentMembership.LocalMember&&w.Order==p.Key&&Signed(w.Order)&&Signed(w.Source)&&Signed(w.Version)&&Signed(w.Proof))
                displayCounters[(s,p.Key)]=w;
        }
    }
    private void ObserveCounterStatuses()
    {
        if(battleCards.Current is not ScopeRef b)return;
        SendCounterStatuses(b);
        if(!battleCounters.TryGetValue(b,out var rules)||FightUI.IsReset||FightManager.Instance?.IsFake!=false||
            FightPlayer.Instance?.Status is not StatusManager me||!NativeCompanions.IsRoleWriter(me)||me.CurHp<=0||!host.HasLocalPlayer||
            RoleTable.Instance is not RoleTable role||role.Id!=host.LocalPlayer.Id||me.InstanceId!=role.Id)return;
        foreach(var row in rules)
        {
            if(counterOpenings.Contains((b,row.Release)))continue;
            var open=benefits.IsOriginalPersonalOpening(b,me);if(open==null)continue;
            if(open==false){counterOpenings.Add((b,row.Release));continue;}
            var selected=new TrainingApi(this,host).GetRunEffects(b,row.Spec.Plan);if(!selected.IsSuccess)continue;
            counterOpenings.Add((b,row.Release));
            if(!selected.Value.Any(t=>t.Kind==row.Spec.EffectKind))continue;
            int amount=OriginalCount(RawCounter(role,row.Spec.RoleField));
            if(amount>0)SetCounterBuff(me,row.Spec.Status,benefits.OpeningBuffVersion(row.Spec.Status),amount,"opening/"+row.Release);
        }
        foreach(var item in displayCounters.Where(p=>p.Key.Scope.Equals(b)&&p.Value.Owner==role.Id&&!shownCounterStatus.Contains(p.Key)).OrderBy(p=>p.Value.Order,StringComparer.Ordinal).ToArray())
        {
            var w=item.Value;var m=network.CurrentMembership;
            if(m.RoomId!=w.Room||m.Generation!=w.Members){shownCounterStatus.Add(item.Key);continue;}
            string source=CounterActor(b,me);if(source.Length==0)continue;
            if(source!=w.Source){shownCounterStatus.Add(item.Key);Diag.For(log, "familiar.counter-status-unavailable")?.Write(("order", w.Order), ("reason", "OriginalBodyEnded"));continue;}
            var text=RawCounter(role,CounterMarker(w.Field));if(text==null)continue;
            var mark=JsonConvert.DeserializeObject<CounterHead>(text);
            if(mark==null||mark.Owner!=role.Id||mark.Field!=w.Field||mark.Sequence<w.Sequence||
                mark.Sequence==w.Sequence&&(mark.Order!=w.Order||mark.Proof!=w.Proof)||mark.Value!=RawCounter(role,w.Field))continue;
            shownCounterStatus.Add(item.Key);
            SetCounterBuff(me,w.Status,w.Version,OriginalCount(RawCounter(role,w.Field)),w.Order);
        }
    }
    private void SetCounterBuff(StatusManager me,string status,string version,int desired,string order)
    {
        if(!benefits.OpeningBuffMatches(me,status,version)){Diag.For(log, "familiar.counter-status-unavailable")?.Write(("order", order), ("reason", "OriginalStatusSource"));return;}
        var previous=me.GetBuff(status)?.buffConfig;int before=previous?.Level??0;
        try
        {
            if(before==desired)return;
            if(desired==0)me.RemoveBuff(status);
            else if(previous==null)me.AddBuff(status,desired);
            else previous.Level=desired;
        }
        finally{Diag.For(log, "familiar.counter-status")?.Write(
            ("order", order), ("owner", me.InstanceId), ("status", status),
            ("requested", desired), ("before", before), ("actual", (me.GetBuff(status)?.buffConfig.Level??0)));}
    }
}
