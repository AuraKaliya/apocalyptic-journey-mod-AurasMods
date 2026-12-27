using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Records;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Records;

// Capture policy shared by the host, guests, the on-demand relay and the temporary per-battle DPT.
internal sealed partial class AdventureRecordService
{
    private sealed class RecordRequest
    {
        internal readonly object Connection;
        internal RecordRequest(object connection){Connection=connection;}
        internal RecordDetailLevel Detail;
        internal long Head;
        internal long Seen;
        internal string Token="",Adventure="";
        internal bool Temporary;
        // Only immutable pages advance this cursor. Head can include pages still in flight.
        internal readonly Dictionary<string,long> Delivered=new(StringComparer.Ordinal);
    }
    private readonly Dictionary<string,RecordRequest> requested=new(StringComparer.Ordinal);
    private bool relayActive;
    private bool temporaryCapture,temporaryGuest,temporaryShared;
    // A host reading an on-demand DPT remains authoritative for every remote consumer.
    private bool IsolatedPreview=>temporaryCapture&&!temporaryShared;
    private RecordBook? temporaryBook;
    private ScopeRef? temporaryScope;
    private string temporaryId="";
    private bool battleCaptureAtOpen,adventureCaptureAtOpen;
    private long nextRecordRequest;
    private string durableReader="";
    private bool startFromNow;
    private (string Owner,string Host,string Adventure,long After) resume;

    private bool ShouldCapture=>captureEnabled||relayActive||temporaryCapture;
    private bool PrivateDetailed=>captureEnabled&&Detailed;
    private bool PrivateComplete=>captureEnabled&&Complete;
    private bool HasRequests=>requested.Count>0;
    private bool RelayWanted=>HasRequests&&!IsolatedPreview;

    private RecordDetailLevel RequestedDetail()
    {
        var best=RecordDetailLevel.Basic;
        foreach(var item in requested.Values)
            if((int)item.Detail>(int)best)best=item.Detail;
        return best;
    }
    private long RequestedHead(string adventureId)
    {
        long head=0;
        foreach(var item in requested.Values)if(item.Adventure==adventureId&&item.Head>head)head=item.Head;
        return head;
    }

    // Public facts and checkpoints follow the highest level any local or connected perspective needs.
    // Private capture (journey, actions, scene, sound) follows the local player's own level only.
    private RecordDetailLevel PublicDetailLevel()
    {
        if(!Authority)return captureEnabled?detail:RecordDetailLevel.Basic;
        if(IsolatedPreview)return RecordDetailLevel.Basic;
        var own=captureEnabled?detail:RecordDetailLevel.Basic;
        var remote=RequestedDetail();
        return (int)remote>(int)own?remote:own;
    }
    private bool PublicDetailed=>PublicDetailLevel()!=RecordDetailLevel.Basic;
    private bool NeedsCheckpoints=>PublicDetailed&&(captureEnabled||relayActive);

    internal bool IsTemporaryRecord(RecordBook book)=>ReferenceEquals(book,temporaryBook)||temporaryCapture&&temporaryGuest&&ReferenceEquals(book,replicaArchive);
    internal bool IsLiveRecord(RecordBook book)=>ReferenceEquals(book,active)||ReferenceEquals(book,replicaArchive)||ReferenceEquals(book,temporaryBook)||
        closingDelivery.Values.Any(queue=>queue.Any(item=>ReferenceEquals(item.Book,book)));

    private void ApplyCaptureSwitch(bool enabled)
    {
        if(enabled)
        {
            if(temporaryCapture)EndTemporaryInternal(null);
            if(!Authority)BeginPersonalReader();
            if(active==null)
            {
                detail=CurrentDetail();
                EnsureHeavyHooks();
                return;
            }
            if(!Authority)
            {
                if(battle.HasValue&&!battleCaptureAtOpen)detail=CurrentDetail();
                Local(RecordObservationKind.RecordingGap,"recording","gap/"+Guid.NewGuid().ToString("N"),
                    reason:"记录已重新开启；关闭期间的记录缺口保留。");
            }
            if(Authority&&!active.PersistWrites)
            {
                bool hadArchive=active.HasArchive;
                store.Attach(active);
                bool relayed=!hadArchive||requested.Count>0||temporaryGuest;
                if(!battleCaptureAtOpen)detail=CurrentDetail();
                AppendSwitchGap(RecordGapKind.State,relayed
                    ?"已开启记录，之前仅供联机使用的内容不写入个人记录。"
                    :"记录已重新开启；关闭期间的记录缺口保留。");
            }
            EnsureHeavyHooks();
            return;
        }
        if(temporaryCapture){EnsureHeavyHooks();return;}
        if(!Authority)
        {
            StopReading(durableReader);
            durableReader="";startFromNow=false;resume=default;
            pendingAck=null;currentPage=null;
        }
        if(active!=null)
        {
            if(Authority)
            {
                bool factsContinue=relayActive;
                AppendSwitchGap(battle.HasValue&&battleId.Length>0&&!factsContinue?RecordGapKind.RoundStart:RecordGapKind.State,
                    "记录已关闭；关闭期间未采集，不补录。");
                ReleasePrivateCapture();
                active.BeginRelay();
            }
            else
            {
                // A guest only owns its private observations; public facts keep the host's sequence, so the gap stays local.
                Local(RecordObservationKind.RecordingGap,"recording","gap/"+Guid.NewGuid().ToString("N"),
                    reason:"记录已关闭；关闭期间未采集，不补录。");
                ReleasePrivateCapture();
            }
        }
        EnsureHeavyHooks();
    }

