using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.Settings;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.StarterDeck;

public static class AuraToolsStarterDeckSettingsPage
{
    public static void Show(Transform parent)
    {
        var window = AuraToolsUi.CreateOverlay("AuraTools.CustomStartSettings", parent, TextCatalog.Text("自定义开局"));
        var settings = AuraToolsConfigService.MatchExperience.StarterDeck;
        settings.Normalize();
        var content = AuraToolsUi.CreateScroll(window.transform, "CustomStartSettings");
        var sheet = ToolboxDetailUi.FormSheet(content, "StarterDeck");
        var group = ToolboxDetailUi.FormGroup(sheet, TextCatalog.Text("配置范围"));
        var mode = ToolboxDetailUi.Actions(ToolboxDetailUi.Field(group, TextCatalog.Text("应用方式"), TextCatalog.Text("选择全局配置，或按角色使用各自配置。")), "StarterMode");
        Button? global = null, role = null;
        void Refresh()
        {
            ToolboxDetailUi.Selected(global, settings.Mode == StarterDeckModes.Global);
            ToolboxDetailUi.Selected(role, settings.Mode == StarterDeckModes.RoleSpecific);
        }
        void Select(string next) { settings.Mode = next; AuraToolsConfigService.SaveStarterDeck(); Refresh(); }
        global = AuraToolsUi.AddButton(mode, TextCatalog.Text("全局配置"), () => Select(StarterDeckModes.Global), 144, 40);
        role = AuraToolsUi.AddButton(mode, TextCatalog.Text("按角色配置"), () => Select(StarterDeckModes.RoleSpecific), 144, 40);
        Refresh();
        var loadout = ToolboxDetailUi.FormGroup(sheet, TextCatalog.Text("开局内容"));
        var globalField = ToolboxDetailUi.Field(loadout, TextCatalog.Text("全局配置"), TextCatalog.Text("卡牌留空时采用游戏默认；遗物留空时开局清空。"));
        AuraToolsUi.AddText(globalField, TextCatalog.Text("卡牌 {0}/15 · 遗物 {1}/6", settings.GlobalProfile.CardIds.Count, settings.GlobalProfile.RelicIds.Count),
            16, TextAnchor.MiddleLeft, AuraToolsUi.Text, 32, 1);
        AuraToolsUi.AddButton(globalField, TextCatalog.Text("编辑全局"), () => AuraToolsStarterDeckEditor.ShowGlobal(window.transform), 112, 40);
        var roleField = ToolboxDetailUi.Field(loadout, TextCatalog.Text("角色本地覆盖"));
        var roleActions = ToolboxDetailUi.Actions(roleField, "StarterRoles");
        AuraToolsUi.AddText(roleActions, TextCatalog.Text("{0} 个角色配置", settings.Roles.Count), 16, TextAnchor.MiddleLeft, AuraToolsUi.Text, 40, 1);
        AuraToolsUi.AddButton(roleActions, TextCatalog.Text("管理角色"), () => AuraToolsStarterDeckRoleManager.Show(window.transform), 112, 40);
    }
}
