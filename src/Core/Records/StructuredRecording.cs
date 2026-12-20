using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Records;
using Aura.Core.Content.Catalog;
using Aura.Core.Replay.Contract;
using Aura.Core.Replay.Native;
using Witch;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Records;

// The presentation stream is local. Event numbers join it to the public journal without sharing hand or HUD data.
internal sealed class SceneCommit
{
    public int Version=1;
    public string Build="";
    public ReplayPresentationCapsule? Catalog;
    public ReplayVisibleState? State;
    public ReplayPresentationCheckpoint? Layout;
    public Dictionary<string,long>? UnitGenerations;
    public ReplayJournalEvent[] Cues=Array.Empty<ReplayJournalEvent>();
    public NoteFrame? Notation;
    public PickupFrame? Pickup;
    public AimPoint[]? Aim;
    public Dictionary<string,PublishedSprite[]>? Art;
}

internal sealed partial class AdventureRecordService
{
    private PresentationSession? presentation;
    internal ContentCatalog? RecordContent;
    private RecordPerformance? performance;
    private long retryPresentation;
    private bool policyRecorded,rosterRecorded;
    private long PresentationTime=>checked(originMilliseconds+Math.Max(0,clock.ElapsedMilliseconds-originTick));
    private long Ticks=>PresentationTime*(ReplayProtocol.TimebaseTicksPerSecond/1000);
    private void BeginScene()
    {
        ReleaseScene();
        policyRecorded=rosterRecorded=false;
        detail=temporaryCapture||!captureEnabled?RecordDetailLevel.Basic:CurrentDetail();
        if(Diag.Owner(log)?.MetricsEnabled==true)performance=new RecordPerformance();
    }
    private void ReleaseScene()
    {
        var current=presentation;
        presentation=null;
        retryPresentation=0;
        if(current!=null&&Current(current))ObserveSafe(()=>current.Finish(Ticks));
        performance?.Finish(log,battleId,store.Writer);performance=null;
    }
    private bool Current(PresentationSession state)=>ReferenceEquals(state.Book,active)&&state.Battle==battleId&&
        core.HasLocalPlayer&&active?.Header.Perspective==core.LocalPlayer.Id;
    private void ObserveSafe(Action action)
    {
        try{action();}
        catch(Exception e){StopPresentation(e);}
    }
    private void StopPresentation(Exception e)
    {
        if(retryPresentation==0)Diag.For(log, "records.presentation-unavailable")?.Write(("battle", battleId), ("reason", e.GetBaseException()));
        retryPresentation=clock.ElapsedMilliseconds+1500;
        presentation=null;
    }
    private bool BaseReady(FightManager? fight)=>battle.HasValue&&active!=null&&battleId.Length>0&&!closed&&
        core.HasLocalPlayer&&active.Header.Perspective==core.LocalPlayer.Id&&RoleTable.Instance?.Id==core.LocalPlayer.Id&&
        fight!=null&&!fight.IsFake&&!FightUI.IsReset&&FightPlayer.Instance?.Status!=null&&fight.statuses?.Count>0;
    private bool PrivateReady(FightManager? fight)=>captureEnabled&&Detailed&&BaseReady(fight);
    private bool PresentationReady(FightManager? fight)=>PrivateComplete&&BaseReady(fight);
    private void PollPresentation()
    {
        performance?.Frame(store.Writer);
        if(!policyRecorded&&captureEnabled&&battle.HasValue&&battleId.Length!=0&&active!=null&&core.HasLocalPlayer&&
            active.Header.Perspective==core.LocalPlayer.Id&&active.Facts.TryGetValue(active.Head,out var row)&&row.Fact.BattleId==battleId)
        {
            Local(RecordObservationKind.RecordingPolicy,"recording","detail",source:detail.ToString());
            policyRecorded=true;
        }
        if(policyRecorded&&!rosterRecorded&&!temporaryCapture&&captureEnabled&&BaseReady(FightManager.Instance))
        {
            try{ObserveRoster();}
            catch(Exception e)
            {
                rosterRecorded=true;
                Diag.For(log,"records.roster-unavailable")?.Write(("battle",battleId),("reason",e.GetBaseException()));
            }
        }
        if(!PrivateComplete||clock.ElapsedMilliseconds<retryPresentation||!battle.HasValue)return;
        try{ReadPresentation();}
        catch(Exception e){StopPresentation(e);}
    }
    // Store public seats locally, before the battle UI and lobby are torn down. Never serialize the role table.
    private void ObserveRoster()
    {
        var fight=FightManager.Instance;
        if(fight.roleQueue==null||fight.roleQueue.Count==0)return;
        var enemy=fight.statuses.Values.Select(s=>s?.fatherObject as Enemy).FirstOrDefault(e=>e!=null);
        if(enemy==null)return;
        var lobby=PlayerManager.Instance?.LobbyInfos?.AddedPlayers??GameServer.Instance?.LobbyInfo?.AddedPlayers;
        var members=network.CurrentMembership;
        foreach(var seat in fight.roleQueue)
        {
            if(seat==null||string.IsNullOrWhiteSpace(seat.InstanceId)||
                !(seat.InstanceId==core.LocalPlayer.Id||members.Connected&&members.Members.Contains(seat.InstanceId)))continue;
            string career=ReplayCaptureCatalog.Read(seat.career?.data,"Id");
            string label=lobby?.FirstOrDefault(p=>p.Id==seat.InstanceId)?.Name??"";
            if(label.Length>64||label==seat.InstanceId||label.Any(char.IsControl))label="";
            Local(RecordObservationKind.BattleMember,"roster",seat.InstanceId,seat.InstanceId,source:career,reason:label);
        }
        Local(RecordObservationKind.BattleEnemy,"roster","enemy",source:ReplayCaptureCatalog.Read(enemy.dataConfig?.data,"Id").Replace("*",""));
        rosterRecorded=true;
    }
    private void ReadPresentation()
    {
        var fight=FightManager.Instance;
        if(!PresentationReady(fight))return;
        var state=presentation;
        if(state==null||!Current(state)||!ReferenceEquals(state.Fight,fight)||state.Page==null)
        {
            var page=UIManager.Instance?.GetUI<FightUI>("FightUI");
            if(page==null||!page.isActiveAndEnabled||!battle.HasValue||!scopes.IsLive(battle.Value)||GameApp.Instance?.NowBackground==null)return;
            state=new PresentationSession(this,active!,battleId,page,fight!);
            presentation=state;
            RestorePickups(state);
        }
        if(!state.Page.isActiveAndEnabled)return;
        long start=performance==null?0:Stopwatch.GetTimestamp();
        state.Poll(Ticks);
        retryPresentation=0;
        performance?.Measured("presentation",start);
    }
    private void Changed(RecordFact fact)
    {
        if(presentation==null||fact.BattleId!=battleId)return;
        if(fact.Kind==RecordEventKind.RoundOpened||fact.Kind==RecordEventKind.CardPaid||
            fact.Kind==RecordEventKind.ActionSettled||fact.Kind==RecordEventKind.UnitRetired||
            fact.Kind==RecordEventKind.EffectSettled&&fact.BuffId!=null)presentation.Dirty=true;
    }
    internal void Decision(string kind,string source="")
    {
        if(!PrivateReady(FightManager.Instance)||!battle.HasValue||active==null||!scopes.IsLive(battle.Value))return;
        var book=active;
        if(book.Head<1||!book.Facts.TryGetValue(book.Head,out var row)||row.Fact.BattleId!=battleId)return;
        string step=book.Head.ToString(CultureInfo.InvariantCulture)+"/"+kind+"/"+source;
        string key=RecordJson.Key(book.Header.Perspective,battleId,"decision",step,RecordObservationKind.Decision.ToString());
        if(book.Observations.ContainsKey(key))return;
        Safe(()=>
        {
            Local(RecordObservationKind.Decision,"decision",step,source:source,reason:kind);
            if(Authority&&PrivateDetailed&&kind!="selected")Capture(book,battle!.Value,decision:true);
            if(presentation!=null)presentation.Dirty=true;
        });
    }
    private sealed partial class PresentationSession
    {
        private readonly AdventureRecordService owner;
        internal readonly RecordBook Book;
        internal readonly string Battle;
        internal readonly FightManager Fight;
        internal readonly FightUI Page;
        private readonly ReplayCaptureCatalog catalog=new();
        private readonly string build=ReplayResourceCompatibilityApi.CurrentGameBuild;
        private readonly string capture=Guid.NewGuid().ToString("N");
        private int published=-1,ordinal,turn,round,layoutRetries;
        private FightType phase;
        private int lastCount=-1,lastRoster,lastHand,lastPower;
        private long nextLayout;
        private string roundId="";
        internal bool Dirty=true;