    private void ReleasePrivateCapture()
    {
        try{ReleaseScene();}catch(Exception ex){Diag.For(log,"records.presentation-release-failed")?.Write(("reason",ex.GetBaseException()));}
        try{StopJourney(false);}catch(Exception ex){Diag.For(log,"records.journey-stop-failed")?.Write(("reason",ex.GetBaseException()));}
        presentation=null;retryPresentation=0;checkpointDue=false;policyRecorded=false;
        begun.Clear();actionOrigins.Clear();
    }

    private void AppendSwitchGap(RecordGapKind kind,string reason)
    {
        if(active==null||!core.HasLocalPlayer||active.Header.Perspective!=core.LocalPlayer.Id)return;
        var fact=Fact(RecordEventKind.CoverageGap,"switch/"+Guid.NewGuid().ToString("N"),"gap");
        fact.Gap=kind;fact.Detail=reason;Append(fact);
    }

    private void EnsureHeavyHooks()
    {
        if(closed)return;
        bool journey=captureEnabled&&Detailed&&!temporaryCapture;
        if(journey&&journeyHooks==null)
        {
            try{journeyHooks=new JourneyHooks(this);}
            catch(Exception ex){Diag.For(log,"records.journal-hook-unavailable")?.Write(("reason",ex.GetBaseException()));}
        }
        else if(!journey&&journeyHooks!=null){journeyHooks.Dispose();journeyHooks=null;}
        bool audio=PrivateComplete;
        if(audio&&media==null)
        {
            try{media=new NativeRecordMedia(this,log);}
            catch(Exception ex){Diag.For(log,"records.audio-hook-unavailable")?.Write(("reason",ex.GetBaseException()));}
        }
        else if(!audio&&media!=null){media.Dispose();media=null;}
        bool needsTransfers=ShouldCapture&&network.CurrentMembership.Connected;
        if(needsTransfers&&transfers==null)
        {
            try{transfers=new NativeRecordTransfers(this,log);}
            catch(Exception ex){Diag.For(log,"records.transfer-hook-unavailable")?.Write(("reason",ex.GetBaseException()));}
        }
        else if(!needsTransfers&&transfers!=null){transfers.Dispose();transfers=null;ClearTransfers();}
    }

    private void BeginPersonalReader()
    {
        durableReader=Guid.NewGuid().ToString("N");
        startFromNow=adventure.HasValue;
        resume=default;nextRecordRequest=0;
    }

    private void StopReading(string token)
    {
        var room=network.CurrentMembership;
        if(!room.Connected||room.IsHost)return;
        var result=network.SendRecordWindow(room.HostMember,RecordJson.Encode(new[]{"records.stop.v1",token}));
        if(!result.IsSuccess)Diag.For(log,"records.stop-failed")?.Write(("reason",result.Error.Message));
    }

    private void ReleaseReader(string member)
    {
        requested.Remove(member);sent.Remove(member);
        if(closingDelivery.Remove(member))retentionDirty=true;
        projectionDirty=true;
    }

    private void SyncRelay()
    {
        long now=clock.ElapsedMilliseconds;
        var room=network.CurrentMembership;
        foreach(var pair in requested.ToArray())
            if(!room.Connected||!room.Members.Contains(pair.Key)||now-pair.Value.Seen>8000L)
                ReleaseReader(pair.Key);
        bool wanted=RelayWanted;
        if(wanted&&!relayActive)
        {
            relayActive=true;
            if(Authority&&active!=null&&!captureEnabled)
                AppendSwitchGap(RecordGapKind.State,"联机记录需要恢复，后续公共事实继续采集。");
            if(Authority&&PublicDetailed&&battle.HasValue)checkpointDue=true;
            EnsureRelayBook();
            projectionDirty=true;
        }
        else if(!wanted&&relayActive)
        {
            relayActive=false;
            if(Authority&&active!=null&&!captureEnabled)
                AppendSwitchGap(RecordGapKind.State,"联机记录需求结束，后续区间未采集。");
        }
        if(wanted&&Authority&&active==null)EnsureRelayBook();
    }

