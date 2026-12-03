using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AuraTools.DetailUi;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.Settings;
using AuraUi.Shared;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.CardVisual;

public static class AuraToolsCardVisualEditor
{
    private static int themeIndex, skinIndex, effectIndex, modeIndex, task;
    private static string query = "", target = "";
    private static Transform? currentContent, windowRoot;
    private static AuraToolsCardVisualPreview? preview;
    private static Text? previewCaption;
    private static Text? targetSummary, actionSummary;
    private static Action? refreshActions;
    private static readonly Dictionary<string,Dictionary<string,float>> EffectDrafts = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string,bool> ThemeEnabledDrafts = new(StringComparer.OrdinalIgnoreCase);

    public static void Show(Transform parent)
    {
        var window = AuraToolsUi.CreateOverlay("AuraTools.CardVisual",parent,TextCatalog.Text("卡牌视觉"),Save);
        windowRoot = window.transform;
        var root = AuraToolsUi.CreateLayout("CardVisualPage",windowRoot);
        AuraToolsUi.EnsureLayoutElement(root).flexibleHeight = 1;
        var stack = root.AddComponent<VerticalLayoutGroup>();
        stack.spacing = 16; stack.childControlWidth = stack.childControlHeight = true;
        stack.childForceExpandWidth = true; stack.childForceExpandHeight = false;
        currentContent = root.transform;
        ToolboxDetailUi.Constrain(currentContent,1144);
        RefreshContent();
    }

