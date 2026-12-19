using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Records;
using Aura.Core.Api.Operations;

namespace Aura.Core.Records;

// Active per-battle DPT and side-effect-free lookup of the current record.
internal sealed partial class AdventureRecordService
{
    // The authority may already be recording for other players. A new local capture never inherits those rounds.
    private long temporaryAfter;
    private RecordInfo TemporaryInfo()
    {
        var book=temporaryBook;
        if(book==null)return new RecordInfo{Id=temporaryId,Name="临时本场统计",Perspective=core.LocalPlayer.Id,Temporary=true};
        var info=book.Info(null);
        info.Id=temporaryId;info.Temporary=true;info.Name="临时本场统计";
        return info;
    }

    private static string TemporaryKey(string owner,ScopeRef battle)=>
        RecordJson.Key("temp-dpt",owner,battle.InstanceId,battle.Generation.ToString(CultureInfo.InvariantCulture));

    private RecordInfo BeginTemporaryDptCore(ScopeRef battle,string owner)
    {
        if(battle.Kind!=ScopeKind.Battle)throw new ArgumentException("临时 DPT 只接受当前战斗。");
        if(!battle.Equals(this.battle)||native==null)throw new ScopeClosedException("当前没有可统计的战斗。");
        if(temporaryCapture&&temporaryScope.HasValue&&temporaryScope.Value.Equals(battle)&&temporaryBook!=null)return TemporaryInfo();
        if(captureEnabled)
        {
            if(active==null&&adventure.HasValue)OpenAdventure(adventure.Value);
            if(active!=null&&battleId.Length==0)OpenBattle(battle,native.StartWasObserved);
            if(active==null||active.Header.Perspective!=owner||battleId.Length==0)
                throw new InvalidOperationException("当前记录尚未就绪。");
            return active.Info(null);
        }
        temporaryAfter=active?.Head??0;
        if(!Authority)
        {
            temporaryAfter=long.MaxValue;
            previewReader=Guid.NewGuid().ToString("N");
            replicaArchive=null;
            temporaryId=TemporaryKey(owner,battle);
            temporaryCapture=true;temporaryGuest=true;temporaryScope=battle;temporaryBook=null;
            detail=RecordDetailLevel.Basic;battleCaptureAtOpen=false;checkpointDue=false;
            projectedArchive="";projectedBattle="";replicaBattle=null;publicPoints.Clear();wireCache.Clear();
            currentPage=null;pendingAck=null;originMilliseconds=0;originTick=clock.ElapsedMilliseconds;
            var placeholder=store.OpenMemory(new ArchiveHeader{Adventure=temporaryId,Perspective=owner,Name="临时本场统计",
                Mode=NativeRecordHooks.ModeTitle(),Role=NativeRecordHooks.OwnCareer,GameBuild=native.GameBuild,
                CoreVersion=typeof(AdventureRecordService).Assembly.GetName().Version!.ToString(),RulesVersion=native.RulesVersion,
                ContentRevision=contentRevision(),UpdatedUtc=RecordJson.Stamp()});
            placeholder.PersistWrites=false;temporaryBook=placeholder;active=placeholder;
            nextRecordRequest=0;SendRecordRequests();
            return TemporaryInfo();
        }
        // The host must not substitute a temporary adventure identity for its authoritative stream.
        // Retain the real sequence and expose just an in-memory, per-view handle to the local UI.
        if(adventure.HasValue&&(active!=null||native.SaveIdentity(owner)!=null))
        {
            temporaryShared=true;temporaryCapture=true;temporaryScope=battle;temporaryId=TemporaryKey(owner,battle);
            try
            {
                if(active==null)OpenAdventure(adventure.Value);
                if(active==null||active.Header.Perspective!=owner)throw new InvalidOperationException("本场统计尚未就绪。");
                if(battleId.Length==0)OpenBattle(battle,native.StartWasObserved);
                if(battleId.Length==0)throw new InvalidOperationException("当前战斗尚未进入记录。");
                temporaryBook=active;
                EnsureHeavyHooks();
                return TemporaryInfo();
            }
            catch
            {
                EndTemporaryInternal(battle);
                throw;
            }
        }
        if(network.CurrentMembership.Connected)throw new InvalidOperationException("正在等待房主的冒险记录身份。");
        temporaryId=TemporaryKey(owner,battle);
        var header=new ArchiveHeader{Adventure=temporaryId,Perspective=owner,Name="临时本场统计",Mode=NativeRecordHooks.ModeTitle(),
            Role=NativeRecordHooks.OwnCareer,GameBuild=native.GameBuild,
            CoreVersion=typeof(AdventureRecordService).Assembly.GetName().Version!.ToString(),RulesVersion=native.RulesVersion,
            ContentRevision=contentRevision(),UpdatedUtc=RecordJson.Stamp()};
        var book=store.OpenMemory(header);book.PersistWrites=false;
        temporaryBook=book;active=book;temporaryCapture=true;temporaryGuest=false;temporaryScope=battle;
        nativeOrigin=true;battleId=battle.InstanceId;currentRound="";openingKnown=false;
        battleCaptureAtOpen=false;detail=RecordDetailLevel.Basic;originMilliseconds=0;originTick=clock.ElapsedMilliseconds;
        lastMapLevel=null;manifestRevision=-1;manifest="";checkpointDue=false;policyRecorded=false;
        ReleaseScene();
        var opened=Fact(RecordEventKind.BattleOpened,"battle/"+battleId,"open");opened.Detail=native.Level??"";opened.Opening=false;
        Append(opened);
        return TemporaryInfo();
    }

