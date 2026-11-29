using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    public void AfterDamage(long owner, int damage, bool ignoreDefend, string source)
    {
        if (Bool(owner, "unit/isFightPlayer") && Int(owner, "status/maxHp") > 0 && (float)damage >= Int(owner, "status/maxHp") * .3f) PlayNarration(new[] { 19, 20 }, false);
        if (!ignoreDefend || Int(owner, "status/curHp") > 0) return;
        var achievement = source == "luckycard_4" ? "achievement_die_by_alchemy" : source == "relic_5" || source == "relic_28" || source == "relic_52" ? "achievement_die_by_contract" : "";
        if (achievement.Length == 0) return;
        var key = "account/gain/" + achievement; if (state.Entities[adventure].Fields.TryGetValue(key, out var old) && old.AsInt32() == -999) return;
        Write(adventure, key, StateValue.Int32(1)); Trace("account:achievement-progress:" + achievement);
    }
    private float ScaledTime => Field(battle, "clock/scaledTime").AsFloat32();
    private bool NarrationSuppressed(string timing) => state.Entities[battle].Fields.TryGetValue("narration/suppress/" + timing, out var until) && ScaledTime <= until.AsFloat32();
    private void Caption(JObject row, string speaker, string path)
    {
        var text = (string?)row["localizedText"] ?? (string?)row["fields"]?["Text"] ?? "";
        if (!string.IsNullOrWhiteSpace(text) && Bool(battle, "presentation/captionPresent"))
        {
            var caption = NativePresentationTimeline.Request(state, battle, "narration-caption", (text.Length > 20 ? 5f : 3f) + 2f, "");
            Write(caption, "text", StateValue.Text(text)); Write(caption, "speaker", StateValue.Text(speaker)); Write(caption, "path", StateValue.Text(path));
        }
        Trace("presentation:vocal:" + speaker + ":" + path);
    }
    private void PlayNarration(IEnumerable<int> ids, bool chance)
    {
        if (!Bool(battle, "presentation/audioPresent")) return;
        if (chance && NativeCapturedRandom.UnityValue(state) >= .1f) return;
        var candidates = new List<JObject>();
        foreach (var id in ids)
        {
            var row = definitions.Values.FirstOrDefault(d => (string?)d["type"] == "Narration" && (string?)d["id"] == "narration_" + id);
            if (row != null && !string.IsNullOrWhiteSpace((string?)row["fields"]?["Path"])) candidates.Add(row);
        }
        if (candidates.Count == 0) return;
        var selected = candidates[NativeCapturedRandom.UnityRange(state, 0, candidates.Count)]; Caption(selected, "Krisna", (string)selected["fields"]!["Path"]!);
    }
    private bool PlayRoleVocal(long owner, string timing, string condition = "")
    {
        if (!Bool(battle, "presentation/audioPresent") || Field(adventure, "account/settings/角色配音").AsText() == "关闭") return false;
        var location = Field(owner, "unit/vocalLocation").AsText(); if (string.IsNullOrWhiteSpace(location)) return false;
        var actualTiming = condition == "AttackPhysical" || condition == "AttackMagic" || condition == "Buff" ? condition : timing;
        var actualCondition = actualTiming == condition ? "" : condition;
        var rows = definitions.Values.Where(d => (string?)d["type"] == "Narration" && ((string?)d["id"] ?? "").StartsWith("role_narration_", StringComparison.OrdinalIgnoreCase))
            .OrderBy(d => (int)d["ordinal"]!).Where(d => string.Equals((string?)d["fields"]?["VocalLocation"] ?? "", location, StringComparison.OrdinalIgnoreCase) &&
                string.Equals((string?)d["fields"]?["State"], actualTiming, StringComparison.OrdinalIgnoreCase) &&
                string.Equals((string?)d["fields"]?["Condition"] ?? "", actualCondition, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace((string?)d["fields"]?["Path"])).ToArray();
        if (rows.Length == 0) return false;
        if (NativeCapturedRandom.UnityValue(state) >= (actualTiming == "Dead" ? 1f : .1f)) return false;
        var key = Id(owner) + ":" + location + ":" + actualTiming;
        if (state.Entities[battle].Fields.TryGetValue("narration/last/" + key, out var last) && ScaledTime - last.AsFloat32() < 3f) return false;
        var selected = rows[NativeCapturedRandom.UnityRange(state, 0, rows.Length)]; Caption(selected, Id(owner), (string)selected["fields"]!["Path"]!);
        Write(battle, "narration/last/" + key, StateValue.Float32(ScaledTime)); Write(battle, "narration/suppress/" + actualTiming, StateValue.Float32(ScaledTime + 10f)); return true;
    }
    private void PlayDeathVocal(long owner)
    {
        foreach (var ally in Field(battle, "roster/players").AsReferences().Where(id => id != owner))
            if (state.Entities[ally].Fields.TryGetValue("unit/localizedName", out var name) && !string.IsNullOrWhiteSpace(name.AsText()) && PlayRoleVocal(owner, "Dead", "PartnerFail:" + name.AsText())) return;
        PlayRoleVocal(owner, "Dead");
    }
    private void PlayWinNarration()
    {
        if (NarrationSuppressed("Win")) return;
        var enemies = Field(battle, "enemy/levelEnemyIds").AsText().Replace(" ", "").Split(',');
        if (enemies.Contains("enemy_10003")) PlayNarration(new[] { 7 }, true);
        else if (enemies.Contains("enemy_10007")) PlayNarration(new[] { 11 }, true);
        else if (enemies.Any(id => id == "enemy_10048" || id == "enemy_*10051" || id == "enemy_*10052")) PlayNarration(new[] { 15, 16 }, true);
    }
}
