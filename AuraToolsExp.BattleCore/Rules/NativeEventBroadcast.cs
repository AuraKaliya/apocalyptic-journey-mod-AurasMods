using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>FightManager's broadcast delegates forward instance-suffixed events and suppress remote-command replay.</summary>
public static class NativeEventBroadcast
{
    public static bool ShouldSend(string name,IEnumerable<string> statusKeys,bool replayingRemoteCommand,CultureInfo culture)
    {
        if(replayingRemoteCommand)return false;
        foreach(var key in statusKeys)if(culture.CompareInfo.IsSuffix(name,key,CompareOptions.None))return true;
        return false;
    }
    public static bool ShouldSend(SnapshotBuilder state,string name)
    {
        var battle=state.Entities.Values.Single(x=>x.Kind==EntityKind.Battle);
        var adventure=state.Entities.Values.Single(x=>x.Kind==EntityKind.Adventure);
        var keys=battle.Fields["statusKeyInventory"].AsReferences().Select(id=>state.Entities[id].Fields["value"].AsText());
        return ShouldSend(name,keys,battle.Fields["fight/isReplayingRemoteActionCommand"].AsBoolean(),CultureInfo.GetCultureInfo(adventure.Fields[NativeDifficultyPrograms.CultureField].AsText()));
    }
}
