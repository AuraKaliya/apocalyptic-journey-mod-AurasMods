using AuraToolsExp.Dll.Infrastructure;
using AuraToolsExp.Dll.Features.CustomCards;

internal static partial class AuraToolsTestSuite
{
    internal static void TestEnglishLocalization()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "AuraToolsExp", "localization.registry.json"))) root = root.Parent;
        if (root == null) throw new InvalidOperationException("Repository localization catalog not found.");
        var locale = "en-US";
        AuraToolsText.Load(Path.Combine(root.FullName, "AuraToolsExp", "localization.registry.json"), () => locale);
        Check("Card Workshop", AuraToolsText.Text("卡牌工坊"));
        Check("Relics 3/6", AuraToolsText.Text("遗物 {0}/6", 3));
        Check("Deal 12 normal damage to Ada.", AuraToolsText.Text("对{0}造成 {1} 点普通伤害。", "Ada", 12));
        Check("{buff_burn} 12.5", AuraToolsText.Text("{buff_burn} {0:0.0}", 12.5));
        Check("{1}", AuraToolsText.Text("{0}", "{1}"));
        Check("玩家的自定义作品", AuraToolsText.Text("玩家的自定义作品"));
        locale = "zh-Hans";
        Check("卡牌工坊", AuraToolsText.Text("Card Workshop"));
        Check("施加已有状态", CustomCardNames.Name(CardEffectKind.AddBuff, CustomCardNames.Effects));
        var document = CardBlueprintTemplates.Create(0);
        var savedName = document.Name;
        var cache = new CardBlueprintCompilationCache();
        var chinese = cache.Get(document);
        locale = "en-US";
        Check("Apply Existing Buff", CustomCardNames.Name(CardEffectKind.AddBuff, CustomCardNames.Effects));
        var english = cache.Get(document);
        if (cache.CompilationCount != 2 || chinese.Description == english.Description)
            throw new InvalidOperationException("Changing language must refresh the generated card description.");
        if (chinese.Scripts.Any(pair => english.Scripts[pair.Key] != pair.Value))
            throw new InvalidOperationException("Changing language must not change executable card scripts.");
        Check(savedName, document.Name);
        Check("Apply 2 stacks of 「Known Buff」 to Ada.", CustomCardDescription.Effect(CardEffectKind.AddBuff,"Ada","2","Known Buff"));
        locale = "zh-Hans";
        static void Check(string expected, string actual)
        {
            if (expected != actual) throw new InvalidOperationException("Localization: expected '" + expected + "', got '" + actual + "'.");
        }
    }
}
