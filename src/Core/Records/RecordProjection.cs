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
            public string Window="";
            public long ContentRevision,Head,First,Through,Milliseconds;
            public uint Visible,Checkpoints;
            public bool Terminal;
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
        private string replicaRoom="",replicaHost="",projectedBattle="",projectedArchive="";
        private ScopeRef? replicaBattle;
        private bool nativeOrigin;
        private const int WindowSize=32;
        private readonly Dictionary<string,long> acknowledged=new Dictionary<string,long>(StringComparer.Ordinal);
        private readonly Dictionary<string,Queue<(RecordBook Book,long Head)>> closingDelivery=new Dictionary<string,Queue<(RecordBook,long)>>(StringComparer.Ordinal);
        private long windowGeneration;
        private string windowRoom="";
        private ProjectedHeader? currentPage,pendingAck;
        private long nextAck;
        private void MemberChanged(NetworkMembership current)
        {
            if(windowRoom!=current.RoomId||windowGeneration!=current.Generation)
            {acknowledged.Clear();closingDelivery.Clear();localBatches.Clear();ClearTransfers();currentPage=null;pendingAck=null;windowRoom=current.RoomId;windowGeneration=current.Generation;}
            bool wasRemote=replicaRoom.Length!=0;
            if(current.Connected&&!current.IsHost&&current.RoomId==replicaRoom&&current.HostMember==replicaHost)return;
            if(!wasRemote&&!current.Connected)return;
            if(wasRemote||current.Connected&&!current.IsHost)
            {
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
            foreach(var id in room.Members.Where(id=>id!=room.LocalMember))
            {
                if(!closingDelivery.TryGetValue(id,out var queue))closingDelivery[id]=queue=new Queue<(RecordBook,long)>();
                if(!queue.Contains((book,book.Head)))queue.Enqueue((book,book.Head));
            }
        }
        private IReadOnlyDictionary<string,string> Project(ScopeRef scope,string recipient)
        {
            var result=new Dictionary<string,string>(StringComparer.Ordinal);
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
            string window=RecordJson.Key(windowRoom,windowGeneration.ToString(CultureInfo.InvariantCulture),h.Adventure,recipient);
            long first=acknowledged.TryGetValue(window,out long done)?done+1:1;
            long head=terminal?closingDelivery[recipient].Peek().Head:book.Head;
            long through=Math.Min(head,first+WindowSize-1);
            var header=new ProjectedHeader{Adventure=h.Adventure,GameBuild=h.GameBuild,CoreVersion=h.CoreVersion,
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
                    catch(Exception ex){log("event=records.resource-manifest-unavailable digest="+manifest+" reason="+ex.GetBaseException().Message);}
                }
                if(book.Checkpoints.TryGetValue(position,out var cp))
                {
                    header.Checkpoints|=flag;
                    Field("c/"+h.Adventure+"/"+seq,()=>RecordJson.Encode(new PublicCheckpoint{Adventure=h.Adventure,Battle=cp.Battle,Sequence=cp.Sequence,
                        Milliseconds=cp.Milliseconds,Units=cp.Units,NativeBatch=cp.NativeBatch,MissingState=cp.Gaps.Contains(RecordGapKind.State)}));
                }
            }
            result["archive"]=RecordJson.Encode(header);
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
            if(scope.Kind==ScopeKind.Battle)
            {
                if(fields.TryGetValue("battle",out var owner)&&owner!=null)
                {
                    var ids=RecordJson.Decode<string[]>(owner);
                    if(ids.Length!=2||!Digest(ids[0])||string.IsNullOrEmpty(ids[1]))return;
                    projectedArchive=ids[0];projectedBattle=ids[1];replicaBattle=scope;
                    if(active?.Header.Adventure==projectedArchive&&scope.Equals(battle)){battleId=projectedBattle;checkpointDue=true;}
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
                    h.Window!=RecordJson.Key(m.RoomId,m.Generation.ToString(CultureInfo.InvariantCulture),h.Adventure,m.LocalMember))return;
                if(replicaArchive?.Header.Adventure!=h.Adventure||currentPage==null||h.Head>currentPage.Head)
                {
                    if(replicaArchive?.Header.Adventure!=h.Adventure)publicPoints.Clear();
                    originMilliseconds=h.Milliseconds;originTick=clock.ElapsedMilliseconds;
                }
                var proposal=new ArchiveHeader{Adventure=h.Adventure,Perspective=m.LocalMember,Name="联机冒险 "+h.Adventure.Substring(0,8),
                    GameBuild=h.GameBuild,CoreVersion=h.CoreVersion,RulesVersion=h.RulesVersion,ContentRevision=h.ContentRevision,UpdatedUtc=h.UpdatedUtc};
                replicaArchive=store.Open(proposal,true);head=h.Head;currentPage=h;pendingAck=null;
            }
            var book=replicaArchive;if(book==null)return;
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
                if(!long.TryParse(pair.Id,NumberStyles.None,CultureInfo.InvariantCulture,out var seq)||f.Sequence!=seq||f.AdventureId!=book.Header.Adventure||f.Sequence>head)continue;
                if(book.Put(new ArchivedFact{Fact=f,Audience=new[]{m.LocalMember}}))Notify(book,f);
            }
            book.Advertise(head);
            foreach(var pair in Decode(points))
            {
                var cp=RecordJson.Decode<PublicCheckpoint>(pair.Body);
                if(!long.TryParse(pair.Id,NumberStyles.None,CultureInfo.InvariantCulture,out var seq)||cp.Sequence!=seq||cp.Adventure!=book.Header.Adventure||cp.Sequence>head||!book.Facts.ContainsKey(cp.Sequence))continue;
                publicPoints[cp.Sequence]=cp;
                if(book.Checkpoints.ContainsKey(cp.Sequence))continue;
                var local=FromPublic(book,cp);
                if(active==book&&battle.HasValue&&battle.Equals(replicaBattle)&&battleId==cp.Battle)
                    AttachObservedBatch(local,battle.Value);
                book.PutCheckpoint(local);
            }
            var page=currentPage;
            if(page!=null&&page.Through>=page.First&&(page.Through<page.Head||page.Terminal)&&page.Adventure==book.Header.Adventure)
            {
                // Acknowledge only immutable originals and all advertised checkpoints actually recovered on this peer.
                for(int i=0;i<=page.Through-page.First;i++)
                {
                    uint flag=1u<<i;long seq=page.First+i;
                    if((page.Visible&flag)!=0&&!book.Facts.ContainsKey(seq)||(page.Checkpoints&flag)!=0&&!book.Checkpoints.ContainsKey(seq))return;
                }
                pendingAck=page;nextAck=0;
            }
        });
        private void SendPageAck()
        {
            if(pendingAck==null||clock.ElapsedMilliseconds<nextAck)return;
            var room=network.CurrentMembership;if(!room.Connected||room.IsHost)return;
            nextAck=clock.ElapsedMilliseconds+1000;
            network.SendRecordWindow(room.HostMember,RecordJson.Encode(new[]{pendingAck.Adventure,pendingAck.Window,pendingAck.First.ToString(CultureInfo.InvariantCulture),
                pendingAck.Through.ToString(CultureInfo.InvariantCulture)}));
        }
        private void ReceiveWindowAck(NetworkPeerMessage message)=>Safe(()=>
        {
            var room=network.CurrentMembership;
            if(!room.Connected||!room.IsHost||message.IsFromHost||room.RoomId!=message.RoomId||room.Generation!=message.Generation)return;
            var fields=RecordJson.Decode<string[]>(message.Payload);
            if(fields.Length>0&&fields[0]=="role-proof.v1"){AcceptClaim(fields,message.PlayerId);return;}
            bool terminal=closingDelivery.TryGetValue(message.PlayerId,out var queue)&&queue.Count>0;
            var book=terminal?queue!.Peek().Book:active;if(book==null||(!terminal&&!nativeOrigin))return;
            long head=terminal?queue!.Peek().Head:book.Head;
            if(fields.Length!=4||fields[0]!=book.Header.Adventure||!long.TryParse(fields[2],NumberStyles.None,CultureInfo.InvariantCulture,out var first)||
                !long.TryParse(fields[3],NumberStyles.None,CultureInfo.InvariantCulture,out var through))return;
            string key=RecordJson.Key(room.RoomId,room.Generation.ToString(CultureInfo.InvariantCulture),fields[0],message.PlayerId);
            if(fields[1]!=key||through<first||through>head||through!=Math.Min(head,first+WindowSize-1)||
                !terminal&&through==head||first!=(acknowledged.TryGetValue(key,out var prior)?prior+1:1))return;
            acknowledged[key]=through;
            if(terminal&&through==head)
            {
                queue!.Dequeue();if(queue.Count==0)closingDelivery.Remove(message.PlayerId);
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
        private ArchivedCheckpoint? Capture(RecordBook book,ScopeRef scope,string batch="")
        {
            if(book.Head<1||battleId.Length==0)return null;
            if(book.Checkpoints.TryGetValue(book.Head,out var existing))return existing.Battle==battleId?existing:null;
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
            if(Authority)
            {
                var result=snapshots.CaptureBattle(scope,core.LocalPlayer);
                SetSimulation(cp,result.IsSuccess?result.Value:null);
            }
            else AttachObservedBatch(cp,scope);
            book.PutCheckpoint(cp);projectionDirty|=Authority;return cp;
        }
        internal void ObserveLocalBatch(string batch)=>Safe(()=>
        {
            if(Authority||!core.HasLocalPlayer||!battle.HasValue||network.CurrentMembership.LocalMember!=core.LocalPlayer.Id)return;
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
            if(cp.Units.Length!=snapshot.Units.Count||cp.Units.Any(u=>!snapshot.Units.Any(v=>v.InstanceId==u.Id&&v.Health==u.Health&&
                v.MaxHealth==u.MaximumHealth&&v.Shield==u.Shield&&v.Buffs.Count==u.Buffs.Count&&
                u.Buffs.All(b=>v.Buffs.Any(w=>w.Id==b.Id&&w.Stacks==b.Level)))))return;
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
