#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;
using Aura.Core.Api.Simulation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation.Media;
using Aura.Core.Records;
using Newtonsoft.Json.Linq;

namespace Aura.Services.Tests;

internal static partial class RecordsReplayChecks
{
    private const string Player = "local", Ally = "partner-owner", Adventure = "save-1", Battle = "battle-1";
    private static readonly OwnerRef Local = new(OwnerKind.Player, Player);
    private static readonly OwnerRef Other = new(OwnerKind.Player, Ally);

    internal static void Run(string root)
    {
        CheckNativeMediaKeys();
        string folder = root;
        var store = new RecordStore(folder, Console.WriteLine);
        var book = store.Open(Header(Adventure), true);
        store.Open(Header("save-2"), true);
        var seals = Seed(store, book);
        // Open a fresh reader. No private observation or cached fact from the writer is shared.
        var world = new RoundServices("records-tests", 1, folder, Console.WriteLine);
        try
        {
            var session = world.Bind("Archive", "Reader");
            var records = Ok(session.GetService<IRecordApi>());
            var replay = Ok(session.GetService<IReplayApi>());
            CheckStatistics(records, seals.Before, seals.Complete);
            CheckReplay(world, records, replay, Ok(session.GetService<IScopeLifecycle>()), seals.Missing, seals.Complete);
            var cold = new RecordStore(folder, Console.WriteLine).Resolve(Player, seals.Complete).Book;
            CheckAnalysis(cold, world, Ok(session.GetService<ISimulationApi>()));
            var enemyBook=store.Open(Header("enemy-hit"),true);
            var enemyHit=Hit(1,null,Enemy(90,0),Enemy(0,0));enemyHit.AdventureId="enemy-hit";
            enemyHit.ExecutorTeam=CombatTeam.Enemies;enemyHit.Before!.Team=enemyHit.After!.Team=CombatTeam.Players;
            enemyBook.Put(new ArchivedFact{Fact=enemyHit,Audience=new[]{Player}});
            var observed=Ok(((IAdventureEvidenceApi)records).ReadDamageEvidence("enemy-hit"));
            Require(observed.Hits.Single().HealthLost==90&&observed.Players.Team.Sequences.Count==0,
                "a verified enemy strike is hit evidence and stays outside the team's DPT");
        }
        finally { world.Close(); }
        CheckDamageIsolation(folder);
        CheckJournal(Path.Combine(folder,"r1"));
        CheckRecordWindows(Path.Combine(folder,"windows"));
    }