    private static void RefreshContent()
    {
        if(currentContent == null || windowRoot == null)return;
        var state = AuraUiViewState.CaptureForContent(currentContent);
        AuraToolsUi.ClearChildren(currentContent);
        preview = null; previewCaption = null;
        targetSummary = actionSummary = null; refreshActions = null;
        var tabs = ToolboxDetailUi.Actions(currentContent,"CardVisualTasks");
        foreach(var item in new[]{(0,TextCatalog.Text("卡框外观")),(1,TextCatalog.Text("卡牌特效")),(2,TextCatalog.Text("当前映射"))})
        {
            int index = item.Item1;
            var button = AuraToolsUi.AddButton(tabs,item.Item2,()=>{task=index;RefreshContent();},112,40);
            ToolboxDetailUi.Selected(button,task==index);
        }
        var open = AuraToolsUi.AddButton(tabs,TextCatalog.Text("卡牌预览"),OpenPreview,112,40);
        var workspace = AuraToolsUi.CreateLayout("CardVisualWorkspace",currentContent);
        var split = workspace.AddComponent<ToolboxWorkspaceLayout>();
        var content = AuraToolsUi.CreateScroll(workspace.transform,"CardVisualSettings");
        AuraToolsUi.AddSectionImage(content.GetComponentInParent<ScrollRect>().gameObject);
        var dock = ToolboxDetailUi.Section(workspace.transform,TextCatalog.Text("当前目标"));
        var host = AuraToolsUi.CreateLayout("CardVisualNativePreview",dock);
        AuraToolsUi.EnsureLayoutElement(host).flexibleHeight=1;
        preview = host.AddComponent<AuraToolsCardVisualPreview>();
        previewCaption = ToolboxDetailUi.Paragraph(dock,"");
        var responsive = workspace.AddComponent<CardVisualDockLayout>();
        responsive.Owner=currentContent; responsive.Dock=dock.gameObject; responsive.Open=open; responsive.Refresh=RefreshPreview;
        if(task==2)
        {
            AddCurrentMappings(ToolboxDetailUi.Section(content,TextCatalog.Text("已应用的外观")));
        }
        else
        {
            var sheet = ToolboxDetailUi.FormSheet(content,"CardVisual",800,surface:false);
            var targets = ToolboxDetailUi.FormGroup(sheet,TextCatalog.Text("选择目标"));
            var selection = ToolboxDetailUi.Field(targets,TextCatalog.Text("应用范围"),valueWidth:520,labelWidth:120);
            AuraToolsUi.AddSelectButton(selection,ModeLabels,modeIndex,index=>{modeIndex=index;query="";target="";RefreshContent();},240,40);
            ToolboxSearchPickerV3.Create(selection,AuraToolsCardVisualTargetCatalog.Options(ModeValue(modeIndex)),query,target,
                text=>query=text,choice=>{target=choice;RefreshSelection();},520);
            targetSummary=ToolboxDetailUi.Paragraph(selection,AuraToolsCardVisualTargetCatalog.SelectionSummary(ModeValue(modeIndex),target));
            targetSummary.fontSize=14;
            if(task==0)AddThemeEditor(ToolboxDetailUi.FormGroup(sheet,TextCatalog.Text("卡框外观")));
            else AddEffectEditor(ToolboxDetailUi.FormGroup(sheet,TextCatalog.Text("特效与参数")));
        }
        var actions = ToolboxDetailUi.Actions(currentContent,"CardVisualActions");
        actionSummary = AuraToolsUi.AddText(actions,AuraToolsCardVisualTargetCatalog.SelectionSummary(ModeValue(modeIndex),target),14,TextAnchor.MiddleLeft,AuraToolsUi.MutedText,40,1);
        bool available = AuraToolsCardVisualRuntime.SelectCards(ModeValue(modeIndex),target).Count>0;
        if(task==0)
        {
            var themes=AuraToolsCardVisualRegistry.Themes;
            var theme=themes.Count>0?themes[ClampIndex(themeIndex,themes.Count)]:null;
            var restore=AuraToolsUi.AddButton(actions,TextCatalog.Text("恢复主题预设"),()=>
            {
                if(theme==null)return;
                AuraToolsCardVisualRuntime.ResetThemePreset(theme.ThemeId);
                ThemeEnabledDrafts.Remove(theme.ThemeId);RefreshContent();
            },136,40);
            restore.interactable=theme!=null;
            var apply=ToolboxDetailUi.Primary(AuraToolsUi.AddButton(actions,TextCatalog.Text("应用卡框"),()=>
            {
                if(theme==null||theme.Skins.Count==0)return;
                EnsureThemeProfile(theme.ThemeId).Enabled=ThemeEnabled(theme.ThemeId);
                AuraToolsCardVisualRuntime.ApplyThemeSelection(theme.ThemeId,theme.Skins[ClampIndex(skinIndex,theme.Skins.Count)].SkinId,ModeValue(modeIndex),target);
                RefreshContent();
            },112,40));
            apply.interactable=available&&theme!=null&&theme.Skins.Count>0;
            refreshActions=()=>apply.interactable=AuraToolsCardVisualRuntime.SelectCards(ModeValue(modeIndex),target).Count>0&&theme!=null&&theme.Skins.Count>0;
        }
        else if(task==1)
        {
            var effects=AuraToolsCardVisualRegistry.Effects;
            var effect=effects.Count>0?effects[ClampIndex(effectIndex,effects.Count)]:null;
            var disable=AuraToolsUi.AddButton(actions,TextCatalog.Text("停用效果"),()=>{AuraToolsCardVisualRuntime.ApplyDynamicEffectSelection(AuraToolsCardVisualRuntime.SelectCards(ModeValue(modeIndex),target),"");RefreshContent();},104,40);
            var restore=AuraToolsUi.AddButton(actions,TextCatalog.Text("恢复默认"),()=>{AuraToolsCardVisualRuntime.RestoreDynamicEffectDefaults(AuraToolsCardVisualRuntime.SelectCards(ModeValue(modeIndex),target));RefreshContent();},104,40);
            var apply=ToolboxDetailUi.Primary(AuraToolsUi.AddButton(actions,TextCatalog.Text("应用效果"),()=>
            {
                if(effect==null)return;
                AuraToolsCardVisualRuntime.ApplyDynamicEffectSelection(AuraToolsCardVisualRuntime.SelectCards(ModeValue(modeIndex),target),effect.EffectId,Draft(effect));RefreshContent();
            },112,40));
            disable.interactable=restore.interactable=available;apply.interactable=available&&effect!=null;
            refreshActions=()=>{bool matches=AuraToolsCardVisualRuntime.SelectCards(ModeValue(modeIndex),target).Count>0;disable.interactable=restore.interactable=matches;apply.interactable=matches&&effect!=null;};
        }
        else actions.gameObject.SetActive(false);
        RefreshSelection();
        AuraUiViewState.RestoreAfterLayout(currentContent,state,"AuraTools.CardVisual.Rows");
    }

