#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Companions;
using Aura.Core.Networking.Commands;
using Aura.Core.Registration;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Networking.Tests;

public static partial class NetworkActionContractChecks
{
    private const BindingFlags PrivateInstance=BindingFlags.Instance|BindingFlags.NonPublic;

    private static void CheckSnapshots(string root)
    {
        long clock=0;
        var host=new Peer(root,"host",true,8,projectionClock:()=>clock);
        var red=new Peer(root,"red",false,73,projectionClock:()=>clock);
        var guest=new Link(host,red);
        var loopback=new Link(host,host);
        ScopeRef Adventure(Peer p)=>p.Scopes.Open(ScopeKind.Adventure,p.Lobby,OwnerRef.System,"run");
        ScopeRef Battle(Peer p)=>p.Scopes.Open(ScopeKind.Battle,Adventure(p),OwnerRef.System,"battle");
        var hostBattle=Battle(host);var redBattle=Battle(red);
        host.Service.SetServer(true);host.Service.SetMembers("host",new[]{"host","red"});
        loopback.Connect();guest.Connect();red.Service.Hello();
        try
        {
            // Exercise the private production DTO, including the explicit transport opt-in.
            var type=typeof(CompanionProjectionService).GetNestedType("EffectRequest",BindingFlags.NonPublic)!;
            typeof(NetworkActionContractChecks).GetMethod(nameof(CheckPaidProjection),BindingFlags.NonPublic|BindingFlags.Static)!
                .MakeGenericMethod(type).Invoke(null,new object[]{host,hostBattle,loopback,red,redBattle,guest,
                    (Action<int>)(seconds=>clock+=seconds*System.Diagnostics.Stopwatch.Frequency)});
            CheckCardReceipts(root,host,red,Adventure(red),guest,seconds=>clock+=seconds*System.Diagnostics.Stopwatch.Frequency);
        }
        finally
        {
            red.Module.Close();host.Module.Close();red.Service.Close();host.Service.Close();
        }
    }

