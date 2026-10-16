using AuraCombatSimulation.Shared;
using static CombatAiTestFixtures;

internal static class TrainingDataCatalogTests
{
    internal static void Run()
    {
        var supported = new CombatGameSubjectCatalog
        {
            Roles = new() { new() { Id = "career_1", DisplayName = "旧名称", FightScript = "AddShield(2);", MaximumHp = 100 } },
            Familiars = new() { new() { Id = "Partner_10001", BlessingIds = new() { "blessing_1" } } },
            CardPacks = new() { new() { Id = "cardpack_1", Required = true }, new() { Id = "cardpack_2", Required = true } }
        };
        var data = new CombatTrainingDataSnapshot { GameBuild = "test-build" };
        data.Subjects.Add(new() { Kind = "Career", Id = "career_1", DisplayName = "本次导出的角色", Fields = new() { ["FightScript"] = "AddShield(2);\r\n" } });
        data.Subjects.Add(new() { Kind = "Partner", Id = "Partner_10001", Fields = new() { ["Bless"] = "blessing_1" } });
        data.Subjects.Add(new() { Kind = "CardPack", Id = "cardpack_1" });
        data.Subjects.Add(new() { Kind = "CardPack", Id = "cardpack_2" });
        data.Subjects.Add(new() { Kind = "Career", Id = "mod.new-role", OwnerModId = "new-mod", DisplayName = "新角色" });
        var result = CombatTrainingDataCatalog.Build(data, supported);
        Assert(result.Catalog.Roles.Single().DisplayName == "本次导出的角色", "exported display name drives trainer choice");
        Assert(supported.Roles.Single().DisplayName == "旧名称", "catalog import never rewrites supported semantic source");
        Assert(result.Candidates.Count == 5 && !result.Candidates.Last().Supported, "new content is discovered and explicitly awaits semantic support");
        result.ValidateSelection(new CombatGameSubjectPreset());
        result.ValidateSelection(new() { RoleId = "CAREER_1", PartnerId = "PARTNER_10001", EnabledRewardCardPackIds = new() { "CARDPACK_1", "CARDPACK_2" } });
        Assert(true, "retained selections keep the catalog's case-insensitive identity semantics");
        Reject(() => result.ValidateSelection(new() { RoleId = "mod.new-role" }), "unsupported role cannot start a job");
        data.Subjects[0].Fields["FightScript"] = "AddShield(99);";
        var changed = CombatTrainingDataCatalog.Build(data, supported);
        Assert(changed.Catalog.Roles.Count == 0 && changed.Candidates[0].Reason.Contains("脚本"), "changed role code cannot inherit native training support by ID");
        data.Subjects[0].Fields["FightScript"] = "AddShield(2);";
        data.Subjects[0].Fields.Remove("FightScript");
        data.Subjects[0].Fields["SkillScript"] = "AddShield(2);";
        Assert(CombatTrainingDataCatalog.Build(data, supported).Catalog.Roles.Count == 1, "actual Career SkillScript field maps to frozen FightScript");
        data.Subjects[0].Fields["Skill1"] = "new-skill";
        Assert(CombatTrainingDataCatalog.Build(data, supported).Catalog.Roles.Count == 0, "changed skill references do not inherit training support");
        data.Subjects[0].Fields.Remove("Skill1");
        data.Subjects[0].Fields.Remove("SkillScript");
        data.Subjects[0].Fields["FightScript"] = "AddShield(2);";
        data.Subjects[0].Fields.Remove("FightScript");
        Assert(CombatTrainingDataCatalog.Build(data, supported).Catalog.Roles.Count == 0, "missing role script is not assumed compatible");
        data.Subjects[0].Fields["FightScript"] = "AddShield(2);";
        data.Subjects[1].Fields["Bless"] = "new-blessing";
        Assert(CombatTrainingDataCatalog.Build(data, supported).Catalog.Familiars.Count == 0, "changed familiar blessing is not silently replaced");
        data.Subjects[1].Fields["Bless"] = "blessing_1";
        data.Subjects.RemoveAt(3);
        Reject(() => CombatTrainingDataCatalog.Build(data, supported).ValidateSelection(new()), "missing mandatory pack blocks training");
        data.Subjects.Add(data.Subjects[0]);
        Reject(() => CombatTrainingDataCatalog.Build(data, supported), "duplicate identities reject entire import");
        Reject(() => CombatTrainingDataCatalog.Build(new() { SchemaVersion = 999 }, supported), "future schema does not pretend to be supported");
        var legacy = new CombatTrainingDataSnapshot { GameBuild = "legacy", SchemaVersion = 1,
            Tables = new() { ["Career"] = new() { new() { ["Id"] = "career_1", ["Name"] = "旧导出", ["FightScript"] = "AddShield(2);" } } } };
        Assert(CombatTrainingDataCatalog.Build(legacy, supported).Catalog.Roles.Single().DisplayName == "旧导出", "retained table-only exports still generate candidates");
    }

    private static void Reject(Action action, string contract)
    {
        try { action(); }
        catch (InvalidOperationException) { Assert(true, contract); return; }
        Assert(false, contract);
    }
}
