#nullable enable
using System;
using System.Linq;
using System.Collections.Generic;
using Witch.UI.Window;

namespace Aura.Core.Content.Catalog;

internal interface INativeCardPackSelection
{
    bool? IsLocalPackEnabled(string nativePackId);
}

internal sealed partial class GameContentBoundary : INativeCardPackSelection
{
    public bool? IsLocalPackEnabled(string nativePackId)=>ReadLocalPack(nativePackId);

    internal static bool? ReadLocalPack(string nativePackId)
    {
        var game=Singleton<GameConfigManager>.Instance;
        var profile=Singleton<GameRuntimeData>.Instance;
        if(game==null||profile?.UnLockDataConfigs==null||profile.UseCardPack==null)return null;
        return EffectivePacks(profile).Contains(nativePackId);
    }

    internal static HashSet<string> EffectivePacks(GameRuntimeData profile)
    {
        var page=Witch.UI.UIManager.Instance?.GetUI<GameEntryUI>("GameEntryUI")?.cardPackUI;
        bool live=page!=null&&page.TotalCardPack?.Count>0;
        return MergePacks(profile.UseCardPack,live?page!.TotalCardPack.Select(row=>row["Id"]):null,
            live?page!.UseCardPack:null,GameConfigManager.ShouldEnableOnlineCardPack());
    }

    // CardPackUI writes to the profile only on destruction. Until then only its visible rows
    // override the stored set. Its hidden selections, including other packages, remain intact.
    internal static HashSet<string> MergePacks(IEnumerable<string> stored,IEnumerable<string>? visible,IEnumerable<string>? selected,bool online)
    {
        var result=new HashSet<string>(stored,StringComparer.OrdinalIgnoreCase);
        if(visible!=null&&selected!=null)
        {
            var shown=new HashSet<string>(visible,StringComparer.OrdinalIgnoreCase);
            result.ExceptWith(shown);
            result.UnionWith(selected.Where(shown.Contains));
            if(online)result.Add("cardpack_13");
        }
        if(!online)result.Remove("cardpack_13");
        return result;
    }
}
