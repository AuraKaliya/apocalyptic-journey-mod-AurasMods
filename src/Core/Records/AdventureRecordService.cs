#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Core.Api.Simulation;
using Aura.Core.Combat.Effects;
using Aura.Core.Combat.Cards;
using Aura.Core.Companions;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.Simulation;
using Aura.Core.State.Random;

namespace Aura.Core.Records
{
    internal sealed partial class AdventureRecordService
    {
        private readonly ScopeCatalog scopes;
        private readonly SessionAccess core;
        private readonly CombatEffectsService effects;
        private readonly CombatCardService cards;
        private readonly ICombatEffectsApi combat;
        private readonly CompanionProjectionService companions;
        private readonly SimulationService simulation;
        private readonly ISimulationApi snapshots;
        private readonly NetworkActionService network;
        private readonly RandomStreams random;
        private readonly Func<long> contentRevision;
        private readonly Func<PublishedResourceManifest> effectiveResources;
        private readonly Action<string> log;
        private readonly RecordStore store;
        private readonly Stopwatch clock=Stopwatch.StartNew();
        private readonly Dictionary<CombatSettlement,RecordFact> begun=new Dictionary<CombatSettlement,RecordFact>();
        private readonly Dictionary<(string Operation,string Unit,long Generation),RecordFact> actionOrigins=new Dictionary<(string,string,long),RecordFact>();
        private readonly List<Observer> observers=new List<Observer>();
        private readonly IDisposable projection;
        private NativeRecordHooks? native;
        private NativeRecordMedia? media;
        private NativeRecordTransfers? transfers;
        private RecordBook? active;
        private ScopeRef? adventure,battle;
        private string battleId="",currentRound="";
        private bool openingKnown,closed,projectionDirty,checkpointDue;
        private long originMilliseconds,originTick,lastProjectionTick;
        private string? interrupted;
        private int? lastMapLevel;
        private long manifestRevision=-1;
        private string manifest="";

