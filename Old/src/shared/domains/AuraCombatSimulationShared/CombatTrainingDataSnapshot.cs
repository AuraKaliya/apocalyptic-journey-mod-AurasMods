using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraCombatSimulation.Shared;

/// <summary>Portable observations from a loaded game. These are data, never executable training rules.</summary>
public sealed class CombatTrainingDataSnapshot
{
    public int SchemaVersion { get; set; } = 2;
    public string GameBuild { get; set; } = "";
    public DateTime ExportedAtUtc { get; set; }
    public Dictionary<string, List<Dictionary<string, string>>> Tables { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
    public List<CombatTrainingSubjectSource> Subjects { get; set; } = new();
}

public sealed class CombatTrainingSubjectSource
{
    public string Kind { get; set; } = "";
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string OwnerModId { get; set; } = "";
    public Dictionary<string, string> Fields { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class CombatTrainingSubjectCandidate
{
    public string Kind { get; set; } = "";
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string OwnerModId { get; set; } = "";
    public bool Supported { get; set; }
    public string Reason { get; set; } = "";
}

/// <summary>Discovery intersects the exported subjects with the trainer's supported semantic catalog.</summary>
public sealed class CombatTrainingDataCatalog
{
    public CombatGameSubjectCatalog Catalog { get; } = new();
    public List<CombatTrainingSubjectCandidate> Candidates { get; } = new();

    public static CombatTrainingDataCatalog Build(CombatTrainingDataSnapshot snapshot, CombatGameSubjectCatalog supported)
    {
        if (snapshot == null || snapshot.SchemaVersion < 1 || snapshot.SchemaVersion > 2)
            throw new InvalidOperationException("不支持这份游戏基础数据的版本。");
        if (snapshot.Tables == null || snapshot.Subjects == null || string.IsNullOrWhiteSpace(snapshot.GameBuild))
            throw new InvalidOperationException("游戏基础数据缺少版本或目录。");
        var result = new CombatTrainingDataCatalog();
        result.Catalog.CatalogId = "game-export";
        result.Catalog.GameBuild = snapshot.GameBuild;
        var sources = snapshot.Subjects.Count > 0 ? snapshot.Subjects : LegacySubjects(snapshot);
        if (sources.Any(item => item == null || string.IsNullOrWhiteSpace(item.Id) || item.Fields == null)
            || sources.GroupBy(item => item.Kind + "/" + item.Id, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
            throw new InvalidOperationException("导出目录包含空项或重复身份，未替换当前数据。");
        foreach (var source in sources)
        {
            if (source.Kind != "Career" && source.Kind != "Partner" && source.Kind != "CardPack") continue;
            var candidate = new CombatTrainingSubjectCandidate
            {
                Kind = source.Kind, Id = source.Id, OwnerModId = source.OwnerModId,
                DisplayName = string.IsNullOrWhiteSpace(source.DisplayName) ? source.Id : source.DisplayName,
                Reason = "已识别；训练器尚未提供对应机制。"
            };
            var role = supported.Roles.FirstOrDefault(item => item.Id.Equals(source.Id, StringComparison.OrdinalIgnoreCase));
            var familiar = supported.Familiars.FirstOrDefault(item => item.Id.Equals(source.Id, StringComparison.OrdinalIgnoreCase));
            var pack = supported.CardPacks.FirstOrDefault(item => item.Id.Equals(source.Id, StringComparison.OrdinalIgnoreCase));
            if (source.Kind == "Career" && role != null)
            {
                // Career tables expose SkillScript; the frozen simulation catalog calls it FightScript.
                // Retain FightScript for already exported normalized training data.
                var scriptKey = source.Fields.Keys.FirstOrDefault(key => key.Equals("SkillScript", StringComparison.OrdinalIgnoreCase))
                    ?? source.Fields.Keys.FirstOrDefault(key => key.Equals("FightScript", StringComparison.OrdinalIgnoreCase));
                var fight = scriptKey == null ? "" : Field(source.Fields, scriptKey);
                var skillReferences = new[] { Field(source.Fields, "Skill1"), Field(source.Fields, "Skill2") }.Where(id => id.Length > 0);
                var hasSkillReferences = source.Fields.Keys.Any(key => key.Equals("Skill1", StringComparison.OrdinalIgnoreCase));
                if (scriptKey == null)
                    candidate.Reason = "缺少角色脚本，无法核对训练机制；请重新导出完整数据。";
                else if (CanonicalScript(fight) != CanonicalScript(role.FightScript))
                    candidate.Reason = "角色脚本与训练器机制不同，需要更新训练支持。";
                else if (hasSkillReferences && !new HashSet<string>(skillReferences, StringComparer.OrdinalIgnoreCase).SetEquals(role.SkillCardIds))
                    candidate.Reason = "角色技能与训练目录不同，需要更新训练支持。";
                else
                {
                    result.Catalog.Roles.Add(new CombatGameSubjectRole
                    {
                        Id = role.Id, DisplayName = candidate.DisplayName, MaximumHp = role.MaximumHp,
                        SkillCardIds = role.SkillCardIds.ToList(), SkillCooldownTurns = new(role.SkillCooldownTurns),
                        InitialSkillCooldownTurns = new(role.InitialSkillCooldownTurns), InitialVariables = new(role.InitialVariables),
                        InitialStatuses = new(role.InitialStatuses), NativeScriptHash = role.NativeScriptHash,
                        FightScript = role.FightScript, NativeManagedSkillCooldownIds = role.NativeManagedSkillCooldownIds.ToList(),
                        TransformRoleIds = role.TransformRoleIds.ToList()
                    });
                    candidate.Supported = true;
                }
            }
            else if (source.Kind == "Partner" && familiar != null)
            {
                var blessings = Field(source.Fields, "Bless");
                var ids = blessings.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries).Select(value => value.Trim());
                if (!new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase).SetEquals(familiar.BlessingIds))
                    candidate.Reason = "使魔祝福与训练器机制不同，需要更新训练支持。";
                else
                {
                    result.Catalog.Familiars.Add(new CombatGameSubjectFamiliar
                        { Id = familiar.Id, DisplayName = candidate.DisplayName, BlessingIds = familiar.BlessingIds.ToList() });
                    candidate.Supported = true;
                }
            }
            else if (source.Kind == "CardPack" && pack != null && source.Id != "cardpack_13")
            {
                result.Catalog.CardPacks.Add(new CombatGameSubjectCardPack
                    { Id = pack.Id, DisplayName = candidate.DisplayName, Required = pack.Required });
                candidate.Supported = true;
            }
            if (candidate.Supported) candidate.Reason = "训练器已支持；开始任务时仍需通过完整规则预检。";
            result.Candidates.Add(candidate);
        }
        if (result.Candidates.Count == 0) throw new InvalidOperationException("数据中没有角色、使魔或卡包目录。");
        result.Catalog.Normalize();
        return result;
    }

    public void ValidateSelection(CombatGameSubjectPreset selection)
    {
        if (!Catalog.Roles.Any(item => item.Id.Equals(selection.RoleId, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("请选择导出数据中受支持的角色。");
        if (!Catalog.Familiars.Any(item => item.Id.Equals(selection.PartnerId, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("请选择导出数据中受支持的使魔。");
        var missing = selection.EnabledRewardCardPackIds.Where(id => !Catalog.CardPacks.Any(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (missing.Length > 0) throw new InvalidOperationException("选中的卡包缺失或尚未支持：" + string.Join("、", missing));
    }

    private static List<CombatTrainingSubjectSource> LegacySubjects(CombatTrainingDataSnapshot snapshot)
    {
        var values = new List<CombatTrainingSubjectSource>();
        foreach (var kind in new[] { "Career", "Partner", "CardPack" })
        {
            var rows = snapshot.Tables.FirstOrDefault(pair => pair.Key.Equals(kind, StringComparison.OrdinalIgnoreCase)).Value;
            foreach (var row in rows ?? new List<Dictionary<string, string>>())
            {
                var id = Field(row, "Id");
                if (id.Length == 0) continue;
                values.Add(new CombatTrainingSubjectSource { Kind = kind, Id = id, DisplayName = Field(row, "Name"), Fields = row });
            }
        }
        return values;
    }

    private static string Field(IReadOnlyDictionary<string, string> row, string key) =>
        row.FirstOrDefault(pair => pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value?.Trim() ?? "";
    private static string CanonicalScript(string script) => (script ?? "").Replace("\r\n", "\n").Trim();
}
