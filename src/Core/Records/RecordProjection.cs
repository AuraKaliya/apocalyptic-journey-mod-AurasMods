using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Records;
using Aura.Core.Api.Simulation;
using Aura.Core.Networking.Commands;
using Aura.Foundation.Storage;

namespace Aura.Core.Records
{
    internal sealed partial class AdventureRecordService
    {
        private sealed class ProjectedHeader
        {
            public string Adventure="",GameBuild="",CoreVersion="",RulesVersion="",UpdatedUtc="";
            public string Window="",Mode="";
            public long ContentRevision,Head,First,Through,Milliseconds;
            public uint Visible,Checkpoints;
            public bool Terminal;
            public string Receipt="";
        }
        private void ReportPageDelivery(IReadOnlyDictionary<string,string> items,string batch,bool sentOk)
        {
            var report=Diag.For(log,sentOk?"records.page.sent":"records.page.send-failed");
            if(!report.HasValue||!items.TryGetValue("archive",out string? json))return;
            var page=RecordJson.Decode<ProjectedHeader>(json);
            if(page.Through>=page.First)report.Value.Write(("window",page.Window),("batch",batch),
                ("first",page.First),("through",page.Through),("terminal",page.Terminal));
        }
        private sealed class PublicCheckpoint
        {
            public string Adventure="",Battle="",NativeBatch="";
            public long Sequence,Milliseconds;
            public RecordedUnit[] Units=Array.Empty<RecordedUnit>();
            public bool MissingState;
        }
        private readonly Dictionary<string,string[]> wireCache=new Dictionary<string,string[]>(StringComparer.Ordinal);
        private readonly Dictionary<long,PublicCheckpoint> publicPoints=new Dictionary<long,PublicCheckpoint>();
        private readonly Dictionary<(ScopeRef Scope,string Owner,string Batch),BattleSnapshot> localBatches=new Dictionary<(ScopeRef,string,string),BattleSnapshot>();
        private RecordBook? replicaArchive;
        private long ackTicket;
        private string replicaRoom="",replicaHost="",projectedBattle="",projectedArchive="";
        private ScopeRef? replicaBattle;
        private bool nativeOrigin;
        private const int WindowSize=32;
        // A transient DPT reader has its own cursor. Its acknowledgement never advances a durable reader.
        internal static string ReaderWindow(string room,long generation,string adventure,string player,string preview)
        {
            string key=RecordJson.Key(room,generation.ToString(CultureInfo.InvariantCulture),adventure,player);
            return preview.Length==0?key:RecordJson.Key(key,preview);
        }
        private string previewReader="";
        private readonly Dictionary<string,Queue<(RecordBook Book,long Head)>> closingDelivery=new Dictionary<string,Queue<(RecordBook,long)>>(StringComparer.Ordinal);
        private long windowGeneration;
        private string windowRoom="";
        private string windowHost="";
        private sealed class AwaitingPage
        {
            internal string Window="";
            internal long First,Through,Retry;
            internal string Receipt="";
            internal bool Terminal,Confirmed;
        }
        private readonly Dictionary<string,AwaitingPage> sent=new(StringComparer.Ordinal);
        private long nextRetry;
        private ProjectedHeader? currentPage,pendingAck;
        private long nextAck;
        private void MemberChanged(NetworkMembership current)
        {
            if(windowRoom!=current.RoomId||windowGeneration!=current.Generation)
            {
                // Only the same authenticated connection can keep its cursor across a membership change.
                bool sameHost=current.Connected&&current.IsHost&&current.RoomId==windowRoom&&current.HostMember==windowHost;
                foreach(var pair in requested.ToArray())
                    if(!sameHost||!current.Members.Contains(pair.Key)||!ReferenceEquals(pair.Value.Connection,network.MemberConnection(pair.Key)))
                        ReleaseReader(pair.Key);
                sent.Clear();localBatches.Clear();ClearTransfers();currentPage=null;pendingAck=null;nextRecordRequest=0;
                windowRoom=current.RoomId;windowHost=current.HostMember;windowGeneration=current.Generation;
            }
            bool wasRemote=replicaRoom.Length!=0;
            if(current.Connected&&!current.IsHost&&current.RoomId==replicaRoom&&current.HostMember==replicaHost)return;
            if(!wasRemote&&!current.Connected)return;
            if(wasRemote||current.Connected&&!current.IsHost)
            {
                if(wasRemote&&temporaryGuest)EndTemporaryInternal(null);
                if(wasRemote)DropInteractions(null,"RoomClosed");
                if(!nativeOrigin)active=null;
                replicaArchive=null;replicaBattle=null;projectedBattle="";projectedArchive="";
                publicPoints.Clear();wireCache.Clear();
            }
            replicaRoom=current.Connected&&!current.IsHost?current.RoomId:"";
            replicaHost=current.Connected&&!current.IsHost?current.HostMember:"";
        }
        private void DeliverClosure(RecordBook book)
        {
            var room=network.CurrentMembership;if(!room.Connected||!room.IsHost)return;
            foreach(var pair in requested)
            {
                var id=pair.Key;
                if(pair.Value.Temporary||!room.Members.Contains(id)||id==room.LocalMember)continue;
                if(!closingDelivery.TryGetValue(id,out var queue))closingDelivery[id]=queue=new Queue<(RecordBook,long)>();
                if(!queue.Contains((book,book.Head)))queue.Enqueue((book,book.Head));
            }
        }
        private IReadOnlyDictionary<string,string> Project(ScopeRef scope,string recipient)
        {
            // A fresh directory can be sent before the general membership notification.
            var membership=network.CurrentMembership;
            if(windowRoom!=membership.RoomId||windowGeneration!=membership.Generation)MemberChanged(membership);
            var result=new Dictionary<string,string>(StringComparer.Ordinal);
            if(IsolatedPreview||!requested.TryGetValue(recipient,out var reader))return result;
            bool terminal=scope.Kind==ScopeKind.Runtime&&closingDelivery.TryGetValue(recipient,out var queue)&&queue.Count>0;
            var book=terminal?closingDelivery[recipient].Peek().Book:active;
            if(book==null||!Authority||(!terminal&&!nativeOrigin)||!core.HasLocalPlayer||book.Header.Perspective!=core.LocalPlayer.Id)return result;
            if(scope.Kind==ScopeKind.Battle&&battle.Equals(scope)&&battleId.Length!=0)
            {
                result["battle"]=RecordJson.Encode(new[]{book.Header.Adventure,battleId});
                return result;
            }
            if(scope.Kind!=ScopeKind.Runtime)return result;
            var h=book.Header;
            string window=ReaderWindow(windowRoom,windowGeneration,h.Adventure,recipient,reader.Token);
            long head=terminal?closingDelivery[recipient].Peek().Head:book.Head;
            if(!reader.Delivered.TryGetValue(h.Adventure,out long done))
            {
                // A reader enabled before scope entry receives that session from its opening.
                // Do not import previous sessions of a resumed save into a new perspective.
                var opening=book.Facts.Values.LastOrDefault(row=>row.Fact.Sequence<=head&&
                    row.Fact.Kind is RecordEventKind.AdventureOpened or RecordEventKind.AdventureResumed);
                reader.Delivered[h.Adventure]=done=(opening?.Fact.Sequence??1)-1;
            }
            long first=done+1;
            long through=Math.Min(head,first+WindowSize-1);
            var header=new ProjectedHeader{Adventure=h.Adventure,Mode=h.Mode,GameBuild=h.GameBuild,CoreVersion=h.CoreVersion,
                RulesVersion=h.RulesVersion,UpdatedUtc=h.UpdatedUtc,ContentRevision=h.ContentRevision,Head=head,
                Window=window,First=first,Through=through,Milliseconds=book.LastMilliseconds,Terminal=terminal};
            for(long position=first;position<=through;position++)
            {
                if(!book.Facts.TryGetValue(position,out var item)||!item.Audience.Contains(recipient,StringComparer.Ordinal))continue;
                uint flag=1u<<(int)(position-first);
                header.Visible|=flag;
                string seq=position.ToString("D16",CultureInfo.InvariantCulture);
                Field("f/"+h.Adventure+"/"+seq,()=>RecordJson.Encode(item.Fact));
                string manifest=item.Fact.Resources;
                string resource="r/"+h.Adventure+"/"+manifest;
                if(manifest.Length>0&&!result.ContainsKey(resource+"/000000"))
                {
                    try{Field(resource,()=>RecordJson.Encode(book.ReadResources(manifest)));}
                    catch(Exception ex){Diag.For(log, "records.resource-manifest-unavailable")?.Write(("digest", manifest), ("reason", ex.GetBaseException()));}
                }
                if(book.Checkpoints.TryGetValue(position,out var cp))
                {
                    header.Checkpoints|=flag;
                    Field("c/"+h.Adventure+"/"+seq,()=>RecordJson.Encode(new PublicCheckpoint{Adventure=h.Adventure,Battle=cp.Battle,Sequence=cp.Sequence,
                        Milliseconds=cp.Milliseconds,Units=cp.Units,NativeBatch=cp.NativeBatch,MissingState=cp.Gaps.Contains(RecordGapKind.State)}));
                }
            }
            header.Receipt=header.Visible.ToString("x8",CultureInfo.InvariantCulture)+"/"+header.Checkpoints.ToString("x8",CultureInfo.InvariantCulture)+
                (terminal?"/end":through==head?"/open":"/page");
            result["archive"]=RecordJson.Encode(header);
            if(through>=first)
            {
                if(!sent.TryGetValue(recipient,out var pending)||pending.Window!=window||pending.First!=first)
                    sent[recipient]=pending=new AwaitingPage{Window=window,First=first,Retry=clock.ElapsedMilliseconds+2500};
                if(pending.Through!=through||pending.Receipt!=header.Receipt)
                {
                    if(pending.Confirmed)pending.Retry=clock.ElapsedMilliseconds+2500;
                    pending.Confirmed=false;pending.Through=through;pending.Terminal=terminal;
                    pending.Receipt=header.Receipt;
                    Diag.For(log,"records.page.prepared")?.Write(("adventure",h.Adventure),("member",recipient),("window",window),
                        ("first",first),("through",through),("terminal",terminal));
                }
            }
            void Field(string prefix,Func<string> encode)
            {
                string cacheKey=h.Adventure+"/"+prefix;
                if(!wireCache.TryGetValue(cacheKey,out var parts))
                {
                    string bytes=Convert.ToBase64String(AtomicFileStore.Utf8(encode()));
                    const int size=8192;
                    parts=Enumerable.Range(0,(bytes.Length+size-1)/size).Select(i=>bytes.Substring(i*size,Math.Min(size,bytes.Length-i*size))).ToArray();
                    if(wireCache.Count>=2048)wireCache.Clear();
                    wireCache[cacheKey]=parts;
                }
                for(int i=0;i<parts.Length;i++)result[prefix+"/"+i.ToString("D6",CultureInfo.InvariantCulture)]=parts[i];
            }
            return result;
        }
        private void Receive(ScopeRef scope,IReadOnlyDictionary<string,string?> fields)=>Safe(()=>
        {
            var m=network.CurrentMembership;
            if(!m.Connected||m.IsHost||!core.HasLocalPlayer||m.LocalMember!=core.LocalPlayer.Id)return;
            MemberChanged(m);
            if(!captureEnabled&&!temporaryCapture)return;
            if(scope.Kind==ScopeKind.Battle)
            {
                if(fields.TryGetValue("battle",out var owner)&&owner!=null)
                {
                    var ids=RecordJson.Decode<string[]>(owner);
                    if(ids.Length!=2||!Digest(ids[0])||string.IsNullOrEmpty(ids[1]))return;
                    projectedArchive=ids[0];projectedBattle=ids[1];replicaBattle=scope;
                    if(active?.Header.Adventure==projectedArchive&&scope.Equals(battle))
                    {
                        bool bound=battleId!=projectedBattle;
                        battleId=projectedBattle;checkpointDue=true;
                        if(bound)ReplayTemporaryEvents();
                    }
                    FlushInteractions();
                }
                return;
            }
            if(scope.Kind!=ScopeKind.Runtime)return;
            long head=replicaArchive?.Head??0;
            if(fields.TryGetValue("archive",out var json))
            {
                if(json==null){replicaArchive=null;currentPage=null;pendingAck=null;return;}
                var h=RecordJson.Decode<ProjectedHeader>(json);
                if(!Digest(h.Adventure)||h.Head<0||string.IsNullOrEmpty(h.GameBuild)||string.IsNullOrEmpty(h.RulesVersion)||
                    h.First<1||h.Through<h.First-1||h.Through>h.Head||h.Through-h.First>=WindowSize||
                    h.Window!=ReaderWindow(m.RoomId,m.Generation,h.Adventure,m.LocalMember,temporaryGuest?previewReader:durableReader))return;
                if(replicaArchive?.Header.Adventure!=h.Adventure||currentPage==null||h.Head>currentPage.Head)
                {
                    if(replicaArchive?.Header.Adventure!=h.Adventure)publicPoints.Clear();
                    originMilliseconds=h.Milliseconds;originTick=clock.ElapsedMilliseconds;
                }
                var proposal=new ArchiveHeader{Adventure=h.Adventure,Perspective=m.LocalMember,Mode=h.Mode,Role=native!=null&&adventure.HasValue?NativeRecordHooks.OwnCareer:"",Name="联机冒险 "+h.Adventure.Substring(0,8),
                    GameBuild=h.GameBuild,CoreVersion=h.CoreVersion,RulesVersion=h.RulesVersion,ContentRevision=h.ContentRevision,UpdatedUtc=h.UpdatedUtc};
                if(temporaryCapture&&temporaryGuest)
                {
                    if(temporaryBook==null||temporaryBook.Header.Adventure!=h.Adventure||temporaryBook.Header.Perspective!=m.LocalMember)
                    {
                        battleId="";temporaryAfter=h.Head;
                        var opened=store.OpenMemory(proposal);opened.PersistWrites=false;temporaryBook=opened;
                    }
                    if(temporaryAfter==long.MaxValue)temporaryAfter=h.Head;
                    replicaArchive=temporaryBook;active=temporaryBook;
                }
                else
                {
                    replicaArchive=store.Open(proposal,true);
                    // First is the first unconfirmed sequence, even when the advertised head is much later.
                    resume=(m.LocalMember,m.HostMember,h.Adventure,h.First-1);
                    startFromNow=false;
                }
                head=h.Head;currentPage=h;pendingAck=null;
            }
            var book=replicaArchive;var page=currentPage;
            if(book==null||page==null)return;
            if(currentPage?.Terminal==true){if(ReferenceEquals(active,book))active=null;}
            else if(adventure.HasValue){active=book;nativeOrigin=false;}
            if(battle.HasValue&&battle.Equals(replicaBattle)&&projectedArchive==book.Header.Adventure)battleId=projectedBattle;
            var facts=Parts("f");var points=Parts("c");var manifests=Parts("r");
            IEnumerable<KeyValuePair<string,string?>> Parts(string type)=>fields.Where(p=>p.Value!=null&&p.Key.StartsWith(type+"/"+book.Header.Adventure+"/",StringComparison.Ordinal)).OrderBy(p=>p.Key,StringComparer.Ordinal);
            foreach(var pair in Decode(manifests))
            {
                var entry=RecordJson.Decode<RecordResources>(pair.Body);
                if(entry.Digest==pair.Id&&Digest(entry.Digest))book.PutResources(entry);
            }
            foreach(var pair in Decode(facts))
            {
                var f=RecordJson.Decode<RecordFact>(pair.Body);
                if(!long.TryParse(pair.Id,NumberStyles.None,CultureInfo.InvariantCulture,out var seq)||f.Sequence!=seq||f.AdventureId!=book.Header.Adventure||
                    seq<page.First||seq>page.Through)continue;
                // Head advertises the total range. Later pages and retries fill holes below that number.
                if(book.Facts.ContainsKey(seq))continue;
                if(book.Put(new ArchivedFact{Fact=f,Audience=new[]{m.LocalMember}})){Changed(f);Notify(book,f);}
            }
            book.Advertise(head);
            FlushInteractions(book);
            foreach(var pair in Decode(points))
            {
                var cp=RecordJson.Decode<PublicCheckpoint>(pair.Body);
                if(!long.TryParse(pair.Id,NumberStyles.None,CultureInfo.InvariantCulture,out var seq)||cp.Sequence!=seq||cp.Adventure!=book.Header.Adventure||
                    seq<page.First||seq>page.Through||!book.Facts.ContainsKey(cp.Sequence))continue;
                publicPoints[cp.Sequence]=cp;
                if(book.Checkpoints.ContainsKey(cp.Sequence))continue;
                var local=FromPublic(book,cp);
                if(PrivateDetailed&&active==book&&battle.HasValue&&battle.Equals(replicaBattle)&&battleId==cp.Battle)
                    AttachObservedBatch(local,battle.Value);
                book.PutCheckpoint(local);
            }
            if(page.Through>=page.First&&page.Adventure==book.Header.Adventure)
            {
                // Acknowledge only immutable originals and all advertised checkpoints actually recovered on this peer.
                for(int i=0;i<=page.Through-page.First;i++)
                {
                    uint flag=1u<<i;long seq=page.First+i;
                    if((page.Visible&flag)!=0&&!book.Facts.ContainsKey(seq)||(page.Checkpoints&flag)!=0&&!book.Checkpoints.ContainsKey(seq))return;
                }
                pendingAck=page;ackTicket=book.Submitted;nextAck=0;
                Diag.For(log,"records.page.received")?.Write(("window",page.Window),("first",page.First),("through",page.Through),("writeTicket",ackTicket),("batch",network.ActiveProjectionBatch));
            }
        });
        private void RetryPages()
        {
            long now=clock.ElapsedMilliseconds;
            if(sent.Count==0||now<nextRetry||!network.CurrentMembership.IsHost)return;
            nextRetry=now+500;
            foreach(var item in sent.Where(x=>!x.Value.Confirmed&&now>=x.Value.Retry).ToArray())
            {
                item.Value.Retry=now+2500;
                Diag.For(log,"records.page.retry")?.Write(("window",item.Value.Window),("member",item.Key),("first",item.Value.First),("through",item.Value.Through));
                network.RetryMemberProjection("Records.Adventure",item.Key);
            }
        }
        private void SendPageAck()
        {
            bool memory=temporaryCapture&&temporaryGuest;
            if(pendingAck==null||clock.ElapsedMilliseconds<nextAck||replicaArchive==null||(!memory&&!replicaArchive.Persisted(ackTicket)))return;
            var room=network.CurrentMembership;if(!room.Connected||room.IsHost)return;
            nextAck=clock.ElapsedMilliseconds+1000;
            var page=pendingAck;
            var fields=new List<string>{page.Adventure,page.Window,page.First.ToString(CultureInfo.InvariantCulture),
                page.Through.ToString(CultureInfo.InvariantCulture)};
            if(page.Receipt.Length!=0)fields.Add(page.Receipt);
            Diag.For(log,"records.page.persisted")?.Write(("window",page.Window),("first",page.First),("through",page.Through),("writeTicket",ackTicket));
            if(network.SendRecordWindow(room.HostMember,RecordJson.Encode(fields)).IsSuccess)
            {
                Diag.For(log,"records.page.ack-sent")?.Write(("window",page.Window),("first",page.First),("through",page.Through));
                if(ReferenceEquals(pendingAck,page))pendingAck=null;
            }
        }
        private void ReceiveWindowAck(NetworkPeerMessage message)=>Safe(()=>
        {
            var room=network.CurrentMembership;
            if(!room.Connected||!room.IsHost||message.IsFromHost||room.RoomId!=message.RoomId||room.Generation!=message.Generation)return;
            if(windowRoom!=room.RoomId||windowGeneration!=room.Generation)MemberChanged(room);
            var fields=RecordJson.Decode<string[]>(message.Payload);
            if(fields.Length>0&&fields[0]=="role-proof.v1"){AcceptClaim(fields,message.PlayerId);return;}
            if(fields.Length==2&&fields[0]=="records.stop.v1")
            {
                if(requested.TryGetValue(message.PlayerId,out var current)&&current.Token==fields[1])ReleaseReader(message.PlayerId);
                return;
            }
            if(fields.Length>0&&fields[0]=="records.request.v1")
            {
                long requestedHead=0;
                if(fields.Length>2)long.TryParse(fields[2],NumberStyles.None,CultureInfo.InvariantCulture,out requestedHead);
                string preview=fields.Length>3?fields[3]:"";
                if(preview==null||preview.Length>0&&!Guid.TryParseExact(preview,"N",out _))return;
                string adventureId=fields.Length>4?fields[4]??"":"";
                if(adventureId.Length!=0&&!Digest(adventureId))return;
                string token=fields.Length>5?fields[5]:"";
                if(token==null||token.Length>0&&!Guid.TryParseExact(token,"N",out _))return;
                long after=0;
                if(fields.Length>7&&!long.TryParse(fields[7],NumberStyles.None,CultureInfo.InvariantCulture,out after))return;
                AcceptRecordRequest(message.PlayerId,fields.Length>1?fields[1]:"",requestedHead,preview,adventureId,
                    token,fields.Length>6&&fields[6]=="now",after);return;
            }
            if(!requested.TryGetValue(message.PlayerId,out var reader))return;
            bool terminal=closingDelivery.TryGetValue(message.PlayerId,out var queue)&&queue.Count>0;
            var book=terminal?queue!.Peek().Book:active;if(book==null||(!terminal&&!nativeOrigin))return;
            long head=terminal?queue!.Peek().Head:book.Head;
            if(fields.Length!=5||fields[0]!=book.Header.Adventure||!long.TryParse(fields[2],NumberStyles.None,CultureInfo.InvariantCulture,out var first)||
                !long.TryParse(fields[3],NumberStyles.None,CultureInfo.InvariantCulture,out var through))return;
            string key=ReaderWindow(room.RoomId,room.Generation,fields[0],message.PlayerId,reader.Token);
            if(fields[1]!=key||through<first||through>head||through!=Math.Min(head,first+WindowSize-1)||
                !reader.Delivered.TryGetValue(fields[0],out var prior)||first!=prior+1)return;
            if(!sent.TryGetValue(message.PlayerId,out var pending)||pending.Window!=key||pending.First!=first||pending.Through!=through||
                pending.Terminal!=terminal||pending.Receipt!=fields[4])return;
            if(!terminal&&through<head&&pending.Receipt.EndsWith("/open",StringComparison.Ordinal))return;
            pending.Confirmed=true;reader.Seen=clock.ElapsedMilliseconds;
            Diag.For(log,"records.page.acknowledged")?.Write(("window",key),("member",message.PlayerId),("first",first),("through",through),("terminal",terminal));
            // The active tail remains open for a later checkpoint at the same fact number.
            if(!terminal&&through==head)return;
            sent.Remove(message.PlayerId);
            reader.Delivered[fields[0]]=through;
            if(terminal&&through==head)
            {
                queue!.Dequeue();if(queue.Count==0)closingDelivery.Remove(message.PlayerId);
                retentionDirty=true;
            }
            projectionDirty=true;
        });
        private static IEnumerable<(string Id,string Body)> Decode(IEnumerable<KeyValuePair<string,string?>> fields)
        {
            foreach(var group in fields.GroupBy(p=>p.Key.Split('/').ElementAtOrDefault(2),StringComparer.Ordinal))
            {
                if(string.IsNullOrEmpty(group.Key))continue;
                var parts=group.ToArray();
                if(parts.Select((p,i)=>p.Key.EndsWith("/"+i.ToString("D6",CultureInfo.InvariantCulture),StringComparison.Ordinal)).Any(ok=>!ok))continue;
                yield return(group.Key!,AtomicFileStore.ReadUtf8(Convert.FromBase64String(string.Concat(parts.Select(p=>p.Value)))));
            }
        }
        private static bool Digest(string value)=>value!=null&&value.Length==64&&value.All(Uri.IsHexDigit);
        private static ArchivedCheckpoint FromPublic(RecordBook book,PublicCheckpoint cp)=>new ArchivedCheckpoint{Adventure=cp.Adventure,Battle=cp.Battle,
            Perspective=book.Header.Perspective,Sequence=cp.Sequence,Milliseconds=cp.Milliseconds,Units=cp.Units,NativeBatch=cp.NativeBatch,
            Gaps=cp.MissingState?new[]{RecordGapKind.State,RecordGapKind.Rules}:new[]{RecordGapKind.Rules}};
        private ArchivedCheckpoint? Capture(RecordBook book,ScopeRef scope,string batch="",bool decision=false,bool force=false)
        {
            if(book.Head<1||battleId.Length==0||(!NeedsCheckpoints&&!force))return null;
            if(book.Checkpoints.TryGetValue(book.Head,out var existing))
            {
                if(existing.Battle!=battleId)return null;
                if(decision&&PrivateDetailed&&Authority)CaptureDecision(book,scope,existing);
                return existing;
            }
            long start=performance==null?0:System.Diagnostics.Stopwatch.GetTimestamp();
            ArchivedCheckpoint cp;
            if(!Authority)
            {
                if(!publicPoints.TryGetValue(book.Head,out var projected)||projected.Battle!=battleId||!replicaBattle.Equals(scope))return null;
                cp=FromPublic(book,projected);
            }
            else
            {
                var state=combat.GetCombatSnapshot(scope);
                cp=new ArchivedCheckpoint{Adventure=book.Header.Adventure,Battle=battleId,Perspective=book.Header.Perspective,Sequence=book.Head,Milliseconds=book.LastMilliseconds,NativeBatch=batch};
                if(state.IsSuccess)cp.Units=state.Value.Units.Select(u=>new RecordedUnit{Id=u.InstanceId,Generation=u.Unit.Generation,Name=u.Name,Team=companions.RecordTargetSide(u.Unit,u.Team),
                    Health=u.CurHp,MaximumHealth=u.MaxHp,Shield=u.Defend,Dead=u.Dead,Buffs=Array.AsReadOnly(u.Buffs.Select(b=>new RecordedBuff{Id=b.Id,Level=b.Level}).ToArray())}).ToArray();
                else cp.Gaps=new[]{RecordGapKind.State};
            }
            if(!Authority&&PrivateDetailed)AttachObservedBatch(cp,scope);
            else if(Authority)SetSimulation(cp,null);
            book.PutCheckpoint(cp);projectionDirty|=Authority;
            performance?.Measured("checkpoints",start);
            if(Authority&&PrivateDetailed&&decision)CaptureDecision(book,scope,cp);
            return cp;
        }
        internal void ObserveLocalBatch(string batch)=>Safe(()=>
        {
            if(!PrivateDetailed||Authority||!core.HasLocalPlayer||!battle.HasValue||network.CurrentMembership.LocalMember!=core.LocalPlayer.Id)return;
            var key=(battle.Value,core.LocalPlayer.Id,batch);
            if(localBatches.ContainsKey(key))return;
            var state=snapshots.CaptureBattle(battle.Value,core.LocalPlayer);
            if(!state.IsSuccess)return;
            if(localBatches.Count>=128)localBatches.Remove(localBatches.Keys.First());
            localBatches[key]=state.Value;
        });
        private void AttachObservedBatch(ArchivedCheckpoint cp,ScopeRef scope)
        {
            var key=(scope,cp.Perspective,cp.NativeBatch);
            if(!Digest(cp.NativeBatch)||!localBatches.TryGetValue(key,out var snapshot))return;
            // Require the two views of the exact native batch to agree about every public unit and Buff.
            if(!SamePublicState(cp,snapshot))return;
            SetSimulation(cp,snapshot);localBatches.Remove(key);
        }
        private static void SetSimulation(ArchivedCheckpoint cp,BattleSnapshot? snapshot)
        {
            var gaps=new HashSet<RecordGapKind>(cp.Gaps);
            if(snapshot!=null)
            {
                cp.Simulation=RecordedSimulation.Save(snapshot);gaps.Remove(RecordGapKind.Rules);
                if(snapshot.Boundary is Aura.Core.Simulation.BattleRules r&&
                    (r.Cards.Values.Any(c=>!string.IsNullOrEmpty(c.Gap))||r.Units.Values.Any(u=>!string.IsNullOrEmpty(u.Gap))||
                     snapshot.Units.Any(u=>!u.SelectableByCard.HasValue)))gaps.Add(RecordGapKind.Rules);
            }
            else gaps.Add(RecordGapKind.Rules);
            cp.Gaps=gaps.OrderBy(k=>k).ToArray();
        }
    }
}
