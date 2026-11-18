using Newtonsoft.Json.Linq;

namespace AuraToolsRuleAudit;

/// <summary>Evidence for the ordinary reward button and the native money setter it calls.</summary>
internal sealed class RewardMoneyQualification
{
    internal const string Root = "root:adventure/reward-money";
    internal const string Hooks = "runtime-hooks:" + Root;
    internal JObject Result { get; }
    internal IReadOnlyList<string> Files { get; }

    private RewardMoneyQualification(JObject result, IReadOnlyList<string> files)
    {
        Result = result;
        Files = files;
    }

    internal static RewardMoneyQualification Read(JObject baseline, JObject runtime, JObject compilation,
        string effectiveDirectory, string nativeDirectory, string comparisonDirectory)
    {
        var files = new List<string>();
        JObject ReadFile(string directory, string name)
        {
            var path = Path.Combine(directory, name);
            files.Add(path);
            return JObject.Parse(File.ReadAllText(path));
        }
        static void Require(bool condition, string detail)
        {
            if (!condition) throw new InvalidDataException(detail);
        }
        Require((string?)runtime["scopeRevision"] == "ordinary-native-scope-r3", "The money reward requires the corrected ordinary-native entry revision.");
        var native = ReadFile(nativeDirectory, "report.json");
        var environment = ReadFile(nativeDirectory, "environment-final.json");
        var package = ReadFile(nativeDirectory, "probe-receipt.json");
        var effectivePackage = ReadFile(effectiveDirectory, "probe-receipt.json");
        Require((bool?)native["success"] == true && (bool?)native["trainingEligible"] == false &&
                (bool?)environment["isolated"] == true && (bool?)environment["userProfileUnchanged"] == true &&
                (string?)package["packageTransactionId"] is string transaction && transaction.Length > 0 &&
                JToken.DeepEquals(package["packageTransactionId"], effectivePackage["packageTransactionId"]),
            "The reward observation and effective audit must use the same isolated product transaction.");
        var transitions = ReadFile(nativeDirectory, "world-transitions.json");
        var comparison = ReadFile(comparisonDirectory, "report.json");
        var claim = ((JArray)comparison["cases"]!).Single(row => (string?)row["id"] == "adventure-gold");
        var transition = ((JArray)transitions["cases"]!).Single(row => (string?)row["id"] == "adventure-gold");
        Require(JToken.DeepEquals(transitions["catalogue"]?["sha256"], compilation["archiveSha256"]),
            "The compared reward and compiled native rules must use the same rule archive.");
        Require((string?)transition["operation"] == "reward-money" && (string?)comparison["kind"] == "independent-adventure-comparison" &&
                (bool?)comparison["nativeOutcomeInjected"] == false && (bool?)comparison["trainingEligible"] == false &&
                (bool?)claim["success"] == true && (int?)claim["differences"] == 0 && (int?)claim["restores"] > 0 &&
                (bool?)claim["duplicateRejected"] == true && (bool?)claim["sourceUnchanged"] == true &&
                JToken.DeepEquals(comparison["inputManifestSha256"], FileHash(Path.Combine(nativeDirectory, "world-transitions.json"))),
            "The isolated reward transition must match independently through claim, restore and duplicate rejection.");
        foreach (var part in new[] { transition["before"]!, transition["after"]!, transition["frames"]!, transitions["catalogue"]! })
        {
            var name = (string)part["path"]!;
            Require(Path.GetFileName(name) == name && !name.Contains('/') && !name.Contains('\\'), "Invalid reward transition evidence name.");
            var path = Path.Combine(nativeDirectory, name);
            Require((string?)part["sha256"] == FileHash(path), "Reward transition evidence changed: " + name);
            files.Add(path);
        }

        JToken[] Entries(JObject inventory) =>
            ((JArray)((JArray)inventory["roots"]!).Single(row => (string?)row["key"] == Root)["methods"]!).ToArray();
        var entries = Entries(runtime);
        var callback = entries.Single(row => (string?)row["role"] == "registered-callback");
        Require(entries.Length == 3 && JToken.DeepEquals(new JArray(entries), new JArray(Entries(baseline))),
            "Clean and effective money reward entries differ.");
        var callbackBody = ((JArray)runtime["methods"]!).Single(row => JToken.DeepEquals(row["key"], callback["key"]));
        var calls = ((JArray)callbackBody["references"]!).Select(row => (string)row["member"]!).ToArray();
        Require(calls.Any(method => method.EndsWith(":RoleTable::set_Money", StringComparison.Ordinal)) &&
                calls.Any(method => method.EndsWith(":Witch.UI.Window.BattleRewardsUI::AnimationPlay", StringComparison.Ordinal)),
            "The registered claim body no longer matches the reviewed money and consume route.");

        // These types own the click, balance write, property subscriber, achievement and reward animations.
        var owners = new[] { "BattleRewardsUI", "RoleTable", "TopBarUI", "AchievementRuntimeService", "GameRuntimeData", "ButtonManager", "AnimationManager" };
        bool Relevant(string method) => owners.Any(owner => method.Contains(owner + "::", StringComparison.Ordinal) ||
            method.Contains(owner + "+", StringComparison.Ordinal));
        var hookRoutes = new[] { "RoleTable.get_Money", "RoleTable.set_Money", "RoleTable.ReturnMoneyCal", "RoleTable.OnPropertyChanged",
            "BattleRewardsUI.", "TopBarUI.OnRoleTableChanged", "AnimationManager.", "GameRuntimeData.Save", "AchievementRuntimeService." };
        JToken[] MoneyHooks(JObject inventory) => ((JArray)inventory["nativeModHooks"]!)
            .Where(row => hookRoutes.Any(route => ((string)row["key"]!).Contains(route, StringComparison.Ordinal))).ToArray();
        var hooks = MoneyHooks(runtime);
        Require(hooks.Length == 1 && JToken.DeepEquals(new JArray(hooks), new JArray(MoneyHooks(baseline))) &&
                (string?)hooks[0]["key"] == "After:RoleTable.set_Money" &&
                (string?)((JArray)hooks[0]["delegates"]!).Single()["method"] ==
                "Witch:0600298F:Witch.UI.Window.AchievementRuntimeService::OnMoneyChanged" &&
                !((JArray)runtime["patches"]!).Any(row => Relevant((string)row["method"]!)),
            "Effective reward, money or account hooks require semantic review.");
        return new RewardMoneyQualification(new JObject
        {
            ["kind"] = "ordinary-native-reward-money-evidence",
            ["root"] = Root,
            ["membershipComplete"] = true,
            ["nativeBehaviorMatched"] = true,
            ["effectiveHooksReviewed"] = true,
            ["entries"] = new JArray(entries),
            ["hooks"] = new JArray(hooks),
            ["transaction"] = package["packageTransactionId"],
            ["comparisonSha256"] = FileHash(Path.Combine(comparisonDirectory, "report.json"))
        }, files.Distinct(StringComparer.Ordinal).ToArray());
    }

    private static string FileHash(string path) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
}