    private static bool ThemeEnabled(string id)
    {
        if(!ThemeEnabledDrafts.TryGetValue(id,out var enabled))
            ThemeEnabledDrafts[id]=enabled=!AuraToolsConfigService.CardVisual.Themes.TryGetValue(id,out var profile)||profile.Enabled;
        return enabled;
    }
    private static void AddThemeEditor(Transform parent)
    {
        var themes=AuraToolsCardVisualRegistry.Themes;
        if(themes.Count==0){AddEmptyState(parent,TextCatalog.Text("当前没有可用的卡框主题资源。"));return;}
        themeIndex=ClampIndex(themeIndex,themes.Count);var theme=themes[themeIndex];
        var field=ToolboxDetailUi.Field(parent,TextCatalog.Text("主题"),valueWidth:360,labelWidth:120);
        AuraToolsUi.AddSelectButton(field,themes.Select(t=>TextCatalog.Text(t.DisplayName)).ToArray(),themeIndex,index=>{themeIndex=index;skinIndex=0;RefreshContent();},320,40);
        skinIndex=ClampIndex(skinIndex,theme.Skins.Count);
        if(theme.Skins.Count>0)
            AuraToolsUi.AddSelectButton(ToolboxDetailUi.Field(parent,TextCatalog.Text("外观"),valueWidth:360,labelWidth:120),theme.Skins.Select(t=>TextCatalog.Text(t.DisplayName)).ToArray(),skinIndex,index=>{skinIndex=index;RefreshPreview();},240,40);
        var enabled=ToolboxDetailUi.Field(parent,TextCatalog.Text("使用状态"),valueWidth:360,labelWidth:120);
        var row=ToolboxDetailUi.Actions(enabled,"FrameEnabled");
        AuraToolsUi.AddToggle(row,ThemeEnabled(theme.ThemeId),value=>{ThemeEnabledDrafts[theme.ThemeId]=value;RefreshPreview();});
        AuraToolsUi.AddText(row,TextCatalog.Text("启用卡框"),16,TextAnchor.MiddleLeft,AuraToolsUi.Text,40);
    }

    private static void AddEffectEditor(Transform parent)
    {
        var effects=AuraToolsCardVisualRegistry.Effects;
        if(effects.Count==0){AddEmptyState(parent,TextCatalog.Text("当前没有可用的动态效果资源。"));return;}
        effectIndex=ClampIndex(effectIndex,effects.Count);var effect=effects[effectIndex];
        AuraToolsUi.AddSelectButton(ToolboxDetailUi.Field(parent,TextCatalog.Text("效果"),valueWidth:360,labelWidth:120),effects.Select(e=>TextCatalog.Text(e.DisplayName)).ToArray(),effectIndex,index=>{effectIndex=index;RefreshContent();},320,40);
        var draft=Draft(effect);
        foreach(var parameter in effect.ExposedParameters.OrderBy(p=>p.Value.Order).ThenBy(p=>p.Value.DisplayName,StringComparer.Ordinal))
        {
            var range=parameter.Value;
            var help=string.IsNullOrWhiteSpace(range.Unit)?TextCatalog.Text("范围 {0} – {1}", FormatParameter(range.Min,range), FormatParameter(range.Max,range)):range.Unit;
            var field=ToolboxDetailUi.Field(parent,TextCatalog.Text(parameter.Value.DisplayName),help,360,120);
            ToolboxDetailUi.Range(field,draft[parameter.Key],range.Min,range.Max,range.Step,range.Decimals,value=>
            {draft[parameter.Key]=NormalizeParameter(value,range);RefreshPreview();});
        }
    }