        internal AdventureRecordService(ScopeCatalog scopes,SessionAccess core,CombatEffectsService effects,CombatCardService cards,CompanionProjectionService companions,
            SimulationService simulation,NetworkActionService network,RandomStreams random,Func<PublishedResourceManifest> effectiveResources,string dataRoot,Func<long> contentRevision,Action<string> log)
        {
            this.scopes=scopes;this.core=core;this.effects=effects;this.cards=cards;this.simulation=simulation;this.network=network;
            this.contentRevision=contentRevision;this.effectiveResources=effectiveResources;this.log=log;this.random=random;store=new RecordStore(dataRoot,log);
            combat=effects.Bind(core);this.companions=companions;snapshots=simulation.Bind(core);
            scopes.Changed+=ScopeChanged;
            effects.RecordInput+=EffectStarted;effects.RecordOutcome+=EffectFinished;
            effects.RecordAction+=ObserveAction;cards.RecordPayment+=ObservePayment;cards.RecordDenial+=ObserveDenial;
            cards.RecordPhysicalPlay+=ObservePhysicalPlay;
            random.Committed+=ObserveRandom;
            companions.OriginalRecordSlot+=CaptureSlot;
            projection=network.RegisterMemberProjection("Records.Adventure",Project,Receive,ReportPageDelivery);
            network.Ticked+=Tick;network.MembershipChanged+=MemberChanged;network.RecordWindowReceived+=ReceiveWindowAck;
            MemberChanged(network.CurrentMembership);
        }
        internal IRecordApi Bind(SessionAccess session)=>new Api(this,session);
        internal void AttachNative()
        {
            if(native!=null||closed)return;
            store.BeginRecording();
            native=new NativeRecordHooks(this,log);
            ObservePreferences();captureChangeDue=false;captureApplied=captureEnabled;
            EnsureHeavyHooks();
            Safe(()=>{
                var a=Single(ScopeKind.Adventure);if(a.HasValue)OpenAdventure(a.Value);
                var b=Single(ScopeKind.Battle);if(b.HasValue)OpenBattle(b.Value,false);
            });
        }
        internal void Close()
        {
            if(closed)return;
            Safe(()=>{if(battle.HasValue)CloseBattle(battle.Value);if(adventure.HasValue)CloseAdventure(adventure.Value);});
            EndTemporaryInternal(null);
            ReleaseScene();
            recordPreferences?.Dispose();recordPreferences=null;
            journeyHooks?.Dispose();journeyHooks=null;CloseJourney();
            ReleaseInteractions();closed=true;transfers?.Dispose();transfers=null;companions.OriginalRecordSlot-=CaptureSlot;ClearTransfers();
            media?.Dispose();media=null;native?.Dispose();native=null;scopes.Changed-=ScopeChanged;network.Ticked-=Tick;network.MembershipChanged-=MemberChanged;
            network.RecordWindowReceived-=ReceiveWindowAck;projection.Dispose();
            effects.RecordInput-=EffectStarted;effects.RecordOutcome-=EffectFinished;
            effects.RecordAction-=ObserveAction;cards.RecordPayment-=ObservePayment;cards.RecordDenial-=ObserveDenial;
            cards.RecordPhysicalPlay-=ObservePhysicalPlay;
            random.Committed-=ObserveRandom;
            try{store.Close();}catch(Exception ex){Diag.For(log, "records.shutdown-failed")?.Write(("reason", ex));}
            foreach(var observer in observers.ToArray())observer.Dispose();begun.Clear();
        }
        private ScopeRef? Single(ScopeKind kind){var items=scopes.OfKind(kind);return items.Count==1?items[0]:(ScopeRef?)null;}
        private bool Authority=>network.CurrentMembership.Connected?network.CurrentMembership.IsHost:core.IsAuthority&&native?.Remote!=true;
        private void Safe(Action action)
        {
            if(closed)return;
            try{action();}
            catch(Exception ex){interrupted="Observation failed ("+ex.GetBaseException().GetType().Name+").";Diag.For(log, "records.observation-failed")?.Write(("reason", ex.GetBaseException()));}
        }
        private void ScopeChanged(ScopeChange change)=>Safe(()=>
        {
            if(native==null)return;
            if(change.Scope.Kind==ScopeKind.Adventure)
            {
                if(change.Kind==ScopeChangeKind.Opened){if(!adventure.HasValue||!adventure.Value.Equals(change.Scope))adventureCaptureAtOpen=ShouldCapture;OpenAdventure(change.Scope);}
                else CloseAdventure(change.Scope);
            }
            if(change.Scope.Kind==ScopeKind.Battle)
            {
                if(change.Kind==ScopeChangeKind.Opened){if(!battle.HasValue||!battle.Value.Equals(change.Scope))battleCaptureAtOpen=ShouldCapture;OpenBattle(change.Scope,native.StartWasObserved);}
                else CloseBattle(change.Scope);
            }
        });
        private void OpenAdventure(ScopeRef scope)
        {
            if(adventure.HasValue&&adventure.Value.Equals(scope)&&active!=null&&active.Header.Perspective==core.LocalPlayer.Id)return;
            bool freshScope=!adventure.HasValue||!adventure.Value.Equals(scope);
            if(freshScope)adventureCaptureAtOpen=ShouldCapture;
            adventure=scope;
            if(!Authority){if(currentPage?.Terminal!=true&&replicaArchive?.Header.Perspective==core.LocalPlayer.Id){active=replicaArchive;nativeOrigin=false;
                if(battle.HasValue&&battle.Equals(replicaBattle)&&active.Header.Adventure==projectedArchive){battleId=projectedBattle;FlushInteractions();}}return;}
            if(IsolatedPreview)return;
            if(!core.HasLocalPlayer||native==null)return;
            if(!ShouldCapture){nativeOrigin=false;return;}
            var save=native.SaveIdentity(core.LocalPlayer.Id);if(save==null)return;
            if(active!=null&&active.Header.Adventure==save.Value.Id&&active.Header.Perspective==core.LocalPlayer.Id)
            {
                nativeOrigin=true;
                if(captureEnabled&&!active.PersistWrites)
                {
                    store.Attach(active);
                    if(!battleCaptureAtOpen)detail=CurrentDetail();
                    AppendSwitchGap(RecordGapKind.State,"记录已开启；此前区间仅按联机需要采集公共事实，未采集私人视角。");
                }
                return;
            }
            if(active!=null)
            {
                if(!active.HasArchive)active=null;
                else{store.Writer?.Flush();active=null;}
            }
            var header=new ArchiveHeader{Adventure=save.Value.Id,Perspective=core.LocalPlayer.Id,Name=save.Value.Name,
                Mode=NativeRecordHooks.ModeTitle(),Role=NativeRecordHooks.OwnCareer,
                GameBuild=native.GameBuild,CoreVersion=typeof(AdventureRecordService).Assembly.GetName().Version!.ToString(),RulesVersion=native.RulesVersion,
                ContentRevision=contentRevision(),UpdatedUtc=RecordJson.Stamp()};
            RecordBook book;
            if(captureEnabled)book=store.Open(header,true);
            else
            {
                book=store.TryOpen(header)??store.OpenMemory(header);
                book.BeginRelay();
                long requestedHead=RequestedHead(header.Adventure);
                if(requestedHead>book.Head)book.Advertise(requestedHead);
            }
            active=book;nativeOrigin=true;originMilliseconds=active.LastMilliseconds;originTick=clock.ElapsedMilliseconds;lastMapLevel=null;manifestRevision=-1;manifest="";
            detail=captureEnabled&&!temporaryCapture?CurrentDetail():RecordDetailLevel.Basic;
            var last=active.Facts.Values.LastOrDefault()?.Fact;
            var entry=Fact(last==null?RecordEventKind.AdventureOpened:RecordEventKind.AdventureResumed,"adventure/"+scope.InstanceId,"open");
            bool late=!adventureCaptureAtOpen;
            if(last!=null&&last.Kind!=RecordEventKind.AdventureClosed)
            {entry.Gap=RecordGapKind.State;entry.Detail="Previous process ended without an observed adventure closure.";}
            else if(late)
            {entry.Gap=RecordGapKind.State;entry.Detail="记录在冒险中途开启，之前区间未采集。";}
            Append(entry);
            EnsureHeavyHooks();
        }
        private void CloseAdventure(ScopeRef scope)
        {
            if(!adventure.HasValue||!adventure.Value.Equals(scope))return;
            ReleaseScene();
            StopJourney(true);
            if(temporaryCapture)EndTemporaryInternal(null);
            if(Authority&&nativeOrigin&&active!=null)
            {
                // Finish an existing archive even when the user paused recording. A relay alone never creates one.
                if(active.HasArchive&&!active.PersistWrites)store.Attach(active);
                Append(Fact(RecordEventKind.AdventureClosed,"adventure/"+scope.InstanceId,"close"));
                DeliverClosure(active);FlushProjection();
                if(active.HasRelayFacts&&active.HasArchive){active.Fence();store.Evict(active);}
            }
            store.Writer?.Flush();active?.CheckStorage(log);
            if(active!=null&&!active.PersistWrites)
            {
                if(active.HasArchive&&active.HasPendingWrites)store.Evict(active);
                if(!active.HasArchive)active=null;
            }
            active=null;adventure=null;battle=null;battleId="";currentRound="";lastMapLevel=null;begun.Clear();actionOrigins.Clear();wireCache.Clear();nativeOrigin=false;
            adventureCaptureAtOpen=false;battleCaptureAtOpen=false;retentionDirty=true;
            EnsureHeavyHooks();
        }
        private void OpenBattle(ScopeRef scope,bool observedStart)
        {
            using var timing=Diag.Time(log,"battle.open.records");
            bool freshScope=!battle.HasValue||!battle.Value.Equals(scope);
            if(freshScope)battleCaptureAtOpen=ShouldCapture;
            if(battle.HasValue&&battle.Value.Equals(scope)&&battleId.Length>0)return;
            BeginScene();battle=scope;currentRound="";openingKnown=observedStart;checkpointDue=true;
            Diag.For(log,"records.battle-started")?.Write(("scope",scope.InstanceId),("scopeKind",ScopeKind.Battle),
                ("battle",scope.InstanceId),("observedStart",observedStart),("detailLevel",detail),("authority",Authority));
            if(IsolatedPreview)return;
            if(!Authority){if(active?.Header.Adventure==projectedArchive&&scope.Equals(replicaBattle))battleId=projectedBattle;FlushInteractions();return;}
            if(active==null&&adventure.HasValue&&ShouldCapture)OpenAdventure(adventure.Value);
            if(active==null||!ShouldCapture)return;
            battleId=scope.InstanceId;
            var fact=Fact(RecordEventKind.BattleOpened,"battle/"+battleId,"open");
            fact.Detail=native?.Level??"";
            bool late=!battleCaptureAtOpen;
            if(!observedStart||late)
            {
                fact.Gap=RecordGapKind.RoundStart;
                fact.Detail=(late?"记录在战斗中途开启，之前区间未采集。":"Initial round evidence unavailable.")+" "+fact.Detail;
            }
            Append(fact);
            FlushInteractions();
        }
        private void CloseBattle(ScopeRef scope)
        {
            if(!battle.HasValue||!battle.Value.Equals(scope))return;
            ReleaseScene();
            ResolveTransfers();ClearTransfers();
            foreach(var key in localBatches.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())localBatches.Remove(key);
            bool wasTemporary=temporaryCapture;
            if(Authority&&nativeOrigin&&active!=null&&battleId.Length>0){Append(Fact(RecordEventKind.BattleClosed,"battle/"+battleId,"close"));FlushProjection();}
            store.Writer?.Flush();active?.CheckStorage(log);
            Diag.For(log,"records.battle-ended")?.Write(("scope",scope.InstanceId),("scopeKind",ScopeKind.Battle),
                ("battle",scope.InstanceId),("head",active?.Head),("completeStart",openingKnown),("backlog",store.Writer?.Backlog));
            ForgetInteractions(scope);begun.Clear();actionOrigins.Clear();battle=null;battleId="";currentRound="";openingKnown=false;checkpointDue=false;battleCaptureAtOpen=false;
            if(wasTemporary)EndTemporaryInternal(scope);
            retentionDirty=true;
            EnsureHeavyHooks();
        }
        internal static string BatchKey(int revision,string json)=>RecordJson.Key("native-round",revision.ToString(CultureInfo.InvariantCulture),json);
        internal void RoundBatch(int revision,string json)=>Safe(()=>
        {
            if(!ShouldCapture||!Authority||active==null||!battle.HasValue||battleId.Length==0||revision<0)return;
            var id=revision.ToString(CultureInfo.InvariantCulture);var f=Fact(RecordEventKind.RoundOpened,"round/"+battleId,id);
            if(active.Contains(f))return;
            currentRound=id;f.RoundId=id;f.HostRoundRevision=revision;f.Opening=false;
            f.Party=Array.AsReadOnly(network.CurrentMembership.Connected?network.CurrentMembership.Members.ToArray():new[]{core.LocalPlayer.Id});
            Append(f);if(NeedsCheckpoints)Capture(active,battle.Value,BatchKey(revision,json));checkpointDue=false;
        });
        internal void ObserveNativeMap(MapManager manager)=>Safe(()=>
        {
            if(manager.ModeMapManager==null)return;
            int level=manager.Level;
            if(!ShouldCapture||!Authority||active==null||adventure==null||level<0||lastMapLevel==level)return;
            lastMapLevel=level;var f=Fact(RecordEventKind.MapAdvanced,"map/"+adventure.Value.InstanceId,"level/"+level.ToString(CultureInfo.InvariantCulture));
            f.Detail=level.ToString(CultureInfo.InvariantCulture);Append(f);
        });
        private RecordFact Fact(RecordEventKind kind,string operation,string step)=>new RecordFact{Kind=kind,AdventureId=active!.Header.Adventure,
            OperationId=operation,StepId=step,BattleId=battleId,RoundId=currentRound.Length==0?null:currentRound,Opening=battleId.Length>0&&openingKnown&&currentRound.Length==0};
        private void EffectStarted(CombatSettlement receipt,CombatTeam actor,CombatHostUnit target)=>Safe(()=>
        {
            if(!ShouldCapture||!Authority||active==null||!battle.HasValue||!receipt.Target.Battle.Equals(battle.Value)||battleId.Length==0)return;
            if(openingKnown&&currentRound.Length==0&&native?.UnitTurnHasStarted==true)
            {
                openingKnown=false;
                var gap=Fact(RecordEventKind.CoverageGap,"battle/"+battleId,"missing-round");
                gap.Gap=RecordGapKind.RoundStart;gap.Detail="已经开始原生单位行动，尚无此战整轮批次。";Append(gap);
            }
            var f=Fact(receipt.Kind==CombatEffectKind.UnitRetired?RecordEventKind.UnitRetired:RecordEventKind.EffectSettled,receipt.Operation.Value,receipt.Step.Value);
            f.Source=receipt.Source.DefinitionId;f.Trigger=receipt.Source.OriginalTrigger;f.ParentStepId=receipt.ParentStep?.Value;
            f.ExecutorId=receipt.Source.Executor?.InstanceId??"";f.ExecutorGeneration=receipt.Source.Executor?.Generation;f.ExecutorTeam=actor;
            f.OriginalTeam=actor;f.ActionId=CombatCardService.CurrentPlayId??receipt.Operation.Value;
            f.OwnerId=receipt.Source.Owner?.Id;f.ControllerId=f.OwnerId;f.Effect=receipt.Kind;
            f.Before=new RecordedUnit{Id=receipt.Target.InstanceId,Generation=receipt.Target.Generation,Name=target.Name,Team=companions.RecordTargetSide(receipt.Target,target.Team),
                Health=receipt.HealthBefore,MaximumHealth=receipt.MaxHealthBefore,Shield=receipt.ShieldBefore,Dead=target.Dead,
                Buffs=Array.AsReadOnly(target.Buffs.Select(b=>new RecordedBuff{Id=b.Key,Level=b.Value}).ToArray())};
            if(receipt.Source.Executor!=null)
            {
                var unit=receipt.Source.Executor;
                var key=(receipt.Operation.Value,unit.InstanceId,unit.Generation);
                if(actionOrigins.TryGetValue(key,out var prior))
                {
                    f.ActionId=prior.ActionId;f.OwnerId=prior.OwnerId;f.ControllerId=prior.ControllerId;f.CompanionId=prior.CompanionId;
                    f.OriginalTeam=prior.OriginalTeam;f.ExecutorTeam=prior.ExecutorTeam;f.RoundId=prior.RoundId;f.Opening=prior.Opening;
                }
                else{FreezeCompanion(f,unit);actionOrigins.Add(key,f);}
                TrackRemoteOrigin(f,unit,receipt.Target);
            }
            begun[receipt]=f;
        });
        private void FreezeCompanion(RecordFact fact,CombatUnitRef executor)
        {
            var current=CompanionProjectionService.CurrentAction(executor);
            if(current!=null){fact.OwnerId=current.OriginalOwner?.Id;fact.ControllerId=current.Controller?.Id;fact.CompanionId=current.Individual;
                fact.OriginalTeam=current.OriginalTeam;fact.ExecutorTeam=current.ActingTeam;fact.ActionId=current.ActionId;return;}
            if(companions.RequiresOriginalAction(executor))MarkAttributionUnknown(fact);
        }
        private static void MarkAttributionUnknown(RecordFact fact)
        {
            fact.OwnerId=null;fact.ControllerId=null;fact.CompanionId=null;fact.ActionId=null;
            fact.ExecutorTeam=CombatTeam.Unknown;fact.OriginalTeam=CombatTeam.Unknown;fact.Gap=RecordGapKind.Attribution;
        }
        private void EffectFinished(CombatSettlement receipt,CombatHostUnit after)=>Safe(()=>
        {
            if(!Authority){ObserveReplica(receipt);return;}
            if(!ShouldCapture){begun.Remove(receipt);return;}
            if(!begun.TryGetValue(receipt,out var f))return;begun.Remove(receipt);
            if(active==null||!Authority||!battle.HasValue||!receipt.Target.Battle.Equals(battle.Value)||f.BattleId!=battleId)return;
            f.Outcome=receipt.Outcome;f.Evidence=receipt.Confirmed;f.ActualType=receipt.ActualType;f.Requested=receipt.Requested;f.Applied=receipt.Applied;
            f.HealthLost=receipt.HealthLost;f.ShieldAbsorbed=receipt.ShieldAbsorbed;f.Overkill=receipt.Overkill;f.Limited=receipt.Limited;
            f.ReceivedInput=receipt.ReceivedInput;f.Filtered=receipt.Filtered;f.Overheal=receipt.Overheal;
            f.BuffBefore=receipt.BuffBefore;f.BuffAfter=receipt.BuffAfter;f.BuffDelta=receipt.BuffDelta;f.FinalDefeat=receipt.FinalDefeat;
            if((receipt.Kind==CombatEffectKind.AddBuff||receipt.Kind==CombatEffectKind.RemoveBuff)&&(receipt.Confirmed&CombatEvidence.NativeBuffLevel)!=0)
                f.BuffId=receipt.ActualType;
            f.EffectiveHeal=receipt.EffectiveHeal;f.ShieldGained=receipt.ShieldGained;f.Detail=receipt.Evidence;
            var before=f.Before!;f.After=new RecordedUnit{Id=before.Id,Generation=before.Generation,Name=after.Name,Team=companions.RecordTargetSide(receipt.Target,after.Team),
                Health=receipt.HealthAfter,MaximumHealth=receipt.MaxHealthAfter,Shield=receipt.ShieldAfter,Dead=after.Dead,
                Buffs=Array.AsReadOnly(after.Buffs.Select(b=>new RecordedBuff{Id=b.Key,Level=b.Value}).ToArray())};
            if(f.Gap==RecordGapKind.Attribution)f.Detail="原行动或目标阵营尚未得到完整见证。 "+f.Detail;
            if(f.Kind==RecordEventKind.UnitRetired&&receipt.ParentStep.HasValue)
            {
                var source=begun.Values.LastOrDefault(x=>x.BattleId==battleId&&x.StepId==receipt.ParentStep.Value.Value)??
                    active.Facts.Values.Select(x=>x.Fact).LastOrDefault(x=>x.BattleId==battleId&&x.StepId==receipt.ParentStep.Value.Value);
                if(source!=null){f.OwnerId=source.OwnerId;f.ControllerId=source.ControllerId;f.ExecutorId=source.ExecutorId;f.ExecutorGeneration=source.ExecutorGeneration;
                    f.ExecutorTeam=source.ExecutorTeam;f.OriginalTeam=source.OriginalTeam;f.CompanionId=source.CompanionId;f.ActionId=source.ActionId;f.Source=source.Source;f.Trigger=source.Trigger;
                    f.RoundId=source.RoundId;f.Opening=source.Opening;}
            }
            Append(f);
            if(f.Gap==RecordGapKind.State||f.Kind==RecordEventKind.UnitRetired)checkpointDue=true;
        });
        private void Append(RecordFact fact)
        {
            long start=performance==null?0:Stopwatch.GetTimestamp();
            var book=active??throw new InvalidOperationException("No current record.");if(book.Contains(fact))return;
            if(interrupted!=null&&fact.Kind!=RecordEventKind.CoverageGap)
            {
                string error=interrupted;interrupted=null;
                var gap=Fact(RecordEventKind.CoverageGap,"storage/"+Guid.NewGuid().ToString("N"),"gap");gap.Gap=RecordGapKind.Storage;gap.Detail=error;Append(gap);
            }
            fact.Sequence=checked(book.Head+1);fact.PresentationMilliseconds=checked(originMilliseconds+Math.Max(0,clock.ElapsedMilliseconds-originTick));fact.RecordedUtc=RecordJson.Stamp();
            fact.Resources=CurrentResources(book);
            var recipients=network.CurrentMembership.Connected?network.CurrentMembership.Members.ToArray():new[]{core.LocalPlayer.Id};
            var row=new ArchivedFact{Fact=fact,Audience=recipients};if(!book.Put(row))return;
            projectionDirty|=network.CurrentMembership.Connected;Changed(fact);Notify(book,fact);performance?.Measured("facts",start);
        }
        private void Tick()=>Safe(()=>
        {
            if(native==null)return;
            SyncPreferences();
            SyncRelay();
            SendRecordRequests();
            EnsureHeavyHooks();
            store.Writer?.ReportFailures(log);
            SendPageAck();
            RetryPages();
            ResolveTransfers();
            if(active!=null&&(!core.HasLocalPlayer||active.Header.Perspective!=core.LocalPlayer.Id))
            {active=null;nativeOrigin=false;battleId="";currentRound="";begun.Clear();actionOrigins.Clear();wireCache.Clear();}
            if(clock.ElapsedMilliseconds>=nextAudioPoll){nextAudioPoll=clock.ElapsedMilliseconds+100;media?.Poll();}
            if(active==null&&adventure.HasValue&&Authority&&ShouldCapture)OpenAdventure(adventure.Value);
            if(Authority&&active!=null&&battle.HasValue&&battleId.Length==0&&ShouldCapture)OpenBattle(battle.Value,native.StartWasObserved);
            if(checkpointDue&&active!=null&&battle.HasValue&&battleId.Length>0&&NeedsCheckpoints&&FightManager.Instance?.statuses?.Count>0)
            {checkpointDue=false;Capture(active,battle.Value);}
            PollJourney();
            PollPresentation();
            if(activity.Count>0)PollActivity();
            if(projectionDirty&&clock.ElapsedMilliseconds-lastProjectionTick>=180)FlushProjection();
        });
        private long nextAudioPoll;
        private void FlushProjection()
        {
            projectionDirty=false;lastProjectionTick=clock.ElapsedMilliseconds;
            if(!network.CurrentMembership.Connected||!network.CurrentMembership.IsHost)return;
            long start=performance==null?0:Stopwatch.GetTimestamp();
            network.ProjectionChanged("Records.Adventure");
            performance?.Measured("recordProjection",start);
        }
    }
}
