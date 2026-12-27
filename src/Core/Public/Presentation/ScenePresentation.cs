using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;

namespace Aura.Core.Api.Presentation;

public enum ScenePortraitSlot { MarketHost, Familiar }
public enum NativeScene { Shop, Rest, Preparation }
public enum SignalTarget { Enemy, Ally, Self }

public sealed class TacticalSignal
{
    public string Id { get; }
    public string Title { get; }
    public SignalTarget Target { get; }
    public TacticalSignal(string id,string title,SignalTarget target)
    { Id=id;Title=title;Target=target; }
}

public sealed class SceneComponent
{
    public string Key { get; }
    public string Title { get; }
    public int X { get; }
    public int Y { get; }
    public int Scale { get; }
    public SceneComponent(string key,string title,int x,int y,int scale=100)
    { Key=key;Title=title;X=x;Y=y;Scale=scale; }
}

/// <summary>Native placements are always available. The additional layout uses offsets on a 1920 by 1080 canvas.</summary>
public sealed class SceneTemplate
{
    public NativeScene Scene { get; }
    public string Title { get; }
    public IReadOnlyList<SceneComponent> Components { get; }
    public SceneTemplate(NativeScene scene,string title,params SceneComponent[] components)
    { Scene=scene;Title=title;Components=Array.AsReadOnly((SceneComponent[])components.Clone()); }
}

/// <summary>Offered on IPresentationApi. Each module owns its portrait assets and personal settings.</summary>
public interface IScenePresentationApi
{
    Result<Unit> RegisterScenePortrait(ScenePortraitSlot slot,string subject,PublishedResourceRef model,
        PublishedResourceRef poster,Func<ScopeRef,string?>? selectedFamiliar=null);
    Result<Unit> RegisterScenePresets(PublishedResourceRef definition);
    Result<Unit> BindSceneEditor(
        Func<ScopeRef,string,bool> enabled,Func<ScopeRef,NativeScene,Result<SettingSnapshot>> read,
        Func<ScopeRef,SettingSnapshot,string?,Result<Unit>> save);
}