    private static void BindPreview(AuraToolsCardVisualPreview targetPreview)
    {
        var cards=AuraToolsCardVisualRuntime.SelectCards(ModeValue(modeIndex),target);
        var themes=AuraToolsCardVisualRegistry.Themes;var effects=AuraToolsCardVisualRegistry.Effects;
        var theme=themes.Count>0?themes[ClampIndex(themeIndex,themes.Count)]:null;
        var skin=theme!=null&&theme.Skins.Count>0?theme.Skins[ClampIndex(skinIndex,theme.Skins.Count)]:null;
        var effect=effects.Count>0?effects[ClampIndex(effectIndex,effects.Count)]:null;
        targetPreview.Bind(cards.FirstOrDefault()??"",task!=1,theme!=null&&ThemeEnabled(theme.ThemeId)?theme.ThemeId:"",skin?.SkinId??"",effect?.EffectId??"",effect!=null?Draft(effect):null);
        if(previewCaption!=null)previewCaption.text=cards.Count>1?TextCatalog.Text("预览范围内第 1 张，共 {0} 张。", cards.Count):cards.Count==1?AuraToolsPlayerDisplay.CardName(cards[0]):TextCatalog.Text("尚未选择有效目标");
    }
    private static void RefreshPreview(){if(preview!=null)BindPreview(preview);}
    private static void RefreshSelection()
    {
        string summary=AuraToolsCardVisualTargetCatalog.SelectionSummary(ModeValue(modeIndex),target);
        if(targetSummary!=null)targetSummary.text=summary;
        if(actionSummary!=null)actionSummary.text=summary;
        refreshActions?.Invoke();RefreshPreview();
    }
    private static void OpenPreview()
    {
        if(windowRoot==null)return;
        var window=AuraToolsUi.CreateOverlay("AuraTools.CardVisual.Preview",windowRoot,TextCatalog.Text("卡牌视觉预览"));
        var root=AuraToolsUi.CreateLayout("Preview",window.transform);AuraToolsUi.EnsureLayoutElement(root).flexibleHeight=1;
        BindPreview(root.AddComponent<AuraToolsCardVisualPreview>());
    }
    private static void AddCurrentMappings(Transform parent)
    {
        var count = 0;
        foreach (var theme in AuraToolsConfigService.CardVisual.Themes
                     .OrderBy(value => value.Key))
        {
            foreach (var mapping in theme.Value.Cards
                         .OrderBy(
                             value => AuraToolsPlayerDisplay.CardName(value.Key),
                             StringComparer.Ordinal))
            {
                count++;
                var row = Row(parent, "Mapping");
                AuraToolsUi.AddText(
                    row.transform,
                    AuraToolsPlayerDisplay.CardName(mapping.Key),
                    AuraToolsUi.HintFontSize,
                    TextAnchor.MiddleLeft,
                    AuraToolsUi.Text,
                    AuraToolsUi.TextMinHeight,
                    1f);
                AuraToolsUi.AddText(
                    row.transform,
                    TextCatalog.Text(AuraToolsCardVisualRegistry.Theme(theme.Key)?.DisplayName
                     ?? "卡框主题")
                    + " / "
                    + TextCatalog.Text(AuraToolsCardVisualRegistry.Skin(theme.Key, mapping.Value)
                           ?.DisplayName
                       ?? "默认卡框"),
                    AuraToolsUi.HintFontSize,
                    TextAnchor.MiddleLeft,
                    AuraToolsUi.MutedText,
                    AuraToolsUi.TextMinHeight,
                    0f,
                    230f);
                var themeId = theme.Key;
                var cardId = mapping.Key;
                AuraToolsUi.AddDestructiveButton(row.transform, TextCatalog.Text("移除"), () =>
                {
                    AuraToolsCardVisualRuntime.RemoveThemeCard(themeId, cardId);
                    RefreshContent();
                }, 72f, AuraToolsUi.CompactButtonHeight);
            }
        }

        var effectiveEffects = AuraToolsCardVisualRuntime.EffectiveDynamicEffects();
        foreach (var mapping in effectiveEffects
                     .OrderBy(
                         value => AuraToolsPlayerDisplay.CardName(value.Key),
                         StringComparer.Ordinal))
        {
            count++;
            var row = Row(parent, "EffectMapping");
            AuraToolsUi.AddText(
                row.transform,
                AuraToolsPlayerDisplay.CardName(mapping.Key),
                AuraToolsUi.HintFontSize,
                TextAnchor.MiddleLeft,
                AuraToolsUi.Text,
                AuraToolsUi.TextMinHeight,
                1f);
            AuraToolsUi.AddText(
                row.transform,
                TextCatalog.Text(AuraToolsCardVisualRegistry.Effect(mapping.Value.EffectId)
                    ?.DisplayName
                 ?? "卡牌效果")
                + (AuraToolsConfigService.CardVisual.DynamicEffectOverrides.ContainsKey(mapping.Key)
                    ? TextCatalog.Text("（本地设置）")
                    : TextCatalog.Text("（工具默认）")),
                AuraToolsUi.HintFontSize,
                TextAnchor.MiddleLeft,
                AuraToolsUi.MutedText,
                AuraToolsUi.TextMinHeight,
                0f,
                230f);
            var cardId = mapping.Key;
            var hasOverride = AuraToolsConfigService.CardVisual.DynamicEffectOverrides.ContainsKey(cardId);
            AuraToolsUi.AddButton(row.transform, hasOverride ? TextCatalog.Text("恢复默认") : TextCatalog.Text("停用"), () =>
            {
                if (hasOverride)
                    AuraToolsCardVisualRuntime.RestoreDynamicEffectDefault(cardId);
                else
                    AuraToolsCardVisualRuntime.SetDynamicEffect(cardId, "");
                RefreshContent();
            }, 88f, AuraToolsUi.CompactButtonHeight);
        }

        foreach (var mapping in AuraToolsConfigService.CardVisual.DynamicEffectOverrides
                     .Where(value => !value.Value.Enabled)
                     .OrderBy(value => AuraToolsPlayerDisplay.CardName(value.Key), StringComparer.Ordinal))
        {
            count++;
            var row = Row(parent, "DisabledEffectMapping");
            AuraToolsUi.AddText(
                row.transform,
                AuraToolsPlayerDisplay.CardName(mapping.Key),
                AuraToolsUi.HintFontSize,
                TextAnchor.MiddleLeft,
                AuraToolsUi.Text,
                AuraToolsUi.TextMinHeight,
                1f);
            AuraToolsUi.AddText(
                row.transform,
                TextCatalog.Text("默认动态效果已停用"),
                AuraToolsUi.HintFontSize,
                TextAnchor.MiddleLeft,
                AuraToolsUi.MutedText,
                AuraToolsUi.TextMinHeight,
                0f,
                230f);
            var cardId = mapping.Key;
            AuraToolsUi.AddButton(row.transform, TextCatalog.Text("恢复默认"), () =>
            {
                AuraToolsCardVisualRuntime.RestoreDynamicEffectDefault(cardId);
                RefreshContent();
            }, 88f, AuraToolsUi.CompactButtonHeight);
        }

        if (count == 0)
        {
            AddEmptyState(parent, TextCatalog.Text("尚未为任何卡牌设置自定义视觉。"));
        }
    }

