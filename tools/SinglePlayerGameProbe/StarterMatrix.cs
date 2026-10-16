using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraToolsExp.Dll.Config;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch;
using Witch.UI;

namespace SinglePlayerGameProbe;

public sealed partial class Probe
{
    private IEnumerator OfflineReturn()
    {
        LobbyManager.Instance.QuitLobby(); GameApp.Instance.ReturnToMenu();
        yield return Until(() => !Mirror.NetworkClient.active && UIManager.Instance.canvasTf != null
            && (UIManager.Instance.GetUI<Witch.UI.Window.MapSelectUI>("MapSelectUI") == null
                || !UIManager.Instance.GetUI<Witch.UI.Window.MapSelectUI>("MapSelectUI").gameObject.activeInHierarchy)
            && Singleton<GameRuntimeData>.Instance.roleTable == null,
            "native owned adventure returns to an offline menu", 40);
    }

    private IEnumerator StarterMatrix()
    {
        var second = Environment.GetCommandLineArgs().Contains("-aura-probe-launch=1");
        var checkpoint = Path.Combine(Output, "starter-first.json");
        if (second)
            foreach (var proof in JObject.Parse(File.ReadAllText(checkpoint))["checks"]!.Values<string>().OfType<string>()) checks.Add(proof);
        var settings = AuraToolsConfigService.MatchExperience.StarterDeck;
        foreach (var career in new[] { second ? "career_17" : "career_1" })
        {
            settings.Enabled = true; settings.Mode = StarterDeckModes.RoleSpecific;
            settings.GlobalProfile.CardIds = new List<string> { "card_2" };
            var profile = StarterDeckLocalProfileSettings.CreateRole(career, career);
            profile.InheritCards = false; profile.InheritRelics = true;
            profile.CardIds = new List<string> { "card_1", "card_2", "card_1" };
            settings.Roles[career] = profile; AuraToolsConfigService.SaveMatchExperience();
            yield return Bootstrap(career, keepNativeDeck: true);
            var actual = RoleTable.Instance.cardList.Select(card => card.data["Id"]).ToArray();
            Check(actual.SequenceEqual(profile.CardIds), "native role-specific starter preserves ordered duplicate cards: " + career);
            var saved = GameSaveManager.GetNowSave();
            GameSaveManager.UpdateRoles(RoleTable.Instance); GameSaveManager.Save();
            var loaded = SaveInfo.Load(saved.Name);
            var role = loaded.roleTable[RoleTable.Instance.Id];
            Check(role.cardList.Select(card => card.data["Id"]).SequenceEqual(profile.CardIds),
                "native disk save keeps the final configured starter: " + career);
            yield return Battle();
            Check(RoleTable.Instance.cardList.Select(card => card.data["Id"]).SequenceEqual(profile.CardIds),
                "first native battle keeps the final configured starter: " + career);
            yield return ExitBattle();
            details[career] = new { actual, configured = profile.CardIds.ToArray() };
        }
        if (!second) File.WriteAllText(checkpoint, JsonConvert.SerializeObject(new { checks }));
        details["restartPending"] = !second; details["restartedProcess"] = second;
    }

    private IEnumerator StarterDefault()
    {
        var second = Environment.GetCommandLineArgs().Contains("-aura-probe-launch=1");
        var checkpoint = Path.Combine(Output, "starter-default-first.json");
        var settings = AuraToolsConfigService.MatchExperience.StarterDeck;
        settings.Enabled = second; settings.Mode = StarterDeckModes.Global;
        settings.GlobalProfile.CardIds.Clear(); AuraToolsConfigService.SaveMatchExperience();
        yield return Bootstrap("career_1", keepNativeDeck: true);
        var actual = RoleTable.Instance.cardList.Select(card => card.data["Id"]).ToArray();
        if (!second)
        {
            Check(actual.Length > 3 && !RoleTable.Instance.SpecialVarMap.ContainsKey("AuraTools.StarterDeckApplied"),
                "disabled custom starter preserves native default initialization");
            File.WriteAllText(checkpoint, JsonConvert.SerializeObject(new { checks, official = actual }));
        }
        else
        {
            var prior = JObject.Parse(File.ReadAllText(checkpoint));
            foreach (var proof in prior["checks"]!.Values<string>().OfType<string>()) checks.Add(proof);
            Check(actual.SequenceEqual(prior["official"]!.Values<string>()), "empty custom starter produces the same native default deck");
        }
        details["restartPending"] = !second; details["restartedProcess"] = second;
    }
}