    private static void CheckPaidProjection<T>(Peer host,ScopeRef hostBattle,Link loopback,Peer red,ScopeRef redBattle,Link guest,Action<int> advance)
    {
        T Effect(int count,int extra=0)
        {
            var cards=Enumerable.Range(0,count).Select(i=>{
                string id=Guid.NewGuid().ToString("D");
                string stamp=new string('a',64)+"/"+id;
                var vars=new Dictionary<string,string>{{"Aura.Expedition.OwnedCard",stamp},{"Tag","深渊 裂痕"},
                    {"Aura.Expedition.CrackOwner",stamp},{"Aura.Expedition.CrackPlay",Guid.NewGuid().ToString("N")},
                    {"Aura.Expedition.CrackCount","1"},{"Aura.Expedition.CrackRevision","1"}};
                return new {Id=id,Definition="card_1",Zone=new[]{CardZone.Hand,CardZone.DrawPile,CardZone.Discard}[i%3],
                    Position=i/3,Tags=new[]{"深渊","裂痕"},Once=new[]{"裂痕"},Attachment="enchant_1",FixedCost=0,Values=vars};
            }).ToArray();
            var state=new {Cards=cards,Health=12,MaxHealth=15,HandLimit=24,
                Blessings=new[]{new {Definition="blessing_1",Values=new {Title="祝福"}}},Relics=new[]{new {Definition="relic_1"}},
                Buffs=new[]{new {Id="buff_1",Name="力量",Positive=true,Level=3,UpperBound=5,Variables=new {Value="状态"}}},
                Text=Enumerable.Range(0,extra).ToDictionary(i=>"v"+i,_=>new string('x',16000))};
            return JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(new {Card="projection",Play="paid",Step=1,
                Role=new {Career="career_1",Physical=new string('e',64),State=state}}))!;
        }
        var translated=new CoreError(CoreErrorCode.SourceUnavailable,"awaiting original owner",
            CompanionProjectionService.SummonerTableField,null,null);
        var recovered=NetworkCommandWire.ReadError(NetworkCommandWire.Error(translated));
        Check(CompanionProjectionService.WaitingForRole(recovered)&&
            !CompanionProjectionService.WaitingForRole(new CoreError(CoreErrorCode.SourceUnavailable,"正在等待原召唤者的主机角色表。"))&&
            !CompanionProjectionService.WaitingForRole(new CoreError(CoreErrorCode.Conflict,"conflict",translated.FieldPath,null,null)),
            "Only the structured missing original role fault permits a new projection admission");
        var sample=Effect(64);var shortSample=Effect(15);
        string frozen=JsonConvert.SerializeObject(sample);
        Check(Encoding.UTF8.GetByteCount(frozen)>NetworkCommandWire.MaximumBytes,"Physical card history must exceed a single action frame");
        var spec=new NetworkActionSpec("CompanionCard",1,ScopeKind.Battle,NetworkInitiator.RoomMember,"paid.v1","spawn.v1");
        var actors=new List<string>();
        int validations=0;
        Value(host.Api.RegisterNetworkAction<T>(spec,c=>{
            validations++;
            return c.IntentId is "short" or "held-short" or "held-grant" or "known-grant" or "new-grant"||
                JsonConvert.SerializeObject(c.Payload)==frozen
                ?Ok():Result<Unit>.Failure(CoreErrorCode.InvalidInput,"The frozen identity, zones or state changed.");
            },
            (write,c)=>{
                var staged=host.Operations.StageMemory(host.Module,write,"spawn/"+c.IntentId,Ok,()=>actors.Add(c.Player.Id));
                return staged.IsSuccess?Result<string>.Success("true"):Result<string>.Failure(staged.Error);
            }));
        Value(red.Api.RegisterNetworkAction<T>(spec,_=>Ok(),(_,_)=>Result<string>.Success("false")));
        NetworkActionRequest<T> Request(ScopeRef scope,string intent,T value)=>new("AtlasA/CompanionCard",1,scope,intent,value);
        guest.HoldCommand=true;
        var single=Request(redBattle,"short",shortSample);
        var small=Value(red.Api.SubmitNetworkAction(single));
        string lost=guest.Commands.Single();
        Check((string?)JObject.Parse(lost)["type"]=="command"&&Value(red.Api.RefreshNetworkResult(small)).Status==OperationStatus.Accepted,
            "A lost single-frame paid snapshot cannot be admitted by a query");
        red.Service.RetryUpload(red.Module,small);
        Check(ReferenceEquals(Value(red.Api.SubmitNetworkAction(single)),small)&&guest.Commands.Count==1,
            "Single-frame payment honors its initial retry window");
        guest.HoldCommand=false;advance(1);red.Service.RetryUpload(red.Module,small);
        red.Service.RetryUpload(red.Module,small);
        Check(Value(red.Api.GetNetworkResult(small)).Status==OperationStatus.Committed&&guest.Commands.SequenceEqual(new[]{lost,lost})&&actors.Count==1,
            "One lost short payment retransmits the exact original frame and stops when committed");
        guest.Commands.Clear();guest.HoldCommand=true;
        var original=Request(redBattle,"red-paid",sample);
        var ticket=Value(red.Api.SubmitNetworkAction(original));
        var frames=guest.Commands.ToArray();
        Check(frames.Length>=3&&frames.All(f=>Encoding.UTF8.GetByteCount(f)<=NetworkCommandWire.MaximumBytes&&
            (string?)NetworkCommandWire.Parse(f)["type"]=="command-part"),"Large paid snapshot stays inside each reliable frame");
        foreach(string frame in frames.Skip(1).Reverse()){guest.Deliver(frame);guest.Deliver(frame);}
        loopback.Deliver(frames[0]);
        Check(Value(red.Api.RefreshNetworkResult(ticket)).Status==OperationStatus.Accepted&&actors.Count==1,
            "A foreign connection, duplicates and a query cannot complete missing bytes");
        var local=Value(host.Api.SubmitNetworkAction(Request(hostBattle,"host-paid",sample)));
        var localReceipt=Value(host.Api.GetNetworkResult(local));
        Check(localReceipt.Status==OperationStatus.Committed&&actors.SequenceEqual(new[]{"red","host"})&&loopback.Commands.Count>1,
            "The local host uses the same multipart command and admission path");
        guest.DropReceipt=true;
        guest.Deliver(frames[0]);
        Check(actors.Count==3&&Value(red.Api.GetNetworkResult(ticket)).Status==OperationStatus.Accepted,"Lost response leaves the original ticket open");
        guest.DropReceipt=false;guest.HoldCommand=false;
        red.Service.RetryUpload(red.Module,ticket);
        var receipt=Value(red.Api.GetNetworkResult(ticket));
        Check(receipt.Status==OperationStatus.Committed&&receipt.AdmissionSequence>localReceipt.AdmissionSequence&&
            ReferenceEquals(Value(red.Api.SubmitNetworkAction(original)),ticket)&&actors.SequenceEqual(new[]{"red","host","red"}),
            "Out-of-order parts admit the authenticated owner once, in complete-command order, even after a full retry");
        Error(red.Api.SubmitNetworkAction(Request(redBattle,"red-paid",Effect(64))),CoreErrorCode.Conflict,"Different sample cannot reuse an intent");

