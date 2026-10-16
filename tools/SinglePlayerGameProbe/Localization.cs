using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AuraToolsExp.Dll.Modules;
using AuraToolsExp.Dll.Modules.Contracts;
using AuraToolsExp.Dll.Features.Settings;
using Terrias.Dll.Application;
using Terrias.Dll.GameApi;
using Terrias.Dll.Hooks.Ui;
using Terrias.Dll.Hooks;
using Data.Save;
using Terrias.Dll.Infrastructure;
using Terrias.Dll.Mechanics;
using UnityEngine;
using UnityEngine.UI;
using Witch;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;

namespace SinglePlayerGameProbe;

public sealed partial class Probe
{
    private readonly Dictionary<string,string[]> localizationSurfaces = new();

    private IEnumerator Localization()
    {
        Screen.SetResolution(1600,900,false);
        SetLocale("en");
        yield return Settle();
        var chooser = UIManager.Instance.ShowUI<ModeChoiceUI>("ModeChoiceUI");
        chooser.Init(false);
        yield return new WaitForSecondsRealtime(1);
        foreach (var pair in new[] { ("Terrias_SolarMemoryMode", "Solar Memory"), ("Terrias_EndlessSeaMode", "Endless Abyss") })
        {
            var entry = chooser.GetComponentsInChildren<Transform>(true).First(t => t.name == pair.Item1);
            Check(entry.Find("TerriasTitle")?.GetComponent<Text>()?.text == pair.Item2, "English mode title: " + pair.Item2);
            Check(!entry.Find("Normal/Title").gameObject.activeSelf, "Chinese title art hidden: " + pair.Item2);
            EnglishSurface(entry.gameObject, pair.Item1);
        }
        yield return Screenshot("english-mode-menu");
        SetLocale("zh-CN"); yield return null;
        SetLocale("en"); yield return null;
        Check(chooser.GetComponentsInChildren<Text>().Any(t => t.text == "Solar Memory"), "mode title updates after changing language twice");
        chooser.Close();

        var settings = UIManager.Instance.ShowUI<SettingUI>("SettingUI");
        yield return Settle();
        Call(typeof(AuraToolsSettingsRuntime), "ShowAuraPanel");
        yield return Settle();
        var toolbox = settings.GetComponentsInChildren<Transform>(true).First(t => t.name == "ToolboxWorkspace");
        EnglishSurface(toolbox.gameObject, "toolbox-home");
        yield return Screenshot("english-toolbox");
        var modules = AuraToolModuleHost.Catalog.VisibleModules.Where(m => m.Descriptor.HasSettingsPage).ToArray();
        details["localizationExpectedModules"] = modules.Select(m => m.Descriptor.ModuleId).ToArray();
        foreach (var module in modules)
        {
            var page = module.CreateSettingsPage();
            Check(page != null, "English settings factory available: " + module.Descriptor.ModuleId);
            page!.Build(new AuraToolSettingsPageContext(settings.transform)); page.Activate();
            yield return Settle();
            var windows = settings.GetComponentInParent<Canvas>().rootCanvas.GetComponentsInChildren<MonoBehaviour>()
                .Where(c => c.GetType().Name == "AuraToolsWindowHost").OrderBy(c => c.GetComponent<Canvas>().sortingOrder).ToArray();
            Check(windows.Length > 0, "English settings window opens: " + module.Descriptor.ModuleId);
            EnglishSurface(windows.Last().gameObject, module.Descriptor.ModuleId);
            if (module.Descriptor.ModuleId == "gameplay.custom-cards") yield return Screenshot("english-card-workshop");
            page.Deactivate(); page.Dispose();
            yield return Settle();
        }
        settings.Close();

        yield return Bootstrap();
        SetLocale("en");
        var eligibility = EnemyCatalogApi.InspectConfiguredProfile("base-game", "enemy_10009", "enemy_10009", "english-ui");
        Check(eligibility.Eligible && eligibility.Snapshot != null, "English Spirit fixture resolves native species");
        var capture = SpiritCollectionApi.RecordCapture(eligibility.Snapshot!, "english-ui-capture", 60);
        Check(capture.Success && capture.Instance != null, "English Spirit fixture saved in isolated profile");
        SpiritCollectionService.SetDefaultParty(new[] { capture.Instance!.SpiritUid }, capture.Instance.SpiritUid);
        SpiritManagementPanel.OpenWarehouse(); yield return Settle();
        var warehouse = GameObject.Find("Terrias_SpiritManagementPanel");
        EnglishSurface(warehouse, "spirit-warehouse");
        ButtonWithLabel(warehouse,"Training").onClick.Invoke(); yield return Settle();
        EnglishSurface(warehouse, "spirit-training");
        yield return Screenshot("english-spirit-training");
        TruthCurrencyApi.Refund(1000);
        var draw = SpiritArtifactApplicationService.DrawTen();
        Check(draw.Success, "isolated artifact draw succeeds: " + draw.Reason);
        ButtonWithLabel(warehouse,"Artifacts").onClick.Invoke(); yield return Settle();
        EnglishSurface(warehouse, "spirit-artifacts");
        warehouse.GetComponentsInChildren<MonoBehaviour>().First(c => c.GetType().Name == "SpiritArtifactCellView")
            .GetComponentInChildren<Button>().onClick.Invoke();
        yield return Settle();
        EnglishSurface(warehouse,"spirit-artifact-details");
        ButtonWithLabel(warehouse,"Equip").onClick.Invoke(); yield return Settle();
        Check(ButtonWithLabel(warehouse,"Unequip") != null,"English artifact equip control commits its operation");
        yield return Screenshot("english-artifacts");
        SpiritManagementPanel.Close();
        FamiliarBlessingCodexPanel.Open(); yield return Settle();
        EnglishSurface(GameObject.Find("Terrias_FamiliarBlessingCodexPanel"), "familiar-blessings");
        yield return Screenshot("english-familiar-blessings");
        FamiliarBlessingCodexPanel.Close("localization-acceptance");
        details["localizationSurfaces"] = localizationSurfaces;
        details["scope"] = "English mode titles, language switching, every registered tool settings page, Spirit inventory/training/artifacts and Familiar blessing codex in an isolated native game. Full campaign completion is covered by separate scenarios.";
    }

