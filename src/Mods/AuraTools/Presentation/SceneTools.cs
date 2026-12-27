using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;

namespace AuraTools.Presentation;

internal static class SceneTools
{
    internal static bool IsLayout(SettingSnapshot item)=>item.Key.StartsWith("AuraTools/Layout.",System.StringComparison.Ordinal);
    internal static Result<Unit> Register(ICoreSession session,ToolPreferences preferences)
    {
        var media=session.GetService<IPresentationApi>();
        if(!media.IsSuccess||media.Value is not IScenePresentationApi scenes)
            return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"此版本 Core 未提供场景与战术表情。");
        var settings=session.GetService<ISettingsApi>().Value;
        var operations=session.GetService<IOperationApi>().Value;
        var scopes=session.GetService<IScopeLifecycle>().Value;
        foreach(NativeScene scene in System.Enum.GetValues(typeof(NativeScene)))
        {
            var registration=settings.RegisterSetting(new SettingSpec("Layout."+scene,"场景布局 · "+(scene switch {NativeScene.Shop=>"商店",NativeScene.Rest=>"休息区",_=>"备战"}),
                SettingValueKind.Text,"\"\"",manageable:false,visibleToOtherProviders:false));
            if(!registration.IsSuccess)return Result<Unit>.Failure(registration.Error);
        }
        return scenes.BindSceneEditor(preferences.On,
            (scope,scene)=>settings.GetEffectiveSetting("AuraTools/Layout."+scene,scope),
            (scope,shown,json)=>MediaPreference.Save(settings,operations,scopes.LocalPlayer,scope,shown,json));
    }
}
