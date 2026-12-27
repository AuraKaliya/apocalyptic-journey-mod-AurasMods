using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Adventure.Wallets;
using Data.Save;

namespace Aura.Core.Adventure.Wallets
{
    internal sealed partial class CardWalletService
    {
        private readonly Dictionary<string,string> completedGoldErrors=new Dictionary<string,string>(StringComparer.Ordinal);
        private readonly Dictionary<string,string> replicaErrors=new Dictionary<string,string>(StringComparer.Ordinal);
        private TimeSpan nextAudit;
        private void RequireSavedGold(WalletOrder o,WalletNativeFile disk)
        {
            RequireVictoryOrigin(disk,o);
            if(!WalletNative.TryGold(o.GoldSeal,o,out int primary)||o.GoldPrimary!=primary||WalletNative.RoleMarker(disk,o)!=o.GoldSeal||
                WalletNative.WorldMarker(disk,o)!=Sealed(o,o.GoldSeal))throw new InvalidDataException("The original upstream adventure or role gold receipt is absent or differs.");
        }
        private string? CheckCompleted(WalletOrder o)
        {
            try
            {
                if(Authority)
                {
                    var save=WalletNative.CurrentSave();
                    if(save==null||WalletNative.SaveId(save)!=o.Save||host.LocalPlayer.Id!=o.Host)throw new InvalidDataException("The issuing host and original adventure are unavailable.");
                    RequireSavedGold(o,WalletNative.ReadAdventure(save));
                }
                else if(replicaErrors.TryGetValue(o.Id,out var missing))return missing;
                if(RoleTable.Instance?.Id!=o.Actor||!RoleTable.Instance.SpecialVarMap.TryGetValue(o.Field,out var mark)||mark!=o.GoldSeal)
                    throw new InvalidDataException("The loaded role does not contain the completed original gold entry.");
                var profile=Singleton<GameRuntimeData>.Instance;
                if(profile==null||profile.PlayerId!=o.Profile||host.LocalPlayer.Id!=o.Actor)throw new InvalidDataException("The original personal profile is unavailable.");
                var person=journal.ReadPerson(o,profile.PlayerId);
                if(o.FromSettlement)
                {
                    if(!person.GoldStarted||person.GoldPrimary!=o.GoldPrimary||person.Terms!=o.Terms())
                        throw new InvalidDataException("The original damage dividend has no matching personal gold notification.");
                    localReasons.Remove(o.Id);
                    return null;
                }
                if(!person.TruthComplete||person.Terms!=o.Terms()||person.TruthProof!=o.TruthSeal||person.TruthProof!=WalletNative.TruthStamp(o,person.TruthBefore,person.TruthAfter)||
                    !profile.Variables.TryGetValue(o.Field,out var live)||live!=o.TruthSeal||WalletNative.Marker(WalletNative.ReadProfile(profile).Data["Variables"],o.Field)!=o.TruthSeal)
                    throw new InvalidDataException("The original player truth receipt, native file or loaded profile has been rolled back or differs.");
                localReasons.Remove(o.Id);return null;
            }
            catch(Exception e){string message=e.GetBaseException().Message;Issue(o.Id,message);return message;}
        }
        private void PollCompleted(SaveInfo save)
        {
            if(RuntimeClock.Elapsed<nextAudit)return;nextAudit=RuntimeClock.AfterSeconds(3);
            var complete=orders.Values.Where(r=>r.Status==CardWalletStatus.Completed||r.Status==CardWalletStatus.GoldSealed).ToArray();
            if(complete.Length==0)return;
            WalletNativeFile? disk=null;string? failure=null;
            try{disk=WalletNative.ReadAdventure(save);}catch(Exception error){failure=error.GetBaseException().Message;}
            bool changed=false;
            foreach(var row in complete)
            {
                string? reason=failure;
                if(reason==null)try{RequireSavedGold(row,disk!);}catch(Exception error){reason=error.GetBaseException().Message;}
                if(completedGoldErrors.TryGetValue(row.Id,out var before)&&before==reason)continue;
                if(reason==null)changed|=completedGoldErrors.Remove(row.Id);
                else{completedGoldErrors[row.Id]=reason;Issue(row.Id,reason);changed=true;}
            }
            if(changed)network.ProjectionsChanged();
        }
    }
}