    private static void SetLocale(string locale)
    {
        Singleton<GameRuntimeData>.Instance.settingTable.ChangeLanguage(locale == "en" ? "English" : "简体中文");
        Globals.Language = locale;
        Singleton<EventCenter>.Instance.EventTrigger(LanguageEvent.LanguageChange.ToString());
    }

    private IEnumerator LocalizationMode(bool solar)
    {
        SetLocale("en");
        if (solar)
        {
            yield return Bootstrap("career_1", chooser => SolarMemoryRunLauncher.Start(chooser, new List<string>()), true);
            yield return new WaitForSecondsRealtime(4);
            SolarMemoryFlowApi.StartOrResumePreparation();
            yield return Until(() => GameObject.Find("TerriasSolarMemoryStarterDeck") != null, "English Solar Memory starting deck");
            var deck = GameObject.Find("TerriasSolarMemoryStarterDeck");
            EnglishSurface(deck, "solar-starting-deck");
            yield return Screenshot("english-solar-deck");
            ButtonWithLabel(deck,"Keep Default").onClick.Invoke();
            yield return Until(() => SolarMemorySetupFlowRuntime.IsOriginWindowOpen, "English Origin allocation");
            var origin = GameObject.Find("Terrias_SolarMemoryOriginSetup");
            EnglishSurface(origin, "solar-origins");
            yield return Screenshot("english-solar-origins");
            var plus = origin.GetComponentsInChildren<Button>().Where(button => Label(button) == "++").ToArray();
            for (var pass=0;pass<10;pass++) foreach(var button in plus) button.onClick.Invoke();
            ButtonWithLabel(origin,"Confirm").onClick.Invoke();
            yield return Until(() => GameObject.Find("Terrias_SolarMemoryBlessingPicker") != null, "English blessing selection");
            var blessings = GameObject.Find("Terrias_SolarMemoryBlessingPicker");
            EnglishSurface(blessings,"solar-blessings");
            yield return Screenshot("english-solar-blessings");
            ButtonWithLabel(blessings,"Auto-Fill").onClick.Invoke(); yield return null;
            ButtonWithLabel(blessings,"Confirm").onClick.Invoke();
            yield return Until(SolarMemoryFlowApi.IsPreparationComplete,"English preparation submitted",25);
            Check(RoleTable.Instance.blessingConfigs.Count >= SolarMemoryBlessingPickerRuntime.TotalBlessingQuota,
                "English preparation grants the actual blessing quota");
        }
        else
        {
            yield return Bootstrap("career_1", chooser =>
            {
                var save = EndlessSeaRunLauncher.CreateSave(); GameSaveManager.Select(save);
                typeof(EndlessSeaRunLauncher).GetMethod("LaunchSelectedSave",All)!.Invoke(null,new object[]{chooser,save});
            });
            yield return new WaitForSecondsRealtime(4);
            yield return Until(() => GameObject.Find("TerriasEndlessSeaIntroBoard") != null,"English Endless Abyss introduction");
            var intro = GameObject.Find("TerriasEndlessSeaIntroBoard");
            EnglishSurface(intro,"endless-introduction");
            yield return Screenshot("english-endless-introduction");
            var themes = intro.GetComponentsInChildren<Button>().Where(button => button.name.StartsWith("Theme",StringComparison.Ordinal)).ToArray();
            Check(themes.Length>0,"English starting themes use production controls");
            themes[0].onClick.Invoke();
            yield return Until(() => GameObject.Find("TerriasEndlessSeaIntroBoard") == null,"English theme applied");
            Check(RoleTable.Instance.cardList.Count == EndlessSeaStarterDeckCatalog.DeckSize,"English theme applies the complete starting deck");
        }
        details["localizationSurfaces"] = localizationSurfaces;
    }

    private void EnglishSurface(GameObject root, string name)
    {
        Check(root != null, "localization surface exists: " + name);
        var texts = root!.GetComponentsInChildren<Text>().Where(t => t.isActiveAndEnabled).Select(t => t.text)
            .Concat(root.GetComponentsInChildren<TMPro.TMP_Text>().Where(t => t.isActiveAndEnabled).Select(t => t.text))
            .Where(t => !string.IsNullOrWhiteSpace(t)).Distinct().ToArray();
        localizationSurfaces[name] = texts;
        details["localizationSurfaces"] = localizationSurfaces;
        var untranslated = texts.Where(t => Regex.IsMatch(Regex.Replace(t, "<[^>]*>", ""), @"[\p{IsCJKUnifiedIdeographs}]")).ToArray();
        Observe(untranslated.Length == 0, "English text on " + name + (untranslated.Length == 0 ? "" : ": " + string.Join(" | ",untranslated)));
    }
}
