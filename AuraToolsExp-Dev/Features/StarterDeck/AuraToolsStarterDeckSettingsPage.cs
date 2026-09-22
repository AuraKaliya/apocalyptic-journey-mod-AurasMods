using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.Settings;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.StarterDeck;

public static class AuraToolsStarterDeckSettingsPage
{
    public static void Show(Transform parent)
    {
        var window = AuraToolsUi.CreateOverlay("AuraTools.CustomStartSettings", parent, "自定义开局");
        var settings = AuraToolsConfigService.MatchExperience.StarterDeck;
        settings.Normalize();
        var content = AuraToolsUi.CreateScroll(window.transform, "CustomStartSettings");
        var sheet = ToolboxDetailUi.FormSheet(content, "StarterDeck");
        var group = ToolboxDetailUi.FormGroup(sheet, "配置范围");
        var mode = ToolboxDetailUi.Actions(ToolboxDetailUi.Field(group, "应用方式", "选择全局配置，或按角色使用各自配置。"), "StarterMode");
        Button? global = null, role = null;
        void Refresh()
        {
            ToolboxDetailUi.Selected(global, settings.Mode == StarterDeckModes.Global);
            ToolboxDetailUi.Selected(role, settings.Mode == StarterDeckModes.RoleSpecific);
        }
        void Select(string next) { settings.Mode = next; AuraToolsConfigService.SaveStarterDeck(); Refresh(); }
        global = AuraToolsUi.AddButton(mode, "全局配置", () => Select(StarterDeckModes.Global), 144, 40);
        role = AuraToolsUi.AddButton(mode, "按角色配置", () => Select(StarterDeckModes.RoleSpecific), 144, 40);
        Refresh();
        var loadout = ToolboxDetailUi.FormGroup(sheet, "开局内容");
        var globalField = ToolboxDetailUi.Field(loadout, "全局配置", "卡牌留空时采用游戏默认；遗物留空时开局清空。");
        AuraToolsUi.AddText(globalField, "卡牌 " + settings.GlobalProfile.CardIds.Count + "/15 · 遗物 " + settings.GlobalProfile.RelicIds.Count + "/6",
            16, TextAnchor.MiddleLeft, AuraToolsUi.Text, 32, 1);
        AuraToolsUi.AddButton(globalField, "编辑全局", () => AuraToolsStarterDeckEditor.ShowGlobal(window.transform), 112, 40);
        var roleField = ToolboxDetailUi.Field(loadout, "角色本地覆盖");
        var roleActions = ToolboxDetailUi.Actions(roleField, "StarterRoles");
        AuraToolsUi.AddText(roleActions, settings.Roles.Count + " 个角色配置", 16, TextAnchor.MiddleLeft, AuraToolsUi.Text, 40, 1);
        AuraToolsUi.AddButton(roleActions, "管理角色", () => AuraToolsStarterDeckRoleManager.Show(window.transform), 112, 40);
    }
}
