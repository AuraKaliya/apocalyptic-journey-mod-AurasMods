using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Core.Api.Simulation;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;

namespace Aura.Core.Records
{
    internal sealed partial class AdventureRecordService
    {
        private sealed class Observer : IDisposable
        {
            internal readonly SessionAccess Access;
            internal readonly string Adventure,Owner;
            internal readonly string? TemporaryId;
            internal readonly Action<RecordFact> Listener;
            internal long Through,Last;
            private AdventureRecordService? service;
            internal Observer(AdventureRecordService service,SessionAccess access,string adventure,string owner,long after,long through,Action<RecordFact> listener,string? temporaryId)
            {this.service=service;Access=access;Adventure=adventure;Owner=owner;Last=after;Through=through;Listener=listener;TemporaryId=temporaryId;}
            public void Dispose()
            {
                if(service==null)return;
                service.observers.Remove(this);Access.RemoveCleanup(Dispose);service=null;
            }
            internal void Deliver(RecordFact fact)
            {
                if(service==null||fact.Sequence<=Last||fact.Sequence>Through)return;
                if(!Access.HasLocalPlayer||Access.LocalPlayer.Id!=Owner||!Access.IsActive||
                    TemporaryId!=null&&TemporaryId!=service.temporaryId){Dispose();return;}
                Last=fact.Sequence;
                try{using(ExecutionGuard.Restrict(Access))Listener(fact);}
                catch(Exception ex){Diag.For(service?.log, "records.listener-failed")?.Write(("provider", Access.Provider.Value), ("reason", ex.GetBaseException()));}
            }
        }
        private void Notify(RecordBook book,RecordFact fact)
        {
            if(temporaryWindow?.Source==book&&!temporaryWindow.Append(fact))temporaryWindow=null;
            if(observers.Count==0)return;
            foreach(var o in observers.ToArray())
            {
                if(o.Owner!=book.Header.Perspective)continue;
                if(o.TemporaryId!=null)
                {
                    if(o.TemporaryId==temporaryId&&book==temporaryBook&&fact.BattleId==battleId&&
                        TemporaryRead().Facts.ContainsKey(fact.Sequence))o.Deliver(fact);
                }
                else if(o.Adventure==book.Header.Adventure&&book!=temporaryBook&&captureEnabled)o.Deliver(fact);
            }
        }
        private void ReplayTemporaryEvents()
        {
            // A guest can subscribe before the host identifies the battle or sends the first page.
            if(!temporaryGuest||temporaryBook==null||battleId.Length==0)return;
            foreach(var o in observers.Where(o=>o.TemporaryId==temporaryId).ToArray())
                foreach(var row in TemporaryRead().Facts.Values.ToArray())o.Deliver(row.Fact);
        }
        private sealed partial class Api : IRecordApi,IBattleInteractionHistory
        {
            private readonly AdventureRecordService service;
            private readonly SessionAccess access;
            internal Api(AdventureRecordService service,SessionAccess access){this.service=service;this.access=access;}
            private Result<T> Query<T>(Func<string,T> read,bool control=false)
            {
                var health=control?access.CheckControl():access.CheckRead(access.Runtime);
                if(!health.IsSuccess)return Result<T>.Failure(health.Error);
                if(!access.HasLocalPlayer)return Result<T>.Failure(CoreErrorCode.NotAuthorized,"No local archive perspective has been authenticated.");
                try{return Result<T>.Success(read(access.LocalPlayer.Id));}
                catch(ArgumentException ex){return Result<T>.Failure(CoreErrorCode.InvalidInput,ex.Message);}
                catch(FileNotFoundException ex){return Result<T>.Failure(CoreErrorCode.SourceUnavailable,ex.Message);}
                catch(DirectoryNotFoundException ex){return Result<T>.Failure(CoreErrorCode.SourceUnavailable,ex.Message);}
                catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is JsonException||ex is UnauthorizedAccessException||ex is OverflowException||ex is InvalidOperationException)
                {return Result<T>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
            }
            private Result<Unit> Perspective(ScopeRef scope,OwnerRef requested)
            {
                var health=access.CheckRead(scope);
                if(!health.IsSuccess)return health;
                if(!access.HasLocalPlayer||!requested.Equals(access.LocalPlayer))return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Only the local player's authenticated perspective can be archived.");
                return Result<Unit>.Success(Unit.Value);
            }
            public Result<IReadOnlyList<RecordInfo>> ListRecords()=>Query(owner=>service.store.List(owner));
            public Result<RecordInfo> ReadCurrentRecord(ScopeRef scope,OwnerRef perspective)
            {
                var health=Perspective(scope,perspective);if(!health.IsSuccess)return Result<RecordInfo>.Failure(health.Error);
                return Query(owner=>
                {
                    var info=service.ReadCurrentRecordCore(scope,owner);
                    if(!info.Temporary&&scope.Kind==ScopeKind.Battle&&scope.Equals(service.battle)&&service.battleId.Length>0)
                    {
                        info.CurrentBattle=service.battleId;
                        var last=service.active?.LatestRound;
                        if(last?.BattleId==info.CurrentBattle)info.CurrentRound=last.RoundId??"";
                    }
                    return info;
                });
            }
            public Result<RecordInfo> BeginTemporaryDpt(ScopeRef battle,OwnerRef perspective)
            {
                var health=Perspective(battle,perspective);if(!health.IsSuccess)return Result<RecordInfo>.Failure(health.Error);
                return Query(owner=>service.BeginTemporaryDptCore(battle,owner),true);
            }
            public Result<Unit> EndTemporaryDpt(ScopeRef battle,OwnerRef perspective)
            {
                var health=Perspective(battle,perspective);if(!health.IsSuccess)return Result<Unit>.Failure(health.Error);
                return Query(owner=>service.EndTemporaryDptCore(battle,owner),true);
            }
            public Result<RecordInfo> SealRecording(string recordId)=>Query(owner=>
            {
                var view=service.store.Resolve(owner,recordId);
                if(view.Info.Sealed)return view.Info;
                if(service.IsTemporaryRecord(view.Book)||!view.Book.HasArchive)throw new InvalidOperationException("临时或尚未写入本机的记录不能封存。");
                if(view.Book.HasPendingWrites||!view.Book.PersistWrites)throw new InvalidOperationException("记录仍有未写入内容，暂时不能封存。");
                service.FreezeJourneyClock(view.Book);
                var sealedInfo=service.store.Seal(view.Book,view.Info.LastSequence);
                service.retentionDirty=true;
                return sealedInfo;
            },true);
            public Result<IReadOnlyList<RecordFact>> QueryRecords(string recordId,long afterSequence,int limit=128)=>Query<IReadOnlyList<RecordFact>>(owner=>
            {
                if(afterSequence<0||limit<1||limit>512)throw new ArgumentException("A nonnegative cursor and a page of 1 to 512 facts are required.");
                var view=ResolveRead(owner,recordId);
                return Array.AsReadOnly(view.Book.Facts.Where(p=>p.Key>afterSequence&&p.Key<=view.Info.LastSequence).Take(limit).Select(p=>p.Value.Fact).ToArray());
            });
            public Result<RecordCheckpoint> CaptureSnapshot(ScopeRef battle,OwnerRef perspective)
            {
                var health=Perspective(battle,perspective);if(!health.IsSuccess)return Result<RecordCheckpoint>.Failure(health.Error);
                if(!battle.Equals(service.battle)||battle.Kind!=ScopeKind.Battle)return Result<RecordCheckpoint>.Failure(CoreErrorCode.ScopeClosed,"The battle for this checkpoint has closed.");
                return Query(owner=>
                {
                    var book=service.active;
                    if(!service.captureEnabled||service.temporaryCapture||book==null||book.Header.Perspective!=owner||service.battleId.Length==0)
                        throw new FileNotFoundException("当前没有可用的个人战斗快照。");
                    var cp=service.Capture(book,battle,decision:true,force:true);
                    if(cp==null)throw new FileNotFoundException("The public state has not reached the local battle yet.");
                    return service.Materialize(book,book.Header.Adventure,cp);
                },true);
            }
            public Result<IReadOnlyList<RecordObservation>> ReadBattleInteractions(string recordId,string battleId,long throughSequence)
                =>Query<IReadOnlyList<RecordObservation>>(owner=>
                {
                    if(string.IsNullOrWhiteSpace(battleId)||throughSequence<0)throw new ArgumentException("Invalid battle or record position.");
                    var view=ResolveRead(owner,recordId);long end=Math.Min(throughSequence,view.Info.LastSequence);
                    return Array.AsReadOnly(view.Book.Observations.Values.Where(o=>o.Player==owner&&o.BattleId==battleId&&o.AfterSequence<=end&&
                        o.Kind is RecordObservationKind.CompanionChange or RecordObservationKind.ShieldClaim or RecordObservationKind.CardSelection)
                        .OrderByDescending(o=>o.AfterSequence).ThenByDescending(o=>o.ObservedUtc,StringComparer.Ordinal).ToArray());
                });
            public Result<IReadOnlyList<RecordObservation>> GetLocalObservations(string recordId,long fromSequence,long throughSequence)=>Query<IReadOnlyList<RecordObservation>>(owner=>
            {
                if(fromSequence<0||throughSequence<fromSequence)throw new ArgumentException("Invalid local observation interval.");
                var view=ResolveRead(owner,recordId);long end=Math.Min(throughSequence,view.Info.LastSequence);
                return Array.AsReadOnly(view.Book.Observations.Values.Where(o=>o.Player==owner&&o.AfterSequence>=fromSequence&&o.AfterSequence<=end)
                    .OrderBy(o=>o.AfterSequence).ThenBy(o=>o.ObservedUtc,StringComparer.Ordinal).ToArray());
            });
            public Result<RecordCheckpoint> GetCheckpoint(string recordId,long atOrBeforeSequence)=>Query(owner=>
            {
                if(atOrBeforeSequence<1)throw new ArgumentException("A positive checkpoint position is required.");
                var view=ResolveRead(owner,recordId);
                var cp=view.Book.Checkpoints.Values.LastOrDefault(c=>c.Sequence<=atOrBeforeSequence&&c.Sequence<=view.Info.LastSequence);
                if(cp==null)throw new FileNotFoundException("There is no checkpoint at or before this sequence.");
                return service.Materialize(view.Book,recordId,cp);
            });
            public Result<RecordCoverage> GetCoverage(string recordId)=>Query(owner=>
            {var view=ResolveRead(owner,recordId);return ContributionStatistics.Coverage(view.Book,view.Info.LastSequence);});
            public Result<RecordResources> GetResources(string recordId,long sequence)=>Query(owner=>
            {
                var view=ResolveRead(owner,recordId);
                if(sequence<1||sequence>view.Info.LastSequence||!view.Book.Facts.TryGetValue(sequence,out var entry))throw new FileNotFoundException("The requested resource position has no accessible original fact.");
                return view.Book.ReadResources(entry.Fact.Resources);
            });
            public Result<ContributionSummary> QueryContributions(string recordId,ContributionRange range,ContributionGroup group=ContributionGroup.Player)=>Query(owner=>
                Totals(owner,recordId,range,group,false));
            private ContributionSummary Totals(string owner,string id,ContributionRange range,ContributionGroup group,bool compact)
            {
                if(range==null)throw new ArgumentNullException(nameof(range));
                var view=ResolveRead(owner,id);
                if(view.Info.Temporary)
                {
                    if(!string.IsNullOrEmpty(range.BattleId)&&range.BattleId!=service.battleId)
                        throw new ArgumentException("临时统计只覆盖当前战斗。");
                    range=new ContributionRange(service.battleId,range.RoundId,range.FromSequence,range.ThroughSequence,range.Team);
                }
                return ContributionStatistics.Query(view.Book,view.Info.LastSequence,range,group,compact);
            }
            public Result<IDisposable> SubscribeEvents(string recordId,long afterSequence,Action<RecordFact> listener)=>Query<IDisposable>(owner=>
            {
                if(afterSequence<0||listener==null)throw new ArgumentException("A nonnegative cursor and callback are required.");
                var view=ResolveRead(owner,recordId);
                var observer=new Observer(service,access,view.Book.Header.Adventure,owner,afterSequence,view.Info.Sealed?view.Info.LastSequence:long.MaxValue,
                    listener,view.Info.Temporary?recordId:null);
                if(!view.Info.Sealed){service.observers.Add(observer);access.OnClose(observer.Dispose);}
                foreach(var value in view.Book.Facts.Values.ToArray())observer.Deliver(value.Fact);
                if(view.Info.Sealed)observer.Dispose();
                return observer;
            });
            private (RecordBook Book,RecordInfo Info) ResolveRead(string owner,string recordId)
            {
                if(service.temporaryCapture&&recordId==service.temporaryId)
                {
                    var book=service.TemporaryRead();
                    if(book.Header.Perspective!=owner)throw new FileNotFoundException("临时记录属于其他玩家。");
                    return(book,service.TemporaryInfo());
                }
                return service.ResolveForRead(owner,recordId);
            }
        }
        private RecordCheckpoint Materialize(RecordBook book,string id,ArchivedCheckpoint cp)
        {
            cp=book.WithDecision(cp);
            var gaps=new HashSet<RecordGapKind>(cp.Gaps);
            BattleSnapshot? privateState=null;
            if(cp.Simulation!=null)
            {
                if(native==null||book.Header.RulesVersion!=native.RulesVersion)gaps.Add(RecordGapKind.Rules);
                else
                {
                    try{privateState=RecordedSimulation.Restore(cp.Simulation,book.Header.Perspective,simulation);}
                    catch(Exception ex){gaps.Add(RecordGapKind.Rules);Diag.For(log, "records.checkpoint-rules-unavailable")?.Write(("sequence", cp.Sequence), ("reason", ex.GetBaseException()));}
                }
                if(privateState!=null&&privateState.Units.Any(u=>!u.SelectableByCard.HasValue))gaps.Add(RecordGapKind.Rules);
            }
            return new RecordCheckpoint(id,cp.Battle,cp.Sequence,cp.Milliseconds,RecordJson.Key(RecordJson.Encode(cp)),
                Array.AsReadOnly(cp.Units),privateState,Array.AsReadOnly(gaps.OrderBy(k=>k).ToArray()));
        }
    }
}
