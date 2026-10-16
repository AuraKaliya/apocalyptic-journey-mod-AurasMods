using System;
using System.Collections.Generic;
using System.IO;
using Terrias.Dll.GameApi;
using Terrias.Dll.Mechanics;
using Terrias.Dll.Infrastructure;

internal static partial class Program
{
    private static void TestEnglishLocalizationCatalog()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Terrias", "localization.registry.json"))) root = root.Parent;
        if (root == null) throw new InvalidOperationException("Repository localization catalog not found.");
        TerriasTextCatalog.Load(new Witch.Mod.ModConfig { DirectoryName = Path.Combine(root.FullName, "Terrias") }, () => TerriasLanguageApi.CurrentLocale);
        TerriasLanguageApi.CurrentLocale = "en-US";
        Equal("Solar Memory", TerriasTextCatalog.Text("日耀回忆"), "mode menu has an English title");
        Equal("Floor 7 · Choose 1 reward", TerriasTextCatalog.Text("第 {0} 层 · 选择 1 项奖励", 7), "whole-message numeric substitution");
        Equal("At combat start, gain 2 {buff_evergreen}.", TerriasTextCatalog.Text("战斗开始时，获得2层{buff_evergreen}。"), "blessing localization preserves native effect tokens before parsing");
        Equal("Main Stat", TerriasTextCatalog.Text("主词条"), "artifact labels are translated");
        Equal("Magic", TerriasTextCatalog.Text("魔力"), "Chinese sources win over colliding Japanese aliases");
        Equal("Mana", TerriasTextCatalog.Text("魔能"), "Magic and Mana remain distinct stats");
        Equal("Apply 4 Burn to the target enemy.", TerriasTextCatalog.Text("为目标敌人施加4层灼烧。"), "Spirit registry descriptions are translated");
        Equal("x {buff_burn} 12.5  A", TerriasLocalizedText.FormatValues("x {buff_burn} {0:0.0} {1,2}", 12.5, "A"), "formatting preserves markup and honors number formats and alignment");
        Equal("{1}", TerriasLocalizedText.FormatValues("{0}", "{1}"), "inserted values are never recursively formatted");
        Equal("player 自定义 name", TerriasTextCatalog.Text("player 自定义 name"), "unregistered player text is preserved");
        TerriasLanguageApi.CurrentLocale = "zh-Hans";
        Equal("日耀回忆", TerriasTextCatalog.Text("Solar Memory"), "cached static aliases follow a language change");
    }
}

namespace Terrias.Dll.GameApi
{
    public static class TerriasLanguageApi
    {
        public static string CurrentLocale { get; set; } = "zh-Hans";
    }
}