    private void EnsureRelayBook()
    {
        if(!Authority||native==null||IsolatedPreview||!adventure.HasValue||!core.HasLocalPlayer)return;
        if(active==null)OpenAdventure(adventure.Value);
        if(active!=null&&battle.HasValue&&battleId.Length==0)OpenBattle(battle.Value,native.StartWasObserved);
        if(active!=null)projectionDirty=true;
    }

    private void AcceptRecordRequest(string sender,string detail,long head,string preview,string adventureId,
        string durableToken,bool startNow,long after)
    {
        var room=network.CurrentMembership;
        if(!room.Connected||!room.IsHost||!room.Members.Contains(sender)||sender==room.LocalMember)return;
        var connection=network.MemberConnection(sender);
        if(connection==null)return;
        var level=(detail??"").Trim('"') switch
        {
            "Detailed"=>RecordDetailLevel.Detailed,"Complete"=>RecordDetailLevel.Complete,_=>RecordDetailLevel.Basic
        };
        if(head<0||!Digest(adventureId)||preview.Length!=0)head=0;
        bool temporary=preview.Length!=0;
        string token=temporary?preview:durableToken;
        bool changedReader=!requested.TryGetValue(sender,out var previous)||!ReferenceEquals(previous.Connection,connection)||
            previous.Token!=token||previous.Temporary!=temporary;
        var reader=changedReader?new RecordRequest(connection){Token=token,Temporary=temporary}:previous!;
        if(changedReader)
        {
            ReleaseReader(sender);
            if(!temporary&&startNow&&active!=null)
                reader.Delivered[active.Header.Adventure]=active.Head;
            else if(!temporary&&after>0&&after<=head)
                reader.Delivered[adventureId]=after;
        }
        reader.Detail=level;reader.Head=head;reader.Seen=clock.ElapsedMilliseconds;reader.Adventure=adventureId;
        requested[sender]=reader;
        if(IsolatedPreview)return;
        if(!captureEnabled&&active!=null&&adventureId==active.Header.Adventure&&head>active.Head)
        {
            try{active.Advertise(head);}
            catch(Exception ex){Diag.For(log,"records.relay-head-unavailable")?.Write(("reason",ex.GetBaseException()));}
        }
        bool fresh=!relayActive;
        relayActive=true;
        if(fresh)
        {
            if(Authority&&active!=null&&!captureEnabled)
                AppendSwitchGap(RecordGapKind.State,"联机记录需要恢复，后续公共事实继续采集。");
            if(Authority&&PublicDetailed&&battle.HasValue)checkpointDue=true;
        }
        EnsureRelayBook();
        projectionDirty=true;
        try
        {
            // A fresh client window has neither the original page nor the battle binding.
            // Both can be identical to the last acknowledged payload in the delta cache.
            if(changedReader)network.RetryMemberProjection("Records.Adventure",sender);
            else network.ProjectionChanged("Records.Adventure");
        }
        catch(Exception ex){Diag.For(log,"records.relay-refresh-failed")?.Write(("reason",ex.GetBaseException()));}
    }

    private void SendRecordRequests()
    {
        var room=network.CurrentMembership;
        if(!room.Connected||room.IsHost||!(captureEnabled||temporaryCapture)||(!adventure.HasValue&&!battle.HasValue))return;
        if(clock.ElapsedMilliseconds<nextRecordRequest)return;
        nextRecordRequest=clock.ElapsedMilliseconds+1500;
        var level=temporaryCapture?RecordDetailLevel.Basic:detail;
        bool continuing=!temporaryCapture&&resume.Owner==room.LocalMember&&resume.Host==room.HostMember;
        string run=replicaArchive?.Header.Adventure??(continuing?resume.Adventure:"");
        long after=continuing&&resume.Adventure==run?resume.After:0;
        long head=temporaryCapture?0:(replicaArchive?.Head??after);
        var sent=network.SendRecordWindow(room.HostMember,RecordJson.Encode(new[]{"records.request.v1",level.ToString(),
            head.ToString(CultureInfo.InvariantCulture),previewReader,run,temporaryCapture?"":durableReader,
            startFromNow?"now":"",after.ToString(CultureInfo.InvariantCulture)}));
        if(!sent.IsSuccess)Diag.For(log,"records.request-failed")?.Write(("reason",sent.Error.Message));
    }

    /// <summary>Called from native Win/Escape/Loss hooks. The result is a shared fact; the recording owner processes it once.</summary>
    internal void BattleEnded(string outcome)=>Safe(()=>
    {
        if(!Authority||active==null||!battle.HasValue||battleId.Length==0||!ShouldCapture)return;
        if(active.ByStep(battleId,"battle/"+battleId,"result")!=null)return;
        var fact=Fact(RecordEventKind.BattleResult,"battle/"+battleId,"result");
        fact.Detail=outcome;Append(fact);
    });
}
