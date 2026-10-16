using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Terrias.Dll.Application;
using Terrias.Dll.GameApi;
using Terrias.Dll.Infrastructure;
using Terrias.Dll.Mechanics;
using UnityEngine;
using Witch;
using Witch.Core;
using Witch.Mod;
using Witch.UI;
using Witch.UI.Window;

namespace MasqueradeGameProbe;

public static class Entry
{
    [ModInitialize]
    public static void Initialize(ModConfig config)
    {
        const string flag = "-aura-masquerade-probe=";
        var argument = Environment.GetCommandLineArgs().FirstOrDefault(value => value.StartsWith(flag, StringComparison.Ordinal));
        if (argument == null) return;
        var output = Path.GetFullPath(argument.Substring(flag.Length));
        Aura.Testing.ProbeEnvironment.Initialize(output);
        var probe = new GameObject("Aura.MasqueradeAcceptance").AddComponent<Probe>();
        probe.Output = output;
        UnityEngine.Object.DontDestroyOnLoad(probe.gameObject);
    }
}

public sealed partial class Probe : MonoBehaviour
{
    internal string Output = "";
    private readonly List<string> checks = new();
    private readonly List<object> cards = new();
    private bool complete;
    private float started;
    private void Awake() { started = Time.realtimeSinceStartup; Application.runInBackground = true; }
    private void Start() => StartCoroutine(Guard());
    private void Update() { if (!complete && Time.realtimeSinceStartup - started > 420) Finish("Native scenario timed out: " + stage); }
    private IEnumerator Guard()
    {
        var pending = new Stack<IEnumerator>();
        pending.Push(Run());
        while (!complete && pending.Count > 0)
        {
            object? current;
            try { if (!pending.Peek().MoveNext()) { pending.Pop(); continue; } current = pending.Peek().Current; }
            catch (Exception error) { Finish(stage + ": " + error); yield break; }
            if (current is IEnumerator nested) pending.Push(nested); else yield return current;
        }
    }

    private IEnumerator Run()
    {
        while (UIManager.Instance?.GetUI<MainMenuUI>("MainMenuUI") == null
            || !AuraGameData.Shared.GameApi.AuraGameDataHostApi.IsNativeCatalogReady) yield return null;
        yield return new WaitForSecondsRealtime(2);
        File.WriteAllText(Path.Combine(Output, "tables.json"), JsonConvert.SerializeObject(new
        {
            cards = Singleton<GameConfigManager>.Instance.GetTable(DataType.Card).Getlines(),
            buffs = Singleton<GameConfigManager>.Instance.GetTable(DataType.Buff).Getlines()
        }, Formatting.Indented));
        var ids = new[] { "initial", "trace", "smile", "faces", "sorrow", "switch", "encore", "borrow", "other", "cleanse", "gild", "change", "unity", "staff" };
        foreach (var id in ids)
        {
            var config = new DataConfig(MasqueradeIds.Prefix + id, DataType.Card);
            for (var frame = 0; config.isCompiling && frame < 300; frame++) yield return null;
            Check(config.Type == DataType.Card, "native card identity: " + id);
            Check(config.data["PackBelong"] == MasqueradeIds.Pack, "native pack membership: " + id);
            config.scriptExecutor.RunScript("InitScript");
            Check(config.Vars["BaseScript"] == (id == "staff" ? "AttackCardItem" : "CommonCardItem"), "native CSV init route: " + id);
            if (config.data["Description"].Contains("{0}"))
                Check(config.Vars.TryGetValue("DesVal1", out var display) && !string.IsNullOrWhiteSpace(display), "native placeholder is populated: " + id);
            Check(config.scriptExecutor.ScriptDict.ContainsKey("UseScript"), "managed use delegate bound: " + id);
            Check(TerriasResourceCache.Load<Sprite>(config.data["Icon"]) != null, "native icon decodes: " + id);
            if (id == "initial")
            {
                var before = JsonConvert.SerializeObject(config.data);
                var choice = MasqueradeStatusApi.CreateChoice((ScriptExecutor)config.scriptExecutor, "Health", "生命", "当前 18 / 记录 60");
                Check(choice.Vars["MasqueradeChoice"] == "Health" && choice.Vars["BaseScript"] == "CommonCardItem", "native selection card has independent routing");
                Check(before == JsonConvert.SerializeObject(config.data), "selection preserves read-only base data");
            }
            cards.Add(new { id, name = config.data["Name"], cost = config.data["Expend"], usable = config.Vars["Usable"], description = config.Vars.TryGetValue("DesVal1", out var value) ? value : "" });
        }
        var pack = new DataConfig(MasqueradeIds.Pack, DataType.CardPack);
        var legacy = new DataConfig(MasqueradeIds.Prefix + "unity", DataType.Card);
        legacy.Vars["Tag"] = "Burnout,Customized";
        legacy.Vars.Remove(MasqueradeKeywordMigration.Marker);
        legacy.scriptExecutor.RunScript("InitScript");
        Check(DictionaryUtil.ContainsToken(legacy.Vars["Tag"], "千面") && DictionaryUtil.ContainsToken(legacy.Vars["Tag"], "诸我")
            && DictionaryUtil.ContainsToken(legacy.Vars["Tag"], "Customized"), "legacy card migration adds keywords and preserves existing tags");
        legacy.Vars["Tag"] = "Customized";
        legacy.scriptExecutor.RunScript("InitScript");
        Check(legacy.Vars["Tag"] == "Customized", "migration does not undo later deliberate keyword removal");
        Check(legacy.data["Rarity"] == "3", "unity uses rarity three");
        Check(pack.data["Name"].Contains("千面"), "native pack is discoverable");
        var record = new DataConfig(MasqueradeIds.RecordBuff, DataType.Buff);
        for (var frame = 0; record.isCompiling && frame < 300; frame++) yield return null;
        record.scriptExecutor.RunScript("InitScript");
        Check(record.Vars.TryGetValue("DesVal1", out var query) && !string.IsNullOrWhiteSpace(query), "native record query is initialized");
        Check(record.data["UpperBound"] == "99" && record.data["Name"] == "诸相", "aspects name and cap use the new contract");
        Check(TerriasResourceCache.Load<Sprite>(record.data["Icon"])?.texture.width == 32, "aspects native icon is 32 pixels");
        foreach (var id in new[] { "buff_extraordinary", "buff_impregnable", "buff_toxin", "buff_burn" })
        {
            var buff = new DataConfig(id, DataType.Buff);
            Check(buff.data.ContainsKey("ReducePerTurn") && int.Parse(buff.data["UpperBound"]) > 0, "supported native buff resolves: " + id);
        }
        Check(!MasqueradeStatusApi.CanAct(null), "menu context cannot mutate battle state");
        Check(MasqueradeApplication.Recorded(null) == null, "query outside battle does not manufacture a record");
        yield return Combat();
        Finish(null);
    }

    private void Check(bool passed, string name)
    {
        if (!passed) throw new InvalidOperationException(name);
        checks.Add(name);
    }

    private void Finish(string? error)
    {
        if (complete) return;
        complete = true;
        File.WriteAllText(Path.Combine(Output, "report.json"), JsonConvert.SerializeObject(new
        {
            success = error == null, checks, cards, error, stage,
            product = typeof(Terrias.Dll.Entry).Assembly.Location,
            evidence = "Isolated current native host. Real battle objects, native TrueUse and selection controls, buff effects, native save round-trip, combat-only deck conversion, and next-battle restoration. Two-peer transport and subjective balance are not covered."
        }, Formatting.Indented));
        Application.Quit(error == null ? 0 : 1);
    }
}
