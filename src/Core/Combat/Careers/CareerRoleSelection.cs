using System;
using System.Collections.Generic;
using Data.Save;
using Witch.Core;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private static void BindSelectedRoles(ModHookContext context)
        {
            var host=CareerScriptBridge.Current;
            if(host==null||!Mirror.NetworkServer.active||context.Arguments.Length!=1||context.Arguments[0] is not Dictionary<string,RoleTable> roles)return;
            var save=GameSaveManager.GetNowSave();
            if(save?.roleTable==null||save.GameVars==null||!ReferenceEquals(save.roleTable,roles))return;
            host.BindRankOriginalRoles(save,roles);
        }
    }
}