    private Unit EndTemporaryDptCore(ScopeRef battle,string owner)
    {
        if(!temporaryCapture||!temporaryScope.HasValue||!temporaryScope.Value.Equals(battle))return Unit.Value;
        EndTemporaryInternal(battle);
        return Unit.Value;
    }

    private void EndTemporaryInternal(ScopeRef? battle)
    {
        if(!temporaryCapture)return;
        if(battle.HasValue&&temporaryScope.HasValue&&!temporaryScope.Value.Equals(battle.Value))return;
        if(temporaryShared)
        {
            temporaryShared=false;temporaryBook=null;temporaryCapture=false;temporaryScope=null;temporaryId="";
            // The last transient reader may leave while the relay still has checkpoints in flight.
            if(!captureEnabled&&!relayActive&&!HasRequests&&active!=null&&!active.HasArchive&&!network.CurrentMembership.Connected)
            {
                active=null;nativeOrigin=false;battleId="";currentRound="";checkpointDue=false;
                manifestRevision=-1;wireCache.Clear();
            }
            EnsureHeavyHooks();
            return;
        }
        if(temporaryGuest)
        {
            previewReader="";nextRecordRequest=0;
            var temp=temporaryBook;
            if(temp!=null&&ReferenceEquals(replicaArchive,temp))replicaArchive=null;
            if(temp!=null&&ReferenceEquals(active,temp))active=null;
            temporaryBook=null;temporaryCapture=false;temporaryGuest=false;temporaryScope=null;temporaryId="";
            currentPage=null;pendingAck=null;publicPoints.Clear();wireCache.Clear();
            projectedArchive="";projectedBattle="";replicaBattle=null;battleId="";checkpointDue=false;
            return;
        }
        if(temporaryBook!=null&&ReferenceEquals(active,temporaryBook))
        {
            ReleasePrivateCapture();
            active=null;temporaryBook=null;temporaryCapture=false;temporaryGuest=false;temporaryScope=null;temporaryId="";
            nativeOrigin=false;battleId="";currentRound="";openingKnown=false;checkpointDue=false;battleCaptureAtOpen=false;
            lastMapLevel=null;wireCache.Clear();
            return;
        }
        if(temporaryScope.HasValue&&battle.HasValue&&temporaryScope.Value.Equals(battle.Value))
        {
            temporaryBook=null;temporaryCapture=false;temporaryGuest=false;temporaryScope=null;temporaryId="";
        }
    }

