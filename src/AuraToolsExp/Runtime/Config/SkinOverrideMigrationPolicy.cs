using System;
using System.Collections.Generic;

namespace AuraToolsExp.Dll.Config;

internal static class SkinOverrideMigrationPolicy
{
    internal static bool Merge(AuraToolsSkinSettings settings, IEnumerable<KeyValuePair<string,Dictionary<string,bool>>> legacy)
    {
        if(settings.OverrideMigrationVersion>=1)return false;
        foreach(var scope in legacy)
        {
            foreach(var pair in scope.Value)settings.ResourceOverrides[pair.Key]=pair.Value;
            settings.LegacyOverrideCleanup.Add(scope.Key);
        }
        settings.OverrideMigrationVersion=1;
        settings.Normalize();
        return true;
    }
}
