#nullable enable
using System.Collections.Generic;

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
        // CardPackCheck consumes content membership, not the CardPack table's own row.
        var membership=new Dictionary<string,string>{{"PackBelong",nativePackId}};
        return game.CardPackCheck(new List<Dictionary<string,string>>{membership}).Count!=0;
    }
}