        guest.Commands.Clear();guest.HoldCommand=true;
        var damaged=Value(red.Api.SubmitNetworkAction(Request(redBattle,"damaged",sample)));
        var parts=guest.Commands.ToArray();
        var corrupt=JObject.Parse(parts[0]);string data=(string)corrupt["data"]!;
        corrupt["data"]=(data[0]=='A'?"B":"A")+data.Substring(1);
        guest.Deliver(NetworkCommandWire.Encode(corrupt));
        foreach(string frame in parts.Skip(1))guest.Deliver(frame);
        Check(actors.Count==3&&Value(red.Api.RefreshNetworkResult(damaged)).Status==OperationStatus.Accepted,
            "Digest mismatch cannot reach the business validator or produce a receipt");
        guest.Deliver(parts[0]);guest.HoldCommand=false;
        red.Service.RetryUpload(red.Module,damaged);
        Check(actors.Count==4&&Value(red.Api.GetNetworkResult(damaged)).Status==OperationStatus.Committed,
            "Retry completes a missing part from the original frozen bytes");
        Error(red.Api.SubmitNetworkAction(Request(redBattle,"oversize",Effect(64,135))),CoreErrorCode.InvalidInput,"Snapshot has a finite transfer budget");
        Value(red.Api.RegisterNetworkAction<string>(Spec("Plain"),_=>Ok(),(_,_)=>Result<string>.Success("true")));
        Error(red.Api.SubmitNetworkAction(new NetworkActionRequest<string>("AtlasA/Plain",1,red.Lobby,"plain",frozen)),
            CoreErrorCode.InvalidInput,"Arbitrary module commands keep the original frame bound");
        guest.Commands.Clear();guest.HoldCommand=true;
        // The first send can fail before, between or at the last part. Submitting
        // again and explicitly retrying must consume the same backoff window.
        foreach(int faultAt in new[]{1,2,frames.Length})
        {
            guest.Commands.Clear();guest.ThrowAtPart=faultAt;
            var retry=Request(redBattle,"fault-"+faultAt,sample);
            Error(red.Api.SubmitNetworkAction(retry),CoreErrorCode.SourceUnavailable,"A transport error keeps the frozen request");
            var pending=Value(red.Api.SubmitNetworkAction(retry));
            int sent=guest.Commands.Count;
            Check(sent==faultAt+frames.Length,"Resubmitting after a send fault reuses the complete original upload");
            red.Service.RetryUpload(red.Module,pending);
            Check(ReferenceEquals(pending,Value(red.Api.SubmitNetworkAction(retry)))&&guest.Commands.Count==sent,
                "Both same-ticket paths share the same retry window");
            advance(1);
            Value(red.Api.SubmitNetworkAction(retry));
            Check(guest.Commands.Count==sent,"A resubmission cannot shorten the two second delay");
            advance(1);
            red.Service.RetryUpload(red.Module,pending);
            Check(guest.Commands.Count==sent+frames.Length&&guest.Commands.Skip(sent).SequenceEqual(guest.Commands.Skip(faultAt).Take(frames.Length)),
                "At the retry deadline all parts are byte-identical");
            advance(30);red.Service.FrameTick();
            Value(red.Api.SubmitNetworkAction(retry));red.Service.RetryUpload(red.Module,pending);
            Check(guest.Commands.Count==sent+frames.Length,"An expired ticket keeps its result entry but never resends bytes");
        }
        guest.Commands.Clear();
        var holds=Enumerable.Range(0,4).Select(i=>Request(redBattle,"held-"+i,sample)).ToArray();
        var pendingTickets=holds.Select(r=>Value(red.Api.SubmitNetworkAction(r))).ToArray();
        Error(red.Api.SubmitNetworkAction(Request(redBattle,"capacity",sample)),CoreErrorCode.SourceUnavailable,
            "Only active uploads count toward the four in-flight slots");
        // A grant has no State, so the delivery fence must be independent of fragmentation.
        var grant=JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(new {Card="grant",Play="paid",Step=1,
            Role=new {Career="career_1",Physical=new string('e',64)}}))!;
        guest.HoldCommand=false;guest.DropReceipt=true;
        var known=Value(red.Api.SubmitNetworkAction(Request(redBattle,"known-grant",grant)));
        guest.HoldCommand=true;guest.DropReceipt=false;
        Check(actors.Count==5&&Value(red.Api.GetNetworkResult(known)).Status==OperationStatus.Accepted,
            "The previous generation committed a grant before its response was lost");
        var shortHold=Request(redBattle,"held-short",shortSample);
        var shortTicket=Value(red.Api.SubmitNetworkAction(shortHold));
        string oldShort=guest.Commands.Last();
        var heldGrant=Value(red.Api.SubmitNetworkAction(Request(redBattle,"held-grant",grant)));
        string oldGrant=guest.Commands.Last();
        long generation=host.Service.CurrentMembership.Generation;
        Check(new[]{oldShort,oldGrant}.All(frame=>(long?)JObject.Parse(frame)["generation"]==generation&&
            (string?)JObject.Parse(frame)["type"]=="command"),"Both single-frame role payloads carry the frozen membership generation");
        int priorCount=guest.Commands.Count;
        int priorValidations=validations;
        host.Service.SetMembers("host",new[]{"host","red"});
        red.Service.Hello();
        guest.Deliver(oldShort);guest.Deliver(oldGrant);
        Check(host.Service.CurrentMembership.Generation!=generation&&validations==priorValidations&&actors.Count==5&&
            Value(red.Api.RefreshNetworkResult(shortTicket)).Status==OperationStatus.Accepted&&
            Value(red.Api.RefreshNetworkResult(heldGrant)).Status==OperationStatus.Accepted,
            "A delayed old single-frame payment never reaches validation or creates a decision after same-name replacement");
        var prior=Value(red.Api.RefreshNetworkResult(known));
        Check(prior.Status==OperationStatus.Committed&&validations==priorValidations,
            "A historical grant remains queryable without new validation");
        advance(2);red.Service.RetryUpload(red.Module,shortTicket);
        Value(red.Api.SubmitNetworkAction(shortHold));
        foreach(var pending in pendingTickets)red.Service.RetryUpload(red.Module,pending);
        foreach(var retry in holds)Value(red.Api.SubmitNetworkAction(retry));
        Check(guest.Commands.Count==priorCount,"Membership replacement with unchanged names retires all original bytes");
        guest.HoldCommand=false;
        var next=Value(red.Api.SubmitNetworkAction(Request(redBattle,"new-grant",grant)));
        var after=Value(red.Api.GetNetworkResult(next));
        Check(after.Status==OperationStatus.Committed&&after.AdmissionSequence==prior.AdmissionSequence+1&&actors.Count==6,
            "Only the new generation consumes the next admission number");
        guest.HoldCommand=true;
        guest.Commands.Clear();
        var old=Value(red.Api.SubmitNetworkAction(Request(redBattle,"previous",sample)));
        var stale=guest.Commands.ToArray();
        guest.Deliver(stale[0]);host.Scopes.Close(hostBattle);red.Service.Hello();
        foreach(string frame in stale)guest.Deliver(frame);
        Check(actors.Count==6&&Value(red.Api.GetNetworkResult(old)).Status==OperationStatus.Cancelled,"Closing a battle discards incomplete transfers");
        red.Scopes.Close(redBattle);guest.HoldCommand=false;
    }

    private static void CheckCardReceipts(string root,Peer host,Peer red,ScopeRef adventure,Link guest,Action<int> advance)
    {
        const string channel="Adventure.Mode",save="save",mode="AuraMode.AtlasA.Expedition";
        var identity=NativeModes.SaveIdentityResult.FromMode(mode);
        NativeModes Native(Peer peer)
        {
            var registry=new RegistrationRegistry(peer.Scopes.Contains);
            var world=new AdventureModeService(peer.Scopes,registry,peer.Operations,peer.Module,root,Console.WriteLine);
            world.SaveIdentity=()=>save;
            typeof(AdventureModeService).GetField("transport",PrivateInstance)!.SetValue(world,peer.Service);
            if(peer==red)typeof(AdventureModeService).GetMethod("BindRemote",PrivateInstance)!.Invoke(world,new object[]{adventure,identity,save});
            return new NativeModes(world,null!);
        }
        var source=Native(host);var client=Native(red);
        FieldInfo Field(string name)=>typeof(NativeModes).GetField(name,PrivateInstance)!;
        var book=(IDictionary)Field("confirmedCards").GetValue(source)!;
        var receiptType=typeof(NativeModes).GetNestedType("CardReceipt",BindingFlags.NonPublic)!;
        object Proof(int count)
        {
            var cards=Enumerable.Range(0,count).Select(_=>new {Id=Guid.NewGuid().ToString("D"),Definition="card_1",
                Kind="Observed",Move=Guid.NewGuid().ToString("N"),Life=1,Absent=true}).OrderBy(c=>c.Id,StringComparer.Ordinal).ToArray();
            var proof=JsonConvert.DeserializeObject(JsonConvert.SerializeObject(new {Owner="red",Save=save,Mode=mode,
                Room=source.World.ExpeditionMembership,Cards=cards}),receiptType)!;
            var marks=receiptType.GetField("Cards")!.GetValue(proof)!;
            receiptType.GetField("Token")!.SetValue(proof,OpeningOrder.Hash(new object[]{"red",save,mode,marks}));
            return proof;
        }
        object? Received()=>Field("receivedCardReceipt").GetValue(client);
        string? floor=null;
        IReadOnlyDictionary<string,string> Rows(ScopeRef scope,string member)
        {
            var rows=new Dictionary<string,string>();
            if(scope.Kind==ScopeKind.Adventure)
            {
                if(floor!=null)
                {
                    rows["mode"]=JsonConvert.SerializeObject(new {id=mode,save});
                    rows["expedition"]=floor;
                }
                source.ProjectCardReceipt(member,rows);
            }
            return rows;
        }
        int applied=0;
        int replacements=0;
        void Apply(ScopeRef scope,IReadOnlyDictionary<string,string?> rows){client.ReceiveCardReceipt(scope,rows);applied++;}
        void Replace(ScopeRef scope,IReadOnlyDictionary<string,string?> rows)
        {
            replacements++;
            var full=AdventureModeService.CompleteModeSnapshot(scope,"red",rows);
            if(full["expedition"]!=floor)throw new InvalidOperationException("Stale expedition revision in replacement");
            client.World.ReplaceNetwork(scope,rows);
            Apply(scope,full);
            red.Service.FrameTick(); // No synchronous retry through a replacement callback.
        }
        using var publish=host.Service.RegisterMemberProjection(channel,Rows,(_,_)=>{},replace:(_,_)=>{});
        using var receive=red.Service.RegisterMemberProjection(channel,(_,_)=>new Dictionary<string,string>(),Apply,replace:Replace);
        book["red"]=Proof(1);
        host.Service.ProjectionChanged(channel);
        var previous=Received();
        Check(previous!=null&&applied==1&&Rows(adventure,"other").Count==0&&Rows(adventure,"red").Count==1,
            "Short card receipt is still inline and visible only to its owner");
        var longReceipt=Proof(80);
        book["red"]=longReceipt;
        var fields=Rows(adventure,"red");
        Check(Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(longReceipt))>16384&&fields.Count>=3&&
            fields.Values.All(v=>Encoding.UTF8.GetByteCount(v)<=16384),"Eighty removed cards retain every movement in bounded fields");
        var broken=fields.ToDictionary(p=>p.Key,p=>(string?)p.Value);
        var first=broken.Keys.First(k=>k!=ExpeditionProjection.Cards);
        broken.Remove(first);
        client.ReceiveCardReceipt(adventure,broken);
        Check(ReferenceEquals(previous,Received()),"Missing part cannot replace a prior confirmed receipt");
        broken[first]="A"+fields[first].Substring(1);
        client.ReceiveCardReceipt(adventure,broken);
        Check(ReferenceEquals(previous,Received()),"Corrupt part cannot replace a prior confirmed receipt");

        floor="1";
        guest.HoldProjection=true;host.Service.ProjectionChanged(channel);
        var initial=guest.Projections.ToArray();guest.Projections.Clear();
        foreach(var frame in initial.Where(f=>(string?)JObject.Parse(f)["key"]!=first))red.Service.ReceiveFromHost(frame);
        red.Service.Hello();red.Service.FrameTick();
        Check(initial.Length==fields.Count+2&&applied==1&&guest.Refreshes==0&&guest.Projections.Count==0&&
            Field("remoteFloor").GetValue(client)==null&&!(bool)Field("affixDirty").GetValue(client)!,
            "Missing receipt part blocks the initial mode and floor while local cards remain clean");
        advance(1);red.Service.FrameTick();red.Service.FrameTick();
        var interrupted=guest.Projections.ToArray();guest.Projections.Clear();
        Check(interrupted.Length==initial.Length&&guest.Refreshes==1,"Idle client automatically requests an incomplete initial batch once");
        foreach(var frame in interrupted.Skip(1))red.Service.ReceiveFromHost(frame);
        floor="2";host.Service.ProjectionChanged(channel);
        red.Service.ReceiveFromHost(guest.Projections.Single());guest.Projections.Clear();
        advance(1);red.Service.FrameTick();
        Check(applied==1&&guest.Refreshes==1,"A higher complete delta cannot clear a gap or bypass refresh backoff");
        advance(1);red.Service.FrameTick();
        var recovered=guest.Projections.ToArray();guest.Projections.Clear();
        foreach(var frame in recovered.Reverse()){red.Service.ReceiveFromHost(frame);red.Service.ReceiveFromHost(frame);}
        foreach(var frame in initial)red.Service.ReceiveFromHost(frame);
        advance(10);red.Service.FrameTick();
        Check(recovered.Length==initial.Length&&applied==2&&replacements==1&&guest.Refreshes==2&&
            JsonConvert.SerializeObject(Received())==JsonConvert.SerializeObject(longReceipt),
            "The complete replacement applies once, rejects late batches and ends automatic refreshes");

        var spec=new ModeSpec("Expedition","Expedition","Normal",Array.Empty<ModeSectionSpec>());
        var plan=Activator.CreateInstance(typeof(ModePlan),PrivateInstance,null,new object[]{mode,"AtlasA",spec,new Revision(1),false},null);
        Field("installedPlan").SetValue(client,plan);
        var role=(RoleTable)FormatterServices.GetUninitializedObject(typeof(RoleTable));
        role.Id="red";role.cardList=new ObservableCollection<DataConfig>();role.UnCardList=new ObservableCollection<DataConfig>();
        role.SpecialVarMap=new Dictionary<string,string>();
        Field("affixDirty").SetValue(client,true);
        typeof(NativeModes).GetMethod("ApplyCardProjection",PrivateInstance)!.Invoke(client,
            new object[]{role,new ExpeditionCardRules("A","B","C",1)});
        Check(role.SpecialVarMap.Count==80&&!(bool)Field("affixDirty").GetValue(client)!,
            "Readback of all physical movement revisions clears the dirty flag and stops role resubmission");

        var retry=new CardReceiptRetry();
        var now=TimeSpan.Zero;
        Check(retry.Due("room","old",now,out bool firstRetry)&&!firstRetry&&
            !retry.Due("room","old",now.Add(TimeSpan.FromMilliseconds(500)),out _)&&retry.Due("room","old",now.Add(TimeSpan.FromSeconds(1)),out bool refresh)&&refresh&&
            !retry.Due("room","old",now.Add(TimeSpan.FromSeconds(2)),out _)&&retry.Due("room","new",now.Add(TimeSpan.FromSeconds(2)),out bool changed)&&!changed&&
            retry.Due("new-room","new",now.Add(TimeSpan.FromSeconds(2)),out bool rejoined)&&!rejoined,
            "Repeated uploads back off, while new physical revisions and room memberships start immediately");
        book.Remove("red");host.Service.ProjectionChanged(channel);
        foreach(string frame in guest.Projections.Skip(1))red.Service.ReceiveFromHost(frame);
        guest.Projections.Clear();guest.HoldProjection=false;
        advance(1);red.Service.FrameTick();red.Service.FrameTick();
        Check(Received()==null&&guest.Refreshes==3&&replacements==2,"Full replacement clears a receipt whose explicit withdrawal was lost");
        var empty=AdventureModeService.CompleteModeSnapshot(adventure,"red",new Dictionary<string,string?>());
        Check(new[]{"mode","ending","expedition",ExpeditionProjection.Header,ExpeditionProjection.Cards,"member.red"}.All(k=>empty.ContainsKey(k)&&empty[k]==null),
            "Missing mode, floor, ending, choices, member and receipt headers become explicit withdrawals");
        var oldChoices=new[]{new ExpeditionDecision{Owner="red",Accepted=true,Members=new[]{"red"}}};
        Field("replicaChoices").SetValue(client,oldChoices);
        Field("remoteProgress").SetValue(client,new ExpeditionProgress{Rows=oldChoices,Run="prior",Stage="shock"});
        Field("replicaChoicesScope").SetValue(client,adventure);
        client.ReceiveExpedition(adventure,empty);
        client.ReceiveExpeditionChoices(adventure,empty);
        Check(Field("replicaChoicesScope").GetValue(client)==null&&
            Field("replicaChoices").GetValue(client) is ExpeditionDecision[] {Length:0}&&
            Field("remoteProgress").GetValue(client) is ExpeditionProgress{Run:"",Stage:"sync"},
            "Withdrawing the floor before its choices must also retire pending personal decisions");
        guest.HoldProjection=true;floor=null;host.Service.ProjectionChanged(channel);
        red.Service.ReceiveFromHost(guest.Projections.First());guest.Projections.Clear();guest.HoldProjection=false;
        advance(1);red.Service.FrameTick();advance(10);red.Service.FrameTick();
        Check(guest.Refreshes==4&&replacements==3&&client.World.CurrentSave=="","An empty replacement retires the original mode and stops recovery");
        guest.HoldProjection=true;floor="3";host.Service.ProjectionChanged(channel);
        red.Service.ReceiveFromHost(guest.Projections.First());red.Scopes.Close(adventure);
        advance(10);red.Service.FrameTick();
        Check(guest.Refreshes==4,"Closing the adventure removes automatic recovery for its unfinished batch");
    }
}
