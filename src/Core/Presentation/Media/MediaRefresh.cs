using System;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;

namespace Aura.Core.Presentation.Media;

[Flags]
internal enum MediaRefresh
{
    None=0, Artwork=1, Frame=2, Material=4, Roles=8, Field=16, Map=32, Covers=64,
    Icons=128, Toolbar=256, Music=512, Voice=1024, Discover=2048,
    Cards=Artwork|Frame|Material,
    Assets=Cards|Roles|Field|Map|Covers|Icons|Toolbar|Music|Voice,
    Scene=Assets|Discover
}

// Settings observers publish a complete snapshot, including unrelated providers.
// Compare effective inputs once per notification, outside the Unity draw loop.
internal sealed class MediaChanges
{
    private Dictionary<string,(string? Effective,string? Personal,bool Available)> previous=new(StringComparer.Ordinal);

    internal static bool OwnsScene(ScopeKind scope)=>
        scope is ScopeKind.Runtime or ScopeKind.Lobby or ScopeKind.Adventure or ScopeKind.Battle;

    internal static MediaRefresh For(PresentationSlot slot)=>slot switch
    {
        PresentationSlot.CardArtwork=>MediaRefresh.Artwork,
        PresentationSlot.CardFrame=>MediaRefresh.Frame,
        PresentationSlot.CardMaterial=>MediaRefresh.Material,
        PresentationSlot.RoleSkin=>MediaRefresh.Roles,
        PresentationSlot.MapNodeArtwork=>MediaRefresh.Map,
        PresentationSlot.BattlefieldBackdrop=>MediaRefresh.Field,
        PresentationSlot.ModeCover or PresentationSlot.ModeHighlight=>MediaRefresh.Covers,
        PresentationSlot.BlessingIcon or PresentationSlot.BuffIcon or PresentationSlot.EnemyDictionaryIcon=>MediaRefresh.Icons,
        PresentationSlot.GuiEntryIcon=>MediaRefresh.Toolbar,
        PresentationSlot.BattleMusic=>MediaRefresh.Music,
        PresentationSlot.Voice=>MediaRefresh.Voice,
        _=>MediaRefresh.None
    };

    internal static MediaRefresh ForSetting(string key)
    {
        const string prefix="Core/Media.";
        if(!key.StartsWith(prefix,StringComparison.Ordinal))return MediaRefresh.None;
        var name=key.Substring(prefix.Length);
        if(name=="CardFrame.Enabled")return MediaRefresh.Cards;
        if(name.StartsWith("Scenery.",StringComparison.Ordinal))return MediaRefresh.Field;
        if(name=="Icons.Animate")return MediaRefresh.Icons;
        if(name.StartsWith("Subjects.",StringComparison.Ordinal))name=name.Substring("Subjects.".Length);
        int dot=name.IndexOf('.');
        return Enum.TryParse<PresentationSlot>(dot<0?name:name.Substring(0,dot),out var slot)?For(slot):MediaRefresh.None;
    }

    internal MediaRefresh Read(IReadOnlyList<SettingSnapshot> settings)
    {
        var result=MediaRefresh.None;
        var next=new Dictionary<string,(string?,string?,bool)>(StringComparer.Ordinal);
        foreach(var setting in settings)
        {
            var category=ForSetting(setting.Key);
            if(category==MediaRefresh.None)continue;
            var value=(setting.EffectiveJson,setting.PlayerJson,setting.DeclarationAvailable&&setting.SelectedSourceAvailable);
            if(!previous.TryGetValue(setting.Key,out var prior)||prior!=value)result|=category;
            next[setting.Key]=value;
        }
        foreach(var key in previous.Keys)if(!next.ContainsKey(key))result|=ForSetting(key);
        previous=next;
        return result;
    }
}

// A late attachment can receive old results and newly committed local plays in
// the same first projection. An empty host table sends no initial packet.
internal sealed class PublicPlayBaseline
{
    private ScopeRef? pending;
    private HashSet<(OwnerRef,string)>? confirmed;

    internal void Reset(ScopeRef? scope)
    {
        pending=scope;
        confirmed=scope.HasValue?new HashSet<(OwnerRef,string)>():null;
    }
    internal void Confirm(ScopeRef scope,OwnerRef buyer,string play)
    {
        if(pending.Equals(scope))confirmed!.Add((buyer,play));
    }
    internal HashSet<(OwnerRef,string)>? Take(ScopeRef scope)
    {
        if(!pending.Equals(scope))return null;
        var result=confirmed;
        Reset(null);
        return result;
    }
}