    private static void CheckNativeMediaKeys()
    {
        string address=PresentationAssets.NativeMusic("BOSSBGM",2);
        Require(NativeMediaSource.MusicKey(address,out var path,out int index)&&path=="Configs/Musics/BOSSBGM"&&
            path==NativeMediaSource.MusicPath("BOSSBGM")&&index==2,"recorded and selected music must use the same list and track");
        foreach(string malformed in new[]{"game:music/BOSSBGM/-1","game:music/BOSSBGM/+2","game:music/BOSSBGM/02",
            "game:music/../2","game:music/BOSSBGM.ogg/2","game:music/BOSSBGM/2/0","game:audio/BOSSBGM/2"})
            Require(!NativeMediaSource.MusicKey(malformed,out _,out _),"accepted a noncanonical music address");

        foreach(string pathPrefix in new[]{"","Assets/Resources/","Assets/GameResources/"})
        {
            Require(NativeMediaSource.TryCanonical(pathPrefix+"Icon/Card/卡面占位",out string normalized)&&normalized=="Icon/Card/卡面占位",
                "valid native portrait was lost during alias normalization");
            foreach(string invalid in new[]{"Mods/Foreign/Portrait","Raw:icon","../Voice","Sound/../Test","Sounds/extra.wav",
                "Sound\\Effect","Sounds//Hit"," Sounds/Hit","Sounds/ Hit","Sounds/\u0001"})
                Require(!NativeMediaSource.Canonical(pathPrefix+invalid),"accepted a non-native or invalid key");
        }

        // Exercise the current host redirect table without starting Unity or touching the filesystem.
        var loader=Assembly.Load("Witch.Core").GetType("ResourceLoader",true)!;
        var redirects=(IDictionary<string,string>)loader.GetField("redirectedPaths",BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!;
        string key="Sounds/Test-"+Guid.NewGuid().ToString("N");
        Require(NativeMediaSource.Canonical(key),"logical audio key unavailable before redirect");
        redirects.Add(key,"Mods/Foreign/Alias");
        try
        {
            Require(!NativeMediaSource.Canonical(key)&&!NativeMediaSource.Canonical("Assets/Resources/"+key),
                "an old canonical result or prefixed alias bypassed a live redirect");
        }
        finally{redirects.Remove(key);}
        Require(NativeMediaSource.Canonical(key),"restored native source retained the old redirect");
    }

    private static ArchiveHeader Header(string id) => new()
    {
        Adventure = id, Name = "同名存档", Perspective = Player, GameBuild = "25641160",
        CoreVersion = "0.1.120", RulesVersion = "archive-fixture", UpdatedUtc = RecordJson.Stamp()
    };

    private static RecordFact Fact(long seq, RecordEventKind kind, string step, string? round = null) => new()
    {
        Sequence = seq, PresentationMilliseconds = seq * 100, RecordedUtc = RecordJson.Stamp(),
        AdventureId = Adventure, BattleId = seq < 10 ? Battle : "battle-2", Kind = kind,
        OperationId = "op-" + seq, StepId = step, RoundId = round
    };

    private static RecordedUnit Enemy(int health, int shield, long generation = 1) => new()
    {
        Id = "enemy", Name = "乙", Generation = generation, Team = CombatTeam.Enemies,
        MaximumHealth = 18, Health = health, Shield = shield, Dead = health == 0
    };

    private static RecordFact Hit(long seq, string? round, RecordedUnit before, RecordedUnit after)
    {
        var fact = Fact(seq, RecordEventKind.EffectSettled, "damage", round);
        fact.Before = before;
        fact.After = after;
        fact.TargetId = before.Id;
        fact.ExecutorId = "actor";
        fact.ExecutorGeneration = 1;
        fact.ExecutorTeam = CombatTeam.Players;
        fact.OwnerId = Player;
        fact.Outcome = CombatOutcome.Applied;
        fact.Effect = CombatEffectKind.Damage;
        fact.ActualType = "Normal";
        fact.Evidence = CombatEvidence.NativeUnit | CombatEvidence.Application | CombatEvidence.HealthWrite;
        fact.HealthLost = before.Health - after.Health;
        fact.ShieldAbsorbed = before.Shield - after.Shield;
        if (fact.ShieldAbsorbed > 0) fact.Evidence |= CombatEvidence.ShieldWrite;
        return fact;
    }

    private static (string Before, string Missing, string Complete) Seed(RecordStore store, RecordBook book)
    {
        bool Put(RecordFact f) => book.Put(new ArchivedFact { Fact = f, Audience = new[] { Player, Ally } });
        void Round(long seq, string id, int revision)
        {
            var f = Fact(seq, RecordEventKind.RoundOpened, "open", id);
            f.Party = new[] { Player, Ally };
            f.HostRoundRevision = revision;
            Put(f);
        }
        void Point(long seq, RecordedUnit enemy, BattleSnapshot? state = null)
        {
            var f = book.Facts[seq].Fact;
            book.PutCheckpoint(new ArchivedCheckpoint
            {
                Adventure = Adventure, Battle = f.BattleId, Sequence = seq, Milliseconds = f.PresentationMilliseconds,
                Perspective = Player, Simulation = state == null ? null : RecordedSimulation.Save(state),
                Units = new[] { new RecordedUnit { Id = "actor", Name = "甲", Generation = 1, Team = CombatTeam.Players,
                    Health = 20, MaximumHealth = 30 }, enemy }
            });
        }

        Put(Fact(1, RecordEventKind.BattleOpened, "start"));
        Point(1, Enemy(18, 4));
        Round(2, "r1", 2);
        var partner = Hit(3, "r1", Enemy(18, 4), Enemy(12, 0));
        partner.ExecutorId = "companion";
        partner.OwnerId = null;
        partner.Source = "ally-action";
        partner.Gap = RecordGapKind.Attribution;
        Require(Put(partner) && !Put(partner), "duplicate original settlement");
        var duplicate = RecordJson.Decode<RecordFact>(RecordJson.Encode(partner));
        duplicate.HealthLost++;
        Throws<InvalidDataException>(() => Put(duplicate), "same sequence with a different amount");
        duplicate.Sequence = 4;
        Throws<InvalidDataException>(() => Put(duplicate), "same operation and step at a later sequence");
        string before = store.Seal(book, book.Head).Id;

        Round(4, "r2", 9);
        Point(4, Enemy(12, 0), Snapshot(false));
        var pay = Fact(5, RecordEventKind.CardPaid, "pay", "r2");
        var hit = Hit(6, "r2", Enemy(12, 0), Enemy(9, 0));
        var progress = Fact(7, RecordEventKind.CardEffectProgress, "effective", "r2");
        foreach (var f in new[] { pay, hit, progress })
        {
            f.Source = "strike";
            f.OperationId = "card-op";
            f.ActionId = "play-id";
            f.OwnerId = Player;
            f.TargetId = "enemy";
        }
        pay.Paid = 1;
        pay.CardDelayed = false;
        progress.ResolvedSegments = 1;
        var manifest = new RecordResources { Revision = 3, Entries = new[] { new RecordedResource
            { Key = "Archive/strike", Version = "2", Kind = "Card", Sha256 = new string('a', 64) } } };
        pay.Resources = manifest.Digest = RecordBook.ResourceDigest(manifest);
        book.PutResources(manifest);
        // The owner sees the settlement before the missing payment page arrives.
        Put(hit);
        Put(progress);
        Point(7, Enemy(9, 0), Snapshot(true));
        var credit = Fact(8, RecordEventKind.AttributionResolved, "attribution/damage", "r1");
        credit.AttributionSourceSequence = 3;
        credit.OperationId = partner.OperationId;
        credit.Source = partner.Source;
        credit.ExecutorId = partner.ExecutorId;
        credit.ExecutorGeneration = 1;
        credit.ExecutorTeam = CombatTeam.Players;
        credit.TargetEffectiveTeam = CombatTeam.Enemies;
        credit.OwnerId = Ally;
        credit.ControllerId = Player;
        credit.CompanionId = "spirit";
        Require(Put(credit) && !Put(credit), "duplicate attribution");
        Put(Fact(9, RecordEventKind.BattleClosed, "end"));
        string missing = store.Seal(book, book.Head).Id;
        Put(pay);
        AddObservations(book);
        string complete = store.Seal(book, book.Head).Id;
        Require(complete != missing && store.Seal(book, book.Head).Id == complete, "same head, distinct available evidence");

        Put(Fact(10, RecordEventKind.BattleOpened, "start"));
        Point(10, Enemy(2, 0, 2));
        var opening = Hit(11, null, Enemy(2, 0, 2), Enemy(0, 0, 2));
        opening.Opening = true;
        opening.Overkill = 5;
        Put(opening);
        Round(12, "r1", 1);
        Put(Fact(13, RecordEventKind.BattleClosed, "end"));
        return (before, missing, complete);
    }

    private static void CheckStatistics(IRecordApi records, string before, string complete)
    {
        var catalog = Ok(records.ListRecords());
        Require(catalog.Count(r => !r.Sealed && r.Name == "同名存档" && r.Readable) == 2 &&
            Ok(records.QueryRecords("save-2", 0)).Count == 0, "same title, different save identity");
        var original = Ok(records.QueryContributions(before, new ContributionRange()));
        Require(original.Unattributed.HealthLost == 6 && original.Unattributed.ShieldAbsorbed == 4 &&
            original.Team.OutputDpt == 10 && original.Gaps.Any(g => g.Kind == RecordGapKind.Attribution),
            "first seal keeps the unresolved amount");
        var overview=Ok(((IAdventureOverviewApi)records).ReadOverview(complete));
        Require(overview.BestHit==10&&overview.Players.Team.OutputDpt==6.5&&overview.Battles.Any(b=>b.Id==Battle),"lobby summary does not match its sealed battle evidence");
        var evidence=(IAdventureEvidenceApi)records;
        var run=Ok(evidence.ReadRunSummary(complete));
        var damage=Ok(evidence.ReadDamageEvidence(complete));
        Require(run.Battles.Any(b=>b.Id==Battle)&&damage.Hits.Select(h=>h.Sequence).SequenceEqual(new long[]{3,6})&&
            damage.Hits[0].HealthLost==6&&damage.Hits[0].ShieldAbsorbed==4,"separate run metadata and frozen hit evidence");
        Require(overview.Mvp==null&&AuraTools.Presentation.DamageHistoryScore.Mvp(original)==null&&
            AuraTools.Presentation.DamageHistoryScore.Mvp(damage.Players)==Ally,"consumer ranking requires resolved attribution");
        ContributionRow Row(string id,long health,long shield)=>new ContributionRow(id,health,shield,2,true,new long[]{3});
        var sharedSource=new ContributionRow("Shared",9,4,2,true,new long[]{3,6});
        var parts=AuraTools.Presentation.DamageHistoryScore.SourceTotals(Row(Ally,6,4),new[]{sharedSource},damage.Hits).ToArray();
        Require(parts.Length==1&&parts[0].Source=="Shared"&&parts[0].Amount==10,
            "member source includes shield absorption and excludes another player's hit using that source");
        var empty=new ContributionRow("",0,0,2,true,Array.Empty<long>());
        var tie=new ContributionSummary(Row("Team",10,99),empty,empty,empty,
            new[]{Row("B",5,99),Row("A",5,0)},Array.Empty<RecordGap>());
        Require(AuraTools.Presentation.DamageHistoryScore.Mvp(tie)=="A","shield damage does not win or break a tie");
        var later=Ok(evidence.ReadDamageEvidence("save-1"));
        Require(later.Hits.Any(h=>h.Sequence==11)&&!later.Players.Team.Sequences.Contains(11),"pre-round hits are distinct from DPT contributions");
        var summary = Ok(records.QueryContributions(complete, new ContributionRange()));
        var team = summary.Team;
        Require(team.StartedRounds == 2 && team.HealthLost == 9 && team.ShieldAbsorbed == 4 &&
            team.OutputDpt == 6.5 && team.HealthDpt == 4.5 && team.ShieldDpt == 2 &&
            team.Sequences.SequenceEqual(new long[] { 3, 6 }), "9 life + 4 shield in two observed team rounds");
        Require(summary.Rows.Single(x => x.Id == Ally).Sequences.SequenceEqual(new long[] { 3 }) &&
            summary.Rows.Single(x => x.Id == Player).HealthLost == 3 && summary.Unattributed.Sequences.Count == 0 &&
            summary.Gaps.All(g => g.Kind != RecordGapKind.Attribution), "original owner distinct from controller");
        var actors = Ok(records.QueryContributions(complete, new ContributionRange(Battle, "r1"), ContributionGroup.Executor));
        Require(actors.Rows.Single().Id == "companion/1" && actors.Team.OutputDpt == 10, "original round and unit generation");
        var partial = Ok(records.QueryContributions(complete, new ContributionRange(Battle, null, 6, 6)));
        Require(partial.Team.HealthLost == 3 && partial.Team.OutputDpt == null &&
            partial.Gaps.Any(g => g.Kind == RecordGapKind.RoundStart && g.AffectsRoundCount), "partial denominator is unknown");
        var all = Ok(records.QueryContributions(Adventure, new ContributionRange(), ContributionGroup.Battle));
        Require(all.Team.StartedRounds == 3 && all.Team.OutputDpt == 13d / 3 && all.Opening.HealthLost == 2 &&
            all.Rows.Single(x => x.Id == "battle-2").OutputDpt == 0, "weighted total, zero round, opening and overkill");
        var page = Ok(records.QueryRecords(complete, 2, 2));
        Require(page.Count == 2 && page[0].Sequence == 3 && page[0].OwnerId == null && page[1].Sequence == 4 &&
            Ok(records.GetResources(complete, 5)).Entries.Single().Version == "2", "raw page and historical resource revision");
        var observed = new List<long>();
        using var observer = Ok(records.SubscribeEvents(complete, 6, f => observed.Add(f.Sequence)));
        Require(observed.SequenceEqual(new long[] { 7, 8, 9 }) && Ok(records.SealRecording(complete)).Id == complete,
            "subscription and reseal respect the frozen head");
    }

    private static void CheckDamageIsolation(string root)
    {
        // Damage one disposable test fact after closing the reader. Leave the original envelope in place.
        string file = Directory.EnumerateFiles(Path.Combine(root, "Records"), "0000000000000006.json", SearchOption.AllDirectories).Single();
        var envelope = JObject.Parse(File.ReadAllText(file));
        envelope["digest"] = new string('0', 64);
        File.WriteAllText(file, envelope.ToString());
        byte[] bytes = File.ReadAllBytes(file);
        var book = new RecordStore(root, _ => { }).Resolve(Player, Adventure).Book;
        var coverage = ContributionStatistics.Coverage(book, book.Head);
        Require(!book.Facts.ContainsKey(6) && book.Facts.ContainsKey(7) &&
            coverage.Gaps.Any(g => g.Kind == RecordGapKind.Storage && g.FromSequence == 6 && g.NextCheckpoint == 7) &&
            File.ReadAllBytes(file).SequenceEqual(bytes), "bad single digest is retained and the next checkpoint survives");
    }

    private static T Ok<T>(Result<T> result) => Checks.Take(result);
    private static void Require(bool pass, string detail) => Checks.Check(pass, "Records/replay " + detail);
    private static void Throws<T>(Action action, string detail) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new InvalidOperationException("Records/replay expected " + typeof(T).Name + " for " + detail);
    }
}