    private RecordInfo ReadCurrentRecordCore(ScopeRef scope,string owner)
    {
        if(scope.Kind is not (ScopeKind.Adventure or ScopeKind.Battle))
            throw new FileNotFoundException("当前范围没有可读取的冒险或战斗记录。");
        if(temporaryCapture&&temporaryScope.HasValue&&scope.Kind==ScopeKind.Battle&&temporaryScope.Value.Equals(scope))
            return TemporaryInfo();
        if(!captureEnabled&&scope.Kind==ScopeKind.Battle)
            throw new FileNotFoundException("未开启本场个人记录。");
        if(captureEnabled&&active!=null&&core.HasLocalPlayer&&active.Header.Perspective==owner&&
            (scope.Kind==ScopeKind.Adventure&&adventure.HasValue&&adventure.Value.Equals(scope)||
             scope.Kind==ScopeKind.Battle&&battle.HasValue&&battle.Value.Equals(scope)))
        {
            if(IsTemporaryRecord(active))return TemporaryInfo();
            if(scope.Kind==ScopeKind.Battle&&battleId.Length==0)throw new FileNotFoundException("当前战斗尚未进入记录。");
            return active.PersonalRead().Info(null);
        }
        string? adventureId=null;
        if(Authority)
        {
            if(native!=null)adventureId=native.SaveIdentity(owner)?.Id;
            if(adventureId==null&&active!=null&&active.Header.Perspective==owner)adventureId=active.Header.Adventure;
        }
        else
        {
            adventureId=replicaArchive?.Header.Adventure??projectedArchive;
        }
        if(string.IsNullOrEmpty(adventureId)&&adventure.HasValue)
        {
            // The original save identity is authoritative; fall back to the open record only when it matches.
            if(active!=null&&active.Header.Perspective==owner)adventureId=active.Header.Adventure;
        }
        if(string.IsNullOrEmpty(adventureId))throw new FileNotFoundException("当前冒险没有可读取的记录。");
        var rows=store.List(owner).Where(item=>item.Readable&&item.AdventureId==adventureId)
            .OrderByDescending(item=>item.UpdatedUtc,StringComparer.Ordinal).ThenByDescending(item=>item.Sealed).ToArray();
        if(rows.Length==0)throw new FileNotFoundException("当前冒险尚未开始记录。");
        foreach(var row in rows)
        {
            if(scope.Kind==ScopeKind.Adventure)return row;
            if(row.Readable)try
            {
                var view=store.Resolve(owner,row.Id);
                if(view.Book.Facts.Values.Any(x=>x.Fact.BattleId==scope.InstanceId))return row;
                if(row.Sealed)continue;
            }
            catch(FileNotFoundException){}
            catch(InvalidDataException){}
        }
        if(scope.Kind==ScopeKind.Battle)throw new FileNotFoundException("当前战斗尚未进入记录。");
        return rows[0];
    }

    /// <summary>Reads the local view of a record: temporary/relay memory lands first, persisted archives otherwise.</summary>
    internal (RecordBook Book,RecordInfo Info) ResolveForRead(string owner,string recordId)
    {
        if(temporaryCapture&&temporaryBook!=null&&recordId==temporaryId)
        {
            if(temporaryBook.Header.Perspective!=owner)throw new FileNotFoundException("临时记录属于其他玩家。");
            return(temporaryBook,TemporaryInfo());
        }
        if(captureEnabled&&active!=null&&active.Header.Perspective==owner&&recordId==active.Header.Adventure&&
            (IsLiveRecord(active)||IsTemporaryRecord(active)))
        {
            if(IsTemporaryRecord(active))return(active,TemporaryInfo());
            var personal=active.PersonalRead();
            return(personal,personal.Info(null));
        }
        var read=store.Resolve(owner,recordId);
        if(read.Info.Sealed||!read.Book.HasRelayFacts)return read;
        var archived=read.Book.PersonalRead();
        return(archived,archived.Info(null));
    }
}

internal sealed class ScopeClosedException:InvalidOperationException
{
    internal ScopeClosedException(string message):base(message){}
}
