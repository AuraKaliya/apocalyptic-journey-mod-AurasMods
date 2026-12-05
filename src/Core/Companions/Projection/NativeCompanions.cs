using System;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using HarmonyLib;

namespace Aura.Core.Companions
{
    internal sealed class NativeCompanions:ICompanionHost,IDisposable
    {
        private const string PatchId="Aura.Core.Companions.Projection";
        private static Action<string,string,string>? observe;
        private readonly Harmony hooks=new Harmony(PatchId);
        internal NativeCompanions(Action<string,string,string> owner)
        {
            observe=owner;
            hooks.Patch(AccessTools.Method(typeof(PatternManager),"RegisterPartnerOwner"),postfix:new HarmonyMethod(typeof(NativeCompanions),nameof(OwnerRegistered)));
        }
        private static void OwnerRegistered(Partner __0,string __1)
        {
            if(__0?.Status!=null&&__0.dataConfig?.data!=null&&__0.dataConfig.data.TryGetValue("Id",out string def))
                observe?.Invoke(__0.Status.InstanceId,def,__1);
        }
        public void Dispose(){observe=null;hooks.UnpatchAll(PatchId);}
        public IReadOnlyDictionary<string,string> Active()
        {
            var ids=new Dictionary<string,string>(StringComparer.Ordinal);
            var manager=FightManager.Instance?.patternManager;if(manager==null)return ids;
            foreach(var partner in manager.PatternList)
                if(partner!=null&&partner.Status!=null&&partner.dataConfig?.data!=null&&partner.dataConfig.data.TryGetValue("Id",out string id))
                    ids[partner.Status.InstanceId]=id;
            return ids;
        }
        public Result<Unit> CanAdd(OwnerRef player,string definition)
        {
            var battle=FightManager.Instance;
            if(battle?.patternManager==null||!battle.isServer)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Only the native battle host can add a partner.");
            if(battle.TempRoleList==null||!battle.TempRoleList.ContainsKey(player.Id))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Owner is not an active player.");
            if(Singleton<GameConfigManager>.Instance.GetOne(DataType.FightParent,definition)==null)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Unknown native FightParent definition.");
            return battle.patternManager.CanAddPartner()?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.Conflict,"All native friendly slots are occupied.");
        }
        public string Add(OwnerRef player,string definition)=>FightManager.Instance.patternManager.AddPartnerOnServer(definition,player.Id);
    }
}