    private static CardFrameThemeSettings EnsureThemeProfile(string themeId)
    {
        if (!AuraToolsConfigService.CardVisual.Themes.TryGetValue(
                themeId,
                out var profile)
            || profile == null)
        {
            profile = new CardFrameThemeSettings();
            AuraToolsConfigService.CardVisual.Themes[themeId] = profile;
        }
        return profile;
    }

    private static Dictionary<string, float> Draft(
        CardDynamicEffectDefinition effect)
    {
        if (EffectDrafts.TryGetValue(effect.EffectId, out var existing))
        {
            return existing;
        }
        var draft = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var parameter in effect.ExposedParameters)
        {
            var value = effect.Floats.TryGetValue(
                parameter.Key,
                out var configured)
                ? configured
                : parameter.Value.Min;
            draft[parameter.Key] = NormalizeParameter(value, parameter.Value);
        }
        EffectDrafts[effect.EffectId] = draft;
        return draft;
    }

    private static float NormalizeParameter(
        float value,
        CardVisualParameterRange parameter)
    {
        var clamped = Math.Max(parameter.Min, Math.Min(parameter.Max, value));
        var stepped = parameter.Min
                      + (float)Math.Round(
                          (clamped - parameter.Min) / parameter.Step)
                      * parameter.Step;
        return Math.Max(parameter.Min, Math.Min(parameter.Max, stepped));
    }

    private static string FormatParameter(
        float value,
        CardVisualParameterRange parameter)
    {
        return NormalizeParameter(value, parameter).ToString(
            "F" + Math.Max(0, Math.Min(4, parameter.Decimals)),
            CultureInfo.InvariantCulture);
    }

    private static void AddEmptyState(Transform parent,string message)=>ToolboxDetailUi.Paragraph(parent,message);
    private static GameObject Row(Transform parent,string name)=>ToolboxDetailUi.DataRow(parent,"CardVisual-"+name,new float[]{-1,240,104});
    private static int ClampIndex(int index, int count)
    {
        return count <= 0 ? 0 : Math.Max(0, Math.Min(index, count - 1));
    }

    private static string ModeValue(int index)
    {
        return index == 1 ? "pack" : index == 2 ? "rarity" : "card";
    }

    private static readonly string[] ModeLabels =
        { TextCatalog.Text("按卡牌"), TextCatalog.Text("按卡包"), TextCatalog.Text("按稀有度") };

    private static void Save()
    {
        AuraToolsConfigService.SaveCardVisual();
        AuraToolsCardVisualRuntime.Reconfigure();
    }
}
