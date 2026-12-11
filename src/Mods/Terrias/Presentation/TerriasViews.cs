using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;

namespace Terrias.Presentation
{
    internal sealed class TerriasViews : IDisposable
    {
        private const string PortraitId="WunaPortrait";
        private const string VoiceId="WunaSelection";
        private readonly ISettingsApi settings;
        private readonly IViewApi views;
        private readonly IResourceApi resources;
        private readonly List<ViewRegistration> registered=new List<ViewRegistration>();
        private IDisposable? changes,careerChanges;
        private readonly ICareerBoardApi? careers;
        internal TerriasViews(ICoreSession session)
        {
            var board=session.GetService<ICareerBoardApi>();careers=board.IsSuccess?board.Value:null;
            settings=session.GetService<ISettingsApi>().Value;
            views=session.GetService<IViewApi>().Value;
            resources=session.GetService<IResourceApi>().Value;
        }
        internal Result<Unit> Register(ScopeRef runtime)
        {
            var version=new Version(1,0,0);
            var art=resources.RegisterResource(new ResourceDescriptor(PortraitId,ResourceKind.Skin,version,"Resources/Images/WunaPortrait.png",
                "10a76faf7f5bd841cb8b68a87a8a0b891c8ac08bd5a73ce778a2263dd35a180b",ResourceSyncPolicy.SyncFromHost));
            if(!art.IsSuccess)return Result<Unit>.Failure(art.Error);
            var voice=resources.RegisterResource(new ResourceDescriptor(VoiceId,ResourceKind.Audio,version,"Resources/Audio/WunaSelection.wav",
                "56ae60029258a60a37c10c509e3cd9e3385b740840d40f651cb0d72d1b590b00",ResourceSyncPolicy.SyncFromHost));
            if(!voice.IsSuccess)return Result<Unit>.Failure(voice.Error);
            foreach(var spec in new[]{
                new SettingSpec("ShowPortrait","在战斗中显示雾娜立绘",SettingValueKind.Boolean,"false"),
                new SettingSpec("Portrait","雾娜立绘",SettingValueKind.Resource,"\"Terrias/WunaPortrait\"",nativeResource:GameMedia.Sprite("Icon/Card/卡面占位"),resourceKinds:new[]{ResourceKind.Skin,ResourceKind.Image}),
                new SettingSpec("Voice","雾娜语音",SettingValueKind.Resource,"\"Terrias/WunaSelection\"",resourceKinds:new[]{ResourceKind.Audio})})
            {
                var result=settings.RegisterSetting(spec);
                if(!result.IsSuccess)return Result<Unit>.Failure(result.Error);
            }
            var hud=views.RegisterView(new ViewDefinition("WunaHud","1",ScopeKind.Battle,new MountSpec(ViewSurface.BattleHud,
                new ViewRect(.065f,.66f,.16f,.82f))),ctx=>Portrait(ctx.Scope,true));
            if(!hud.IsSuccess)return Result<Unit>.Failure(hud.Error);
            registered.Add(hud.Value);
            if(careers!=null)
            {
                bool? previous=null;
                var watch=careers.ObserveBoards(scope=>{
                    bool current=OwnPortrait(scope);if(previous==current)return;
                    previous=current;views.Refresh(hud.Value);
                });
                if(watch.IsSuccess)careerChanges=watch.Value;
            }
            var codex=views.RegisterView(new ViewDefinition("WunaCodex","1",ScopeKind.Runtime,new MountSpec(ViewSurface.Codex,
                new ViewRect(.015f,.04f,.145f,.18f))),ctx=>Portrait(ctx.Scope,false));
            if(!codex.IsSuccess)return Result<Unit>.Failure(codex.Error);
            registered.Add(codex.Value);
            var observe=settings.ObserveSettings(runtime,_=>{foreach(var item in registered)views.Refresh(item);});
            if(!observe.IsSuccess)return Result<Unit>.Failure(observe.Error);
            changes=observe.Value;
            return Result<Unit>.Success(Unit.Value);
        }
        private bool OwnPortrait(ScopeRef scope)=>careers is ILocalCareerApi api&&api.HasCareer(scope,"Terrias_wuna_wuna") is {IsSuccess:true,Value:true};
        private ViewComponent Portrait(ScopeRef scope,bool battle)
        {
            var visible=settings.GetEffectiveSetting("Terrias/ShowPortrait",scope);
            if(battle && (!OwnPortrait(scope)||!visible.IsSuccess || visible.Value.EffectiveJson!="true"))return new ViewComponent("Portrait",ComponentKind.Hidden);
            var chosen=settings.GetEffectiveSetting("Terrias/Portrait",scope);
            if(!chosen.IsSuccess || chosen.Value.EffectiveJson==null)return new ViewComponent("Portrait",ComponentKind.Hidden);
            var key=chosen.Value.EffectiveJson.Trim('"');
            return new ViewComponent("Portrait",ComponentKind.Image,"雾娜立绘",resource:key);
        }
        public void Dispose(){careerChanges?.Dispose();changes?.Dispose();}
    }
}
