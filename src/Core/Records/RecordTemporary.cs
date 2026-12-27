using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Records;
using Aura.Core.Api.Operations;

namespace Aura.Core.Records;

internal sealed partial class RecordBook
{
    // Share immutable facts, never the relay's private observations, checkpoints,
    // manifests, journal or cached totals. The window belongs to one local capture.
    internal sealed class DptWindow
    {
        internal readonly RecordBook Source,View;
        internal readonly string Battle;
        internal readonly long After;
        internal int Indexed {get;private set;}

        internal DptWindow(RecordBook source,string battle,long after)
        {
            Source=source;Battle=battle;After=after;
            View=new RecordBook(source.Header){FirstSequence=source.FirstRecordedRound(battle,after)};
            Indexed=source.Facts.Count;
            if(View.FirstSequence!=long.MaxValue)
                foreach(var row in source.Facts.Values)Include(row);
        }

        private void Include(ArchivedFact row)
        {
            var fact=row.Fact;
            if(fact.BattleId==Battle&&fact.Sequence>=View.FirstSequence)
                View.IndexOriginal(fact.Sequence,row);
        }

        internal bool Append(RecordFact fact)
        {
            // A late page may supply an earlier valid round. Rebuild in order in that case.
            if(Source.Facts.Count!=Indexed+1||fact.BattleId==Battle&&fact.Kind==RecordEventKind.RoundOpened&&
                fact.Sequence>After&&fact.Sequence<View.FirstSequence)return false;
            Indexed++;
            Include(Source.Facts[fact.Sequence]);
            return true;
        }
    }
}

// Active per-battle DPT and side-effect-free lookup of the current record.
internal sealed partial class AdventureRecordService
{
    // The authority may already be recording for other players. A new local capture never inherits those rounds.
    private long temporaryAfter;
    private RecordBook.DptWindow? temporaryWindow;
    private (ScopeRef Run,RecordBook Book)? pausedReplica;
    private RecordBook TemporaryRead()
    {
        if(!temporaryCapture||temporaryBook==null||!temporaryScope.HasValue||!temporaryScope.Equals(battle)||
            !core.HasLocalPlayer||temporaryBook.Header.Perspective!=core.LocalPlayer.Id)
            throw new FileNotFoundException("本场临时统计已结束。");
        if(temporaryWindow==null||temporaryWindow.Source!=temporaryBook||temporaryWindow.Battle!=battleId||
            temporaryWindow.After!=temporaryAfter||temporaryWindow.Indexed!=temporaryBook.Facts.Count)
            temporaryWindow=new RecordBook.DptWindow(temporaryBook,battleId,temporaryAfter);
        return temporaryWindow.View;
    }

    private RecordInfo TemporaryInfo()
    {
        var book=TemporaryRead();
        var info=book.Info(null);
        info.Id=temporaryId;info.Temporary=true;info.Name="临时本场统计";
        info.CurrentBattle=battleId;info.CurrentRound=book.LatestRound?.RoundId??"";
        return info;
    }

    private static string TemporaryKey(string owner,ScopeRef battle)=>
        RecordJson.Key("temp-dpt",owner,battle.InstanceId,battle.Generation.ToString(CultureInfo.InvariantCulture),Guid.NewGuid().ToString("N"));

