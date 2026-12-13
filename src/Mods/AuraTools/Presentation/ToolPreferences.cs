using System;
using System.Globalization;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;

namespace AuraTools.Presentation;

internal sealed class ToolPreferences
{
    private readonly ISettingsApi settings;
    internal ToolPreferences(ICoreSession session) { settings=session.GetService<ISettingsApi>().Value; }
    internal Result<Unit> Register()
    {
        var toggles = new[] {
            ("StarterDeck","在普通开局编辑卡组和遗物"),("RandomRole","在普通开局提供随机职业"),("CardRefresh","提供原生奖励的候选刷新"),
            ("Feast","提供本机批量美餐"),("SafeBox","显示地图保险箱和工具存取入口"),("Health","显示模块健康检查"),
            ("Statistics","显示本机战斗贡献面板"),("LobbyHealth","显示大厅诊断入口"),("Presets","显示工具预设库") };
        foreach (var pair in toggles)
        {
            var registered=settings.RegisterSetting(new SettingSpec("Tools."+pair.Item1,pair.Item2,SettingValueKind.Boolean,"true"));
            if(!registered.IsSuccess)return Result<Unit>.Failure(registered.Error);
        }
        foreach(string id in new[]{"globalProfile","roles","mode"})
        {
            var profile=settings.RegisterSetting(new SettingSpec("Tools.Start."+id,"旧开局预设 · "+id,SettingValueKind.Text,
                id=="mode"?"\"global\"":"\"{}\""));
            if(!profile.IsSuccess)return Result<Unit>.Failure(profile.Error);
        }
        var limit=settings.RegisterSetting(new SettingSpec("Tools.FeastLimit","一批最多食用的本机食物",SettingValueKind.Integer,"64",minimum:1,maximum:128));
        return limit.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(limit.Error);
    }
    internal Result<(bool Equipment,bool Random)> StartOptions(ScopeRef scope)
    {
        var cards=settings.GetEffectiveSetting("AuraTools/Tools.StarterDeck",scope);
        var roles=settings.GetEffectiveSetting("AuraTools/Tools.RandomRole",scope);
        if(!cards.IsSuccess)return Result<(bool,bool)>.Failure(cards.Error);
        if(!roles.IsSuccess)return Result<(bool,bool)>.Failure(roles.Error);
        bool Known(SettingSnapshot row)=>row.DeclarationAvailable&&row.SelectedSourceAvailable&&row.EffectiveJson is "true" or "false";
        if(!Known(cards.Value)||!Known(roles.Value))
            return Result<(bool,bool)>.Failure(CoreErrorCode.SourceUnavailable,"无法核实开局编辑和随机职业开关，请稍后重试。");
        return Result<(bool,bool)>.Success((cards.Value.EffectiveJson=="true",roles.Value.EffectiveJson=="true"));
    }
    internal bool On(ScopeRef scope,string name)
    {
        var result=settings.GetEffectiveSetting("AuraTools/Tools."+name,scope);
        return result.IsSuccess && result.Value.EffectiveJson=="true";
    }
    internal int MealLimit(ScopeRef scope)
    {
        var row=settings.GetEffectiveSetting("AuraTools/Tools.FeastLimit",scope);
        return row.IsSuccess && int.TryParse(row.Value.EffectiveJson,NumberStyles.None,CultureInfo.InvariantCulture,out int value)?value:64;
    }
}
