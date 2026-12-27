using System;
using System.Globalization;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking.Consistency;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;

namespace AuraTools.Presentation;

internal sealed class ToolPreferences
{
    private readonly ISettingsApi settings;
    private readonly ILobbyStatusControl? lobby;
    internal ToolPreferences(ICoreSession session)
    {
        settings=session.GetService<ISettingsApi>().Value;
        if(session.GetService<IRoomConsistencyApi>() is { IsSuccess:true } rooms)
            lobby=rooms.Value as ILobbyStatusControl;
    }
    internal Result<Unit> Register()
    {
        var toggles = new[] {
            ("TacticalSignals","战术表情",true),("SceneWorkshop","场景工坊",true),
            ("StarterDeck","自定义开局",false),("RandomRole","天选模式",true),("CardRefresh","卡牌刷新",false),
            ("Feast","一键美餐",true),("SafeBox","随身保险箱",false),("Health","MOD 健康检查",true),
            ("LobbyHealth","大厅状态面板",true),("Presets","妙妙方案库",true) };
        foreach (var pair in toggles)
        {
            var registered=settings.RegisterSetting(new SettingSpec("Tools."+pair.Item1,pair.Item2,SettingValueKind.Boolean,pair.Item3?"true":"false"));
            if(!registered.IsSuccess)return Result<Unit>.Failure(registered.Error);
        }
        if(lobby!=null)
        {
            var bound=lobby.BindLobbyStatus("Tools.LobbyHealth");
            if(!bound.IsSuccess)return bound;
        }
        var refresh=settings.RegisterSetting(new SettingSpec("Tools.RefreshLimit","每次战斗奖励可刷新次数（0 为不限）",SettingValueKind.Integer,"1",minimum:0,maximum:999));
        if(!refresh.IsSuccess)return Result<Unit>.Failure(refresh.Error);
        var limit=settings.RegisterSetting(new SettingSpec("Tools.FeastLimit","一批最多食用的本机食物",SettingValueKind.Integer,"64",minimum:1,maximum:128));
        return limit.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(limit.Error);
    }
    internal bool On(ScopeRef scope,string name)
    {
        var result=settings.GetEffectiveSetting("AuraTools/Tools."+name,scope);
        return result.IsSuccess && result.Value.EffectiveJson=="true";
    }
    internal int RefreshLimit(ScopeRef scope)
    {
        if(!On(scope,"CardRefresh"))return 0;
        var row=settings.GetEffectiveSetting("AuraTools/Tools.RefreshLimit",scope);
        if(!row.IsSuccess||!int.TryParse(row.Value.EffectiveJson,NumberStyles.None,CultureInfo.InvariantCulture,out int limit))return 0;
        return limit==0?int.MaxValue:limit;
    }
    internal int MealLimit(ScopeRef scope)
    {
        var row=settings.GetEffectiveSetting("AuraTools/Tools.FeastLimit",scope);
        return row.IsSuccess && int.TryParse(row.Value.EffectiveJson,NumberStyles.None,CultureInfo.InvariantCulture,out int value)?value:64;
    }
}