        internal PresentationSession(AdventureRecordService owner,RecordBook book,string battle,FightUI page,FightManager fight)
        {
            this.owner=owner;Book=book;Battle=battle;Page=page;Fight=fight;
            catalog.CaptureBackground(GameApp.Instance?.NowBackground);
        }
        internal void Poll(long now)
        {
            if(Book.Head<1||!Book.Facts.TryGetValue(Book.Head,out var anchor)||anchor.Fact.BattleId!=Battle)return;
            if(roundId!=owner.currentRound){roundId=owner.currentRound;round++;Dirty=true;}
            if(phase!=Fight.fightType)
            {
                phase=Fight.fightType;turn++;Dirty=true;
                if(phase==FightType.Player)owner.Decision("turn");
            }
            int roster=0;
            foreach(var body in Fight.statuses.Values)if(body!=null)roster^=body.GetInstanceID();
            if(lastCount!=Fight.statuses.Count||lastRoster!=roster)
            {
                if(lastCount>=0)owner.checkpointDue=true;
                lastCount=Fight.statuses.Count;lastRoster=roster;Dirty=true;
            }
            int hash=17;
            if(FightUI.cardItemList!=null)
                foreach(var card in FightUI.cardItemList)
                    if(card!=null&&!card.hasDone)hash=unchecked(hash*31+card.GetInstanceID());
            int power=FightPlayer.Instance.CurPowerCount;
            if(hash!=lastHand||power!=lastPower)
            {
                Dirty=true;lastHand=hash;lastPower=power;
            }
            SampleMotions(now);
            if(Dirty&&now>=nextLayout)
            {
                Dirty=false;
                Capture(now);
                nextLayout=now+(Dirty?200_000:80_000);
            }
            if(pending.Count!=0)Commit(new SceneCommit());
        }
        private void Capture(long now)
        {
            var state=ReplayFactCapture.CaptureVisibleState(round,turn,catalog);
            var layout=new ReplayPresentationCheckpoint{TimeTicks=now,EventSequence=Book.Head};
            var generations=new Dictionary<string,long>(StringComparer.Ordinal);
            foreach(var entity in state.Entities)
                if(Fight.statuses.TryGetValue(entity.EntityId,out var body)&&body!=null)
                {
                    layout.EntityBindings.Add(catalog.Binding(entity,entity.DescriptorId,body));
                    if(owner.Authority&&owner.battle.HasValue&&owner.effects.KnownGeneration(owner.battle.Value,entity.EntityId,body) is long generation)
                        generations[entity.EntityId]=generation;
                }
            if(state.Entities.Count==0||layout.EntityBindings.Count!=state.Entities.Count||layout.EntityBindings.Any(e=>!e.HasMeasuredLayout))
            {
                // A status can be registered before its body, markers or idle sprite have been attached.
                if(++layoutRetries<=5){Dirty=true;return;}
            }
            else layoutRetries=0;
            if(state.Entities.Count==0)return;
            Commit(new SceneCommit{State=state,Layout=layout,UnitGenerations=generations});
            owner.performance?.Count("layouts");
        }
        private readonly HashSet<string> indexed=new(StringComparer.OrdinalIgnoreCase);
        private void CollectArt(SceneCommit data)
        {
            if(owner.RecordContent==null)return;
            void Add(string? path)
            {
                if(string.IsNullOrEmpty(path)||!path!.StartsWith("Mods/",StringComparison.OrdinalIgnoreCase)||!indexed.Add(path))return;
                var refs=owner.RecordContent.PublishedSprites(path);
                (data.Art??=new Dictionary<string,PublishedSprite[]>())[path]=refs.ToArray();
            }
            if(data.Catalog is { } set)
            {
                foreach(var e in set.Entities)
                {
                    Add(e.PortraitResourcePath);Add(e.IdleResourcePath);
                    foreach(var a in e.Animations)Add(a.ResourcePath);
                }
                foreach(var c in set.Cards)
                {
                    var icon=c.IconResourcePath;
                    if(icon!=null&&icon.StartsWith("AuraWorkshop/",StringComparison.Ordinal))
                    {
                        if(!indexed.Contains(icon)&&owner.RecordContent.RecordWorkImage(icon,c.Provenance.StableContentId) is {} work)
                        {
                            indexed.Add(icon);
                            (data.Art??=new Dictionary<string,PublishedSprite[]>())[icon]=new[]{work};
                        }
                    }
                    else Add(icon);
                    Add(c.FrameResourcePath);
                }
                foreach(var b in set.Buffs)Add(b.IconResourcePath);
                foreach(var i in set.Intents){Add(i.IconResourcePath);Add(i.BackIconResourcePath);}
            }
            if(data.State!=null)
            {
                foreach(var resource in data.State.Resources)Add(resource.ResourcePath);
                foreach(var card in data.State.Cards)Add(card.EnchantIconResourcePath);
            }
            foreach(var cue in data.Cues)Add(cue.Presentation?.CardView?.EnchantIconResourcePath);
        }
        private void Commit(SceneCommit data)
        {
            if(points.Count>0){data.Aim=points.ToArray();points.Clear();}
            if(published!=catalog.Revision){data.Catalog=catalog.Capsule;data.Build=build;published=catalog.Revision;}
            if(pending.Count!=0){data.Cues=pending.ToArray();pending.Clear();}
            CollectArt(data);
            owner.Local(RecordObservationKind.BattlePresentation,"view/"+capture,(++ordinal).ToString("D10",CultureInfo.InvariantCulture),presentation:data);
        }
        internal void Finish(long now)
        {
            CloseAim(aiming);
            EndMotions(now);
            if(pending.Count!=0)Commit(new SceneCommit());
        }
    }
}