    private RecordInfo BeginTemporaryDptCore(ScopeRef battle,string owner)
    {
        if(battle.Kind!=ScopeKind.Battle)throw new ArgumentException("临时 DPT 只接受当前战斗。");
        if(!battle.Equals(this.battle))throw new ScopeClosedException("当前没有可统计的战斗。");
        if(temporaryCapture&&temporaryScope.HasValue&&temporaryScope.Value.Equals(battle)&&temporaryBook!=null)return TemporaryInfo();
        // A running relay already has a verified scope and battle identity.
        if(!captureEnabled&&Authority&&adventure.HasValue&&(active!=null||native?.SaveIdentity(owner)!=null))
            return BeginSharedDpt(battle,owner);
        if(captureEnabled)
        {
            if(active==null&&adventure.HasValue)OpenAdventure(adventure.Value);
            if(active!=null&&battleId.Length==0&&native!=null)OpenBattle(battle,native.StartWasObserved);
            if(active==null||active.Header.Perspective!=owner||battleId.Length==0)
                throw new InvalidOperationException("当前记录尚未就绪。");
            return active.Info(null);
        }
        if(!Authority)
        {
            if(!network.CurrentMembership.Connected)throw new ScopeClosedException("当前未连接房主。");
            if(adventure is {} run&&active is {HasArchive:true} personal&&personal.Header.Perspective==owner)
                pausedReplica=(run,personal);
            temporaryAfter=long.MaxValue;
            previewReader=Guid.NewGuid().ToString("N");
            replicaArchive=null;
            temporaryId=TemporaryKey(owner,battle);
            temporaryCapture=true;temporaryGuest=true;temporaryScope=battle;temporaryBook=null;
            detail=RecordDetailLevel.Basic;battleCaptureAtOpen=false;checkpointDue=false;
            projectedArchive="";projectedBattle="";replicaBattle=null;publicPoints.Clear();wireCache.Clear();
            currentPage=null;pendingAck=null;battleId="";originMilliseconds=0;originTick=clock.ElapsedMilliseconds;
            // Identity and record metadata arrive with the authenticated first page.
            var placeholder=store.OpenMemory(new ArchiveHeader{Adventure=temporaryId,Perspective=owner,Name="临时本场统计",
                UpdatedUtc=RecordJson.Stamp()});
            placeholder.PersistWrites=false;temporaryBook=placeholder;active=placeholder;
            nextRecordRequest=0;SendRecordRequests();
            return TemporaryInfo();
        }
        if(network.CurrentMembership.Connected)throw new InvalidOperationException("正在等待房主的冒险记录身份。");
        if(native==null)throw new ScopeClosedException("当前没有可统计的战斗。");
        temporaryAfter=0;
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

    // Keep the real stream (including checkpoints in flight to other players) intact.
    private RecordInfo BeginSharedDpt(ScopeRef battle,string owner)
    {
        temporaryShared=true;temporaryCapture=true;temporaryScope=battle;temporaryId=TemporaryKey(owner,battle);
        try
        {
            if(active==null&&adventure.HasValue)OpenAdventure(adventure.Value);
            if(active==null||active.Header.Perspective!=owner)throw new InvalidOperationException("本场统计尚未就绪。");
            temporaryAfter=active.Head;
            if(battleId.Length==0&&native!=null)OpenBattle(battle,native.StartWasObserved);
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
        foreach(var observer in observers.Where(o=>o.TemporaryId==temporaryId).ToArray())observer.Dispose();
        temporaryWindow=null;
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
            StopReading(previewReader);
            previewReader="";nextRecordRequest=0;
            var temp=temporaryBook;
            if(temp!=null&&ReferenceEquals(replicaArchive,temp))replicaArchive=null;
            if(temp!=null&&ReferenceEquals(active,temp))active=null;
            temporaryBook=null;temporaryCapture=false;temporaryGuest=false;temporaryScope=null;temporaryId="";
            currentPage=null;pendingAck=null;publicPoints.Clear();wireCache.Clear();
            projectedArchive="";projectedBattle="";replicaBattle=null;battleId="";checkpointDue=false;
            if(pausedReplica is {} saved&&adventure.Equals(saved.Run)&&scopes.IsLive(saved.Run)&&
                core.HasLocalPlayer&&saved.Book.Header.Perspective==core.LocalPlayer.Id)
                active=replicaArchive=saved.Book;
            pausedReplica=null;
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
        temporaryBook=null;temporaryCapture=false;temporaryGuest=false;temporaryScope=null;temporaryId="";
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
            if(IsTemporaryRecord(active))throw new FileNotFoundException("临时统计仅可在当前战斗中读取。");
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

    /// <summary>Adventure history, growth and journal never resolve a temporary DPT handle.</summary>
    internal (RecordBook Book,RecordInfo Info) ResolveForRead(string owner,string recordId)
    {
        if(temporaryCapture&&recordId==temporaryId)throw new FileNotFoundException("临时统计仅提供本场贡献和结算明细。");
        if(captureEnabled&&active!=null&&active.Header.Perspective==owner&&recordId==active.Header.Adventure&&
            (IsLiveRecord(active)||IsTemporaryRecord(active)))
        {
            if(IsTemporaryRecord(active))throw new FileNotFoundException("本场个人记录尚未就绪。");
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
