using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;

namespace Aura.Stage02.Tests
{
    public static partial class TransactionContractChecks
    {
        internal static void MediaIdentities(string root)
        {
            using var f = new Fixture(Path.Combine(root,"media-identities"),provider:"AuraTools");
            RegisterProduct(f,"AuraTools","AuraTools.Storage.LegacySettings");
            JObject Read(string kind,string id,string json) => Import(f,kind,id,Encoding.UTF8.GetBytes(json));

            const string oldSkin = "Terrias:Terrias_wuna_wuna:Terrias.Terrias_wuna_wuna.summer_cool";
            const string target = "AuraToolsExp:Terrias_wuna_wuna:AuraToolsExp.Terrias_wuna_wuna.summer_cool";
            var skin = Read("SkinSettings","user-skin","{\"schemaVersion\":3,\"candidateSelectionConfigured\":true,\"enabledSkinIds\":[\"" +
                oldSkin + "\",\"custom:missing\"],\"resourceOverrides\":{\"" + oldSkin + "\":false}}");
            Check((string?)skin["enabledSkinIds"]![0] == target && (string?)skin["enabledSkinIds"]![1] == "custom:missing" &&
                (bool?)skin["candidateSelectionConfigured"] == true && (bool?)skin["resourceOverrides"]![target] == false,
                "Legacy skin binding or unavailable selection lost.");
            var audio = Read("AudioSettings","user-audio","{\"schemaVersion\":5,\"cardUse\":{\"enabled\":false},\"voice\":{\"bindings\":" +
                "{\"AuraToolsExp.Terrias.voice\":{\"resourcePath\":\"Audio/Voice/AuraToolsExp/a.wav\"}}},\"extra\":{\"test\":1}}");
            var voice = audio["voice"]!["bindings"]!["Terrias:Terrias.voice"];
            Check((bool?)audio["cardUse"]!["enabled"] == false && (string?)voice?["providerId"] == "Terrias:Terrias.voice" &&
                (string?)voice?["resourcePath"] == "Audio/Voice/Terrias/a.wav" && (int?)audio["extra"]!["test"] == 1,
                "Explicit audio choice, voice provider/path or unknown metadata lost.");
            string path = Path.Combine(ProjectRoot(),"src/tests/Fixtures/SaveFiles/Legacy/SkillCgSettings-v1.json");
            var cg = Import(f,"SkillCgSettings","user-cg",File.ReadAllBytes(path));
            Check((string?)cg["manualRoleEntries"]![0]!["resource"] == "CG/AuraToolsExp/Roles/1/skill_cg.png" &&
                (string?)cg["roleSelections"]!["skill|career_1|careercard_1"] == "AuraToolsExp:user.legacy.career_1.1" &&
                (string?)cg["manualRoleEntries"]![1]!["skillId"] == "careercard_4" &&
                (double?)cg["manualRoleEntries"]![0]!["presentation"]!["hold"] == 1.0, "CG role, selection or timings lost.");
        }
    }
}
