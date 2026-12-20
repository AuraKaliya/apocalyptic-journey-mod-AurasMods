using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Core.Api.Settings;
using Data.Save;
using Witch.UI.Window;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    private sealed class JourneySession
    {
        internal readonly RecordBook Book;
        internal readonly RoleTable Role;
        internal readonly string Session=Guid.NewGuid().ToString("N");
        internal readonly long Start;
        internal bool Dirty;
        internal long Next,LastSeen,Order;
        internal JourneyAssets Assets;
        internal readonly Dictionary<(string Operation,string Step),AdventureAssetChange[]> Managed=new();
        internal readonly List<INotifyCollectionChanged> Sources=new();
        internal JourneySession(RecordBook book,RoleTable role,long now)
        {
            Book=book;Role=role;Start=LastSeen=now;Next=now+10000;Assets=JourneyAssets.Read(role);
            Order=book.Observations.Values.Where(r=>r.Journey!=null).Select(r=>r.Journey!.Order).DefaultIfEmpty().Max();
        }
    }
    private JourneySession? journey;
    // The independent Records.PersonalJournal switch is gone: journey follows the fixed battle detail level.
    private bool JourneyEnabled()=>captureEnabled&&Detailed&&!temporaryCapture;
    private void JourneyProperty(object? sender,PropertyChangedEventArgs e)
    { if(journey!=null && ReferenceEquals(sender,journey.Role) && e.PropertyName=="Money")journey.Dirty=true; }
    private void JourneyInventory(object? sender,NotifyCollectionChangedEventArgs _)
    { if(journey!=null)journey.Dirty=true; }
    private bool OriginalJournalBody(RecordBook book, RoleTable role)
    {
        if(!core.HasLocalPlayer || !adventure.HasValue || !scopes.IsLive(adventure.Value) || !ReferenceEquals(active,book) ||
            book.Header.Perspective!=core.LocalPlayer.Id || !ReferenceEquals(role,RoleTable.Instance) || role.Id!=core.LocalPlayer.Id ||
            !role.IsStarted || MapManager.Instance?.ModeMapManager==null || FightManager.Instance?.IsFake==true || FightUI.IsReset)return false;
        var identity=native?.SaveIdentity(network.CurrentMembership.Connected?network.CurrentMembership.HostMember:core.LocalPlayer.Id);
        // A guest may only have the room's projected archive, without a local host .sav.
        return Authority ? identity.HasValue && identity.Value.Id==book.Header.Adventure : !nativeOrigin && projectedArchive==book.Header.Adventure;
    }
    private void PollJourney()
    {
        long now=clock.ElapsedMilliseconds;
        var book=active;var role=RoleTable.Instance;
        if(book==null || role==null || !OriginalJournalBody(book,role) || !JourneyEnabled())
        {StopJourney(false);return;}
        if(journey==null || !ReferenceEquals(book,journey.Book) || !ReferenceEquals(role,journey.Role))
        {
            StopJourney(false);
            var next=new JourneySession(book,role,now);
            foreach(INotifyCollectionChanged source in new INotifyCollectionChanged[]{role.cardList,role.UnCardList,role.relicList,role.WithoutArmedRelicList,role.blessingConfigs})
            {source.CollectionChanged+=JourneyInventory;next.Sources.Add(source);}
            role.PropertyChanged+=JourneyProperty;journey=next;
            EmitJourney(next,"SessionOpened","","开始记录本人冒险","",Array.Empty<AdventureAssetChange>());
            RecoverJourneyReceipts(next);
        }
        var session=journey!;
        session.LastSeen=now;
        if(session.Dirty || now>=session.Next)CheckpointJourney(session,"Assets","","本人资产变化");
        if(now>=session.Next)
        {
            EmitJourney(session,"Clock","","","",Array.Empty<AdventureAssetChange>());
            session.Next=now+10000;
        }
    }
    private void StopJourney(bool observedExit)
    {
        var session=journey;if(session==null)return;
        try
        {
            observedExit=observedExit && active==session.Book && ReferenceEquals(RoleTable.Instance,session.Role) &&
                core.HasLocalPlayer && session.Role.Id==core.LocalPlayer.Id;
            if(observedExit){session.LastSeen=clock.ElapsedMilliseconds;CheckpointJourney(session,"Assets","","退出前资产变化");}
            while(doingJourney?.Owner==session)
            {
                var unfinished=doingJourney;
                if(unfinished.Changes.Count>0)EmitJourney(session,"Assets",unfinished.Subject,unfinished.Title+"（离场前已观察的变化）",unfinished.Choice,unfinished.Changes.ToArray());
                doingJourney=unfinished.Parent;
                observedExit=false;
            }
            EmitJourney(session,observedExit?"SessionClosed":"SessionInterrupted","",observedExit?"结束本次游玩":"本次记录中止，保留已观察时间","",Array.Empty<AdventureAssetChange>());
        }
        finally
        {
            session.Role.PropertyChanged-=JourneyProperty;
            foreach(var source in session.Sources)source.CollectionChanged-=JourneyInventory;
            journey=null;
        }
    }
    private void FreezeJourneyClock(RecordBook book)
    {
        var session=journey;
        if(session==null||!ReferenceEquals(session.Book,book)||!OriginalJournalBody(book,session.Role)||!JourneyEnabled())return;
        if(doingJourney?.Owner==session)throw new InvalidOperationException("正在结算原操作，完成后即可封存本次冒险。");
        session.LastSeen=clock.ElapsedMilliseconds;
        CheckpointJourney(session,"Assets","","封存前资产变化");
        EmitJourney(session,"SealClock","","","",Array.Empty<AdventureAssetChange>());
    }
    private void CloseJourney(){UnbindJourneySettlements();StopJourney(true);}
    private void CheckpointJourney(JourneySession session,string kind,string source,string title)
    {
        var delta=ReadJourneyChanges(session);
        if(delta.Length==0)return;
        if(doingJourney?.Owner==session)doingJourney.Changes.AddRange(delta);
        else EmitJourney(session,kind,source,title,"",delta);
    }
    private static AdventureAssetChange[] ReadJourneyChanges(JourneySession session)
    {
        var current=JourneyAssets.Read(session.Role);
        var delta=session.Assets.Changes(current);
        session.Assets=current;session.Dirty=false;
        return delta;
    }
    private static void EmitJourney(JourneySession session,string kind,string subject,string title,string choice,IReadOnlyList<AdventureAssetChange> changes,string? operation=null,string? phase=null,int? walletBefore=null,int? walletAfter=null,int? amount=null)
    {
        if(operation!=null&&phase!=null&&session.Book.Observations.ContainsKey(ReceiptKey(session,operation,phase)))return;
        long n=checked(session.Order+1);var book=session.Book;string step=n.ToString(CultureInfo.InvariantCulture);
        var row=new AdventureJournalEntry{Order=n,Event=kind,OriginalOperation=operation??"",WalletBefore=walletBefore,WalletAfter=walletAfter,SettlementAmount=amount,Session=session.Session,Subject=subject,Title=title,Choice=choice,
            Wallet=session.Role.Money,DeckSize=session.Role.cardList.Count,EquippedRelics=session.Role.relicList.Count,
            TimeUtc=RecordJson.Stamp(),ActiveMilliseconds=Math.Max(0,session.LastSeen-session.Start),Changes=changes};
        var note=new RecordObservation{Kind=RecordObservationKind.AdventureJournal,Player=book.Header.Perspective,AdventureId=book.Header.Adventure,
            OperationId=operation??session.Session,StepId=phase??step,BattleId="",AfterSequence=book.Head,ObservedUtc=row.TimeUtc,Journey=row};
        note.Id=RecordJson.Key(note.Player,note.BattleId,note.OperationId,note.StepId,note.Kind.ToString());
        book.PutObservation(note);session.Order=n;
    }
    private sealed class JourneyAssets
    {
        private readonly Dictionary<(string Container,string Definition,string Instance),int> values=new();
        internal static JourneyAssets Read(RoleTable role)
        {
            var current=new JourneyAssets();
            current.values[("Wallet","Gold","")]=role.Money;
            current.values[("Shop","Divinations","")]=role.BuyBlessCount;
            foreach(var entry in role.enchasedDict)
                if(entry.Value?.data?.TryGetValue("Id",out string enchantment)==true)
                    current.values[("Enchantment",enchantment,entry.Key)]=1;
            void Items(string container,IEnumerable<DataConfig> list)
            {
                foreach(var item in list)
                {
                    if(item==null||string.IsNullOrEmpty(item.InstanceID)||!item.data.TryGetValue("Id",out string id))continue;
                    var key=(container,id,item.InstanceID);
                    current.values.TryGetValue(key,out int held);current.values[key]=held+1;
                }
            }
            Items("Deck",role.cardList);Items("Reserve",role.UnCardList);Items("Relic",role.relicList);
            Items("StoredRelic",role.WithoutArmedRelicList);Items("Blessing",role.blessingConfigs);
            return current;
        }
        internal AdventureAssetChange[] Changes(JourneyAssets after)
        {
            var result=new List<AdventureAssetChange>();
            foreach(var key in values.Keys.Union(after.values.Keys).OrderBy(k=>k.Container,StringComparer.Ordinal).ThenBy(k=>k.Instance,StringComparer.Ordinal))
            {
                values.TryGetValue(key,out int old);after.values.TryGetValue(key,out int current);
                if(old!=current)result.Add(new AdventureAssetChange{Container=key.Container,Definition=key.Definition,Instance=key.Instance,Before=old,After=current});
            }
            return result.ToArray();
        }
    }
    /// <summary>Recorded duration: journey sessions for detailed/complete records, fact clock for basic records.</summary>
    internal (long? Milliseconds,bool Partial) ReadDuration(RecordBook book,RecordInfo info)
    {
        long head=info.LastSequence;
        var facts=book.Facts.Values.Select(x=>x.Fact).Where(f=>f.Sequence<=head).ToArray();
        var all=book.Observations.Values.Where(o=>o.Player==book.Header.Perspective&&o.Kind==RecordObservationKind.AdventureJournal&&o.Journey!=null&&o.AfterSequence<=head)
            .Select(o=>o.Journey!).OrderByDescending(o=>o.Order).ThenByDescending(o=>o.Session,StringComparer.Ordinal).ToArray();
        if(all.Length>0)
        {
            var groups=all.GroupBy(e=>e.Session).ToArray();
            long total=groups.Sum(g=>g.Max(e=>e.ActiveMilliseconds));
            var live=journey;
            if(!info.Sealed&&live!=null&&ReferenceEquals(live.Book,book)&&OriginalJournalBody(live.Book,live.Role)&&JourneyEnabled())
            {var same=all.FirstOrDefault(e=>e.Session==live.Session);if(same!=null)total=checked(total+Math.Max(0,clock.ElapsedMilliseconds-live.Start-same.ActiveMilliseconds));}
            bool partial=groups.Any(g=>!g.Any(e=>e.Event=="SessionClosed")&&(info.Sealed?g.First().Event!="SealClock":live?.Session!=g.Key));
            if(facts.Any(f=>f.Kind==RecordEventKind.AdventureClosed&&string.CompareOrdinal(f.RecordedUtc,all[all.Length-1].TimeUtc)<0))partial=true;
            return(total,partial);
        }
        if(facts.Length==0)return(null,false);
        long milliseconds=facts.Max(f=>f.PresentationMilliseconds);
        if(ReferenceEquals(book,active)&&active!=null)milliseconds=Math.Max(milliseconds,PresentationTime);
        bool closed=facts.Any(f=>f.Kind==RecordEventKind.AdventureClosed);
        return(milliseconds,!closed);
    }
    private static string OutcomeLabel(string value)=>value switch{"Win"=>"胜利","Loss"=>"失败","Escape"=>"撤退",_=>"已结束"};
    private sealed partial class Api : IAdventureJournalApi
    {
        public Result<AdventureJournalPage> ReadJournal(string recordId,int skip=0,int count=16)=>JournalPage(recordId,skip,count,false);
        public Result<AdventureJournalPage> ReadTimeline(string recordId,int skip,int count)=>JournalPage(recordId,skip,count,true);
        private Result<AdventureJournalPage> JournalPage(string recordId,int skip,int count,bool includeBattles)=>Query(owner=>{
            if(skip<0||count<1||count>100)throw new ArgumentException("历程页大小或位置无效。");
            var result=service.ResolveForRead(owner,recordId);
            var all=result.Book.Observations.Values.Where(o=>o.Player==owner&&o.AfterSequence<=result.Info.LastSequence&&
                    o.Kind==RecordObservationKind.AdventureJournal&&o.Journey!=null)
                .Select(o=>o.Journey!).OrderByDescending(o=>o.Order).ThenByDescending(o=>o.Session,StringComparer.Ordinal).ToArray();
            long? played;bool partial;
            var groups=all.GroupBy(e=>e.Session).ToArray();
            var live=service.journey;
            if(all.Length==0)
            {
                var duration=service.ReadDuration(result.Book,result.Info);played=duration.Milliseconds;partial=duration.Partial;
            }
            else
            {
                long total=groups.Sum(g=>g.Max(e=>e.ActiveMilliseconds));
                if(!result.Info.Sealed&&live!=null&&ReferenceEquals(live.Book,result.Book)&&service.OriginalJournalBody(live.Book,live.Role)&&service.JourneyEnabled())
                {var same=all.FirstOrDefault(e=>e.Session==live.Session);if(same!=null)total=checked(total+Math.Max(0,service.clock.ElapsedMilliseconds-live.Start-same.ActiveMilliseconds));}
                partial=groups.Any(g=>!g.Any(e=>e.Event=="SessionClosed")&&(result.Info.Sealed?g.First().Event!="SealClock":live?.Session!=g.Key));
                if(result.Book.Facts.Values.Any(f=>f.Fact.Kind==RecordEventKind.AdventureClosed&&string.CompareOrdinal(f.Fact.RecordedUtc,all[all.Length-1].TimeUtc)<0))partial=true;
                played=total;
            }
            var entries=all.Where(e=>e.Event is not ("Clock" or "SealClock" or "ReceiptOpened" or "ReceiptClosed"));
            if(includeBattles)
            {
                var facts=result.Book.Facts.Values.Select(f=>f.Fact).Where(f=>f.Sequence<=result.Info.LastSequence).ToArray();
                var extra=new List<AdventureJournalEntry>();
                foreach(var f in facts)
                {
                    if(f.Kind==RecordEventKind.BattleOpened&&f.BattleId.Length>0)
                        extra.Add(new AdventureJournalEntry{Event="BattleOpened",Title="进入战斗",BattleId=f.BattleId,TimeUtc=f.RecordedUtc});
                    else if(f.Kind==RecordEventKind.BattleResult&&f.BattleId.Length>0)
                        extra.Add(new AdventureJournalEntry{Event="BattleResult",Title="战斗结果",BattleId=f.BattleId,TimeUtc=f.RecordedUtc,Choice=OutcomeLabel(f.Detail)});
                    else if(f.Kind==RecordEventKind.MapAdvanced)
                        extra.Add(new AdventureJournalEntry{Event="MapAdvanced",Title="地图推进",TimeUtc=f.RecordedUtc,Choice=f.Detail});
                    else if(f.Kind==RecordEventKind.AdventureOpened)
                        extra.Add(new AdventureJournalEntry{Event="AdventureOpened",Title="开始冒险",TimeUtc=f.RecordedUtc});
                    else if(f.Kind==RecordEventKind.AdventureResumed)
                        extra.Add(new AdventureJournalEntry{Event="AdventureResumed",Title="继续冒险",TimeUtc=f.RecordedUtc});
                    else if(f.Kind==RecordEventKind.AdventureClosed)
                        extra.Add(new AdventureJournalEntry{Event="AdventureClosed",Title="结束冒险",TimeUtc=f.RecordedUtc});
                }
                entries=entries.Concat(extra).OrderByDescending(e=>e.TimeUtc,StringComparer.Ordinal).ThenByDescending(e=>e.Order);
            }
            var page=entries.Skip(skip).Take(count+1).ToArray();
            return new AdventureJournalPage{Entries=page.Take(count).ToArray(),HasMore=page.Length>count,PlayedMilliseconds=played,PartialDuration=partial};
        });
    }
}
