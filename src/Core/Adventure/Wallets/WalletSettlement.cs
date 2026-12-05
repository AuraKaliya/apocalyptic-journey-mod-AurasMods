using System;
using System.IO;
using Aura.Core.Api.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using Data.Save;

namespace Aura.Core.Adventure.Wallets
{
    internal sealed partial class CardWalletService
    {
        private static string Prepared(WalletOrder o)=>"prepared/"+o.Terms();
        private static string Sealed(WalletOrder o,string proof)=>"sealed/"+proof;
        private void HostStep(SaveInfo save,WalletOrder o)
        {
            if(!Authority||!ReferenceEquals(save,WalletNative.CurrentSave())||o.Save!=WalletNative.SaveId(save)||o.Host!=host.LocalPlayer.Id)return;
            if(o.Status==CardWalletStatus.Cancelled||o.Proposal==0)return;
            var disk=WalletNative.ReadAdventure(save);string? world=WalletNative.WorldMarker(disk,o),role=WalletNative.RoleMarker(disk,o);
            RequireVictoryOrigin(disk,o);
            var held=WalletNative.HostRole(o.Actor);string? live=null;held?.SpecialVarMap?.TryGetValue(o.Field,out live);
            if(o.Status==CardWalletStatus.AwaitingOwner)
            {
                if(world!=null&&world!=Prepared(o)&&world!=o.PreviousReservation)throw new InvalidDataException("The original native reservation conflicts with this wallet grant.");
                if(world!=Prepared(o)||role!=WalletNative.RoleReservation(o))
                {
                    if(role!=null&&role!=WalletNative.RoleReservation(o)&&role!=o.PreviousRoleReservation||held==null||
                        save.GameVars.TryGetValue(o.Field,out var prior)&&prior!=Prepared(o)&&prior!=o.PreviousReservation)
                        throw new InvalidDataException("The native adventure already contains another gold grant.");
                    if(held.SpecialVarMap.TryGetValue(o.Field,out var own)&&own!=WalletNative.RoleReservation(o)&&own!=o.PreviousRoleReservation)
                        throw new InvalidDataException("The latest native role already contains a different gold operation.");
                    held.SpecialVarMap[o.Field]=WalletNative.RoleReservation(o);GameSaveManager.UpdateRoles(held);
                    save.GameVars[o.Field]=Prepared(o);WalletNative.WriteAdventure(save);disk=WalletNative.ReadAdventure(save);
                    if(WalletNative.WorldMarker(disk,o)!=Prepared(o)||WalletNative.RoleMarker(disk,o)!=WalletNative.RoleReservation(o))
                        throw new IOException("The original adventure and role reservations were not saved.");
                }
                o.GoldBaseline=disk.Fingerprint;o.OriginalGoldBaseline=true;o.Status=CardWalletStatus.GoldAuthorized;Persist(o);return;
            }
            bool sealedProof=WalletNative.TryGold(role,o,out int actual)&&world==Sealed(o,role!);
            if(o.Status==CardWalletStatus.GoldSealed)
            {
                if(!sealedProof||o.GoldSeal!=role||o.GoldPrimary!=actual)throw new InvalidDataException("The original adventure gold seal was rolled back or changed.");
                localReasons.Remove(o.Id);return;
            }
            if(o.Status!=CardWalletStatus.GoldAuthorized&&o.Status!=CardWalletStatus.SavingGold)return;
            bool before=world==Prepared(o)&&role==WalletNative.RoleReservation(o);
            if(o.OriginalGoldBaseline!=before){o.OriginalGoldBaseline=before;network.ProjectionsChanged();}
            if(sealedProof)
            {
                o.GoldSeal=role!;o.GoldPrimary=actual;o.Status=CardWalletStatus.GoldSealed;Persist(o);return;
            }
            if(world!=Prepared(o)||role!=WalletNative.RoleReservation(o)&&!WalletNative.TryGold(role,o,out _))throw new InvalidDataException("The native adventure no longer contains the original pending gold grant.");
            if(!o.GoldReported)return;
            if(!WalletNative.TryGold(live,o,out int primary)||o.GoldPrimary!=primary||held==null)
                throw new InvalidDataException("Waiting for the original actor's authenticated native gold record.");
            if(o.Status!=CardWalletStatus.SavingGold){o.Status=CardWalletStatus.SavingGold;Persist(o);}
            // No setter here. The original actor already executed the native economy once.
            GameSaveManager.UpdateRoles(held);save.GameVars[o.Field]=Sealed(o,live!);WalletNative.WriteAdventure(save);
            disk=WalletNative.ReadAdventure(save);
            if(WalletNative.WorldMarker(disk,o)!=Sealed(o,live!)||WalletNative.RoleMarker(disk,o)!=live)
                throw new IOException("The adventure and its original role did not persist the same gold proof.");
            o.GoldSeal=live!;o.GoldPrimary=primary;o.Status=CardWalletStatus.GoldSealed;Persist(o);
        }
        private void PersonalStep(ScopeRef adventure,WalletOrder o)
        {
            if(!scopes.IsLive(adventure)||o.Actor!=host.LocalPlayer.Id||RoleTable.Instance is not RoleTable role||role.Id!=o.Actor||
                Singleton<GameRuntimeData>.Instance is not GameRuntimeData profile||string.IsNullOrWhiteSpace(profile.PlayerId))return;
            if(!Authority&&(!network.CurrentMembership.Connected||network.CurrentMembership.HostMember!=o.Host||!replicaScope.Equals(adventure)))return;
            if(!Authority&&replicaErrors.TryGetValue(o.Id,out var upstream))throw new InvalidDataException(upstream);
            if(Authority&&WalletNative.CurrentSave() is SaveInfo save&&WalletNative.SaveId(save)!=o.Save)return;
            if(o.Profile.Length>0&&o.Profile!=profile.PlayerId)throw new InvalidDataException("The original player's profile is not loaded.");
            if(o.Trade.Length!=0&&(o.Status==CardWalletStatus.AwaitingOwner||o.Status==CardWalletStatus.GoldAuthorized))
            {
                var original=journal.ReadPerson(o,profile.PlayerId);
                if(!original.GoldStarted&&(!TradeReady(o.Trade)||(int)role.Money!=o.TradeBefore))
                {
                    Send(adventure,o,new Report{Kind="cancel-trade",Profile=profile.PlayerId,Terms=o.Terms()});return;
                }
            }
            if(o.Status==CardWalletStatus.AwaitingOwner)
            {
                if(o.Proposal>0)return;
                int truth=o.FromSettlement?0:profile.Truth;
                if(!o.FromSettlement&&(WalletNative.ProfileTruth(WalletNative.ReadProfile(profile))!=truth||truth<0||(long)truth+o.Truth>int.MaxValue))
                    throw new InvalidDataException("The truth wallet is unsaved, unavailable or cannot accept this award.");
                if(!Authority)PlayerManager.Instance?.CmdSyncRoleTable(role);
                Send(adventure,o,new Report{Kind="ready",Profile=profile.PlayerId,Before=role.Money,Multiplier=role.MoneyMultiplier,TruthBefore=truth});return;
            }
            var person=journal.ReadPerson(o,profile.PlayerId);
            if(person.Terms.Length>0&&person.Terms!=o.Terms()&&person.GoldStarted)throw new InvalidDataException("The original personal wallet intent has different terms.");
            role.SpecialVarMap.TryGetValue(o.Field,out var mark);
            if(o.Status==CardWalletStatus.GoldAuthorized||o.Status==CardWalletStatus.SavingGold)
            {
                if(mark==null||mark==WalletNative.RoleReservation(o)||mark==o.PreviousRoleReservation)
                {
                    if(!o.OriginalGoldBaseline||o.Status!=CardWalletStatus.GoldAuthorized)
                        throw new InvalidDataException("The upstream adventure and original role do not currently prove this unwritten gold permission.");
                    if(person.GoldStarted)
                    {
                        if(person.GoldPrimary is not int primary||!o.OriginalGoldBaseline||(int)role.Money!=o.MoneyBefore||
                            person.Terms!=o.Terms()||person.Process==process)throw new InvalidDataException("The original gold notification cannot be replayed; its durable outcome or native role is unresolved.");
                        // The first original native notification was already durably witnessed. Restore only the known role state.
                        // Other listeners and their persistent rewards must never run a second time.
                        role.money=person.GoldAfterCallbacks??primary;role.SpecialVarMap[o.Field]=WalletNative.RoleStamp(o,primary);
                    }
                    else if((int)role.Money!=o.MoneyBefore||role.MoneyMultiplier!=o.Multiplier)
                    {
                        if(!o.OriginalGoldBaseline)throw new InvalidDataException("The previous gold write must be reconciled before changing its baseline.");
                        if(!Authority)PlayerManager.Instance?.CmdSyncRoleTable(role);
                        Send(adventure,o,new Report{Kind="rebase",Profile=profile.PlayerId,Terms=o.Terms(),Before=role.Money,Multiplier=role.MoneyMultiplier,TruthBefore=profile.Truth});return;
                    }
                    else
                    {
                        if(!WalletGoldCapture.Available)throw new InvalidOperationException("The original gold notification hook is unavailable.");
                        person.Terms=o.Terms();person.GoldStarted=true;person.Process=process;person.GoldBeforeFile=o.GoldBaseline;journal.SavePerson(person);
                        WalletGoldCapture.Add(role,o.Gold,primary=>{
                            person.GoldPrimary=primary;journal.SavePerson(person);role.SpecialVarMap[o.Field]=WalletNative.RoleStamp(o,primary);
                        });
                        person.GoldAfterCallbacks=role.Money;journal.SavePerson(person);
                    }
                    role.SpecialVarMap.TryGetValue(o.Field,out mark);
                }
                if(!WalletNative.TryGold(mark,o,out int observed))throw new InvalidDataException("The loaded role has no matching original gold notification.");
                if(person.GoldPrimary.HasValue&&person.GoldPrimary!=observed)throw new InvalidDataException("The local and native gold facts differ.");
                if(!Authority)PlayerManager.Instance?.CmdSyncRoleTable(role);
                Send(adventure,o,new Report{Kind="gold",Profile=profile.PlayerId,Terms=o.Terms(),Seal=mark!,Primary=observed,AfterCallbacks=person.GoldAfterCallbacks});return;
            }
            if(o.Status!=CardWalletStatus.GoldSealed)return;
            if(o.GoldSeal.Length==0||mark!=o.GoldSeal||!WalletNative.TryGold(mark,o,out int received)||o.GoldPrimary!=received)
                throw new InvalidDataException("The loaded role is missing its already-sealed adventure gold. Restore the original role.");
            if(Authority)
            {
                var original=WalletNative.ReadAdventure(WalletNative.CurrentSave()!);
                if(WalletNative.WorldMarker(original,o)!=Sealed(o,mark!)||WalletNative.RoleMarker(original,o)!=mark)
                    throw new InvalidDataException("The upstream adventure has no persisted matching gold proof.");
            }
            if(o.FromSettlement)
            {
                Send(adventure,o,new Report{Kind="gold-final",Profile=profile.PlayerId,Terms=o.Terms(),Seal=o.GoldSeal});
                return;
            }
            FinishTruth(adventure,o,person,profile);
        }
        private void FinishTruth(ScopeRef adventure,WalletOrder o,PersonalWalletOrder p,GameRuntimeData profile)
        {
            var disk=WalletNative.ReadProfile(profile);string? saved=WalletNative.Marker(disk.Data["Variables"],o.Field);
            profile.Variables.TryGetValue(o.Field,out var live);
            if(!p.TruthStarted)
            {
                if(saved!=null||live!=null)throw new InvalidDataException("The personal journal was lost while the profile retained an original truth marker.");
                int before=profile.Truth;if(before<0||WalletNative.ProfileTruth(disk)!=before||(long)before+o.Truth>int.MaxValue)
                    throw new InvalidDataException("Truth cannot be applied to this native profile balance.");
                p.Terms=o.Terms();p.TruthBefore=before;p.TruthAfter=checked(before+o.Truth);p.TruthBeforeFile=disk.Fingerprint;
                p.TruthProof=WalletNative.TruthStamp(o,before,p.TruthAfter);p.TruthStarted=true;journal.SavePerson(p);
            }
            if(p.TruthProof!=WalletNative.TruthStamp(o,p.TruthBefore,p.TruthAfter)||(long)p.TruthAfter-p.TruthBefore!=o.Truth)
                throw new InvalidDataException("The persisted truth intent is inconsistent.");
            string reservation=WalletNative.TruthReservation(o);
            if(!p.TruthReserved)
            {
                if(saved==null&&(live==null||live==reservation))
                {
                    profile.Variables[o.Field]=reservation;profile.Save();disk=WalletNative.ReadProfile(profile);
                    saved=WalletNative.Marker(disk.Data["Variables"],o.Field);live=profile.Variables[o.Field];
                }
                if(saved!=reservation||live!=reservation)throw new InvalidDataException("The personal profile failed to persist its original truth reservation.");
                p.TruthReserved=true;journal.SavePerson(p);
            }
            if(saved==reservation)
            {
                if(p.TruthComplete)throw new InvalidDataException("A completed personal truth grant has been rolled back.");
                if(live==reservation)
                {
                    int balance=profile.Truth;
                    if(WalletNative.ProfileTruth(disk)!=balance||balance<0||(long)balance+o.Truth>int.MaxValue)
                        throw new InvalidDataException("The current native truth wallet cannot accept its reserved award.");
                    if(p.TruthSetterStarted)
                    {
                        if(!p.TruthObserved||balance!=p.TruthBefore)
                            throw new InvalidDataException("The original truth notification may have run. Its native side effects cannot be replayed.");
                        profile.truth=p.TruthAfter;profile.Variables[o.Field]=p.TruthProof;profile.Save();
                    }
                    else
                    {
                        if(balance!=p.TruthBefore)
                        {p.TruthBefore=balance;p.TruthAfter=checked(balance+o.Truth);p.TruthProof=WalletNative.TruthStamp(o,balance,p.TruthAfter);}
                        p.TruthSetterStarted=true;journal.SavePerson(p);profile.Variables[o.Field]=p.TruthProof;
                        if(o.Truth==0){p.TruthObserved=true;journal.SavePerson(p);profile.Save();}
                        else WalletTruthCapture.Apply(profile,p.TruthAfter,primary=>{
                            if(primary!=p.TruthAfter)throw new InvalidDataException("The original truth notification has a different amount.");
                            p.TruthObserved=true;
                            try{journal.SavePerson(p);}catch{p.TruthObserved=false;throw;}
                        });
                    }
                }
                else if(live==p.TruthProof&&p.TruthObserved&&(int)profile.Truth==p.TruthAfter)profile.Save();
                else throw new InvalidDataException("The unsealed local truth write has uncertain native effects.");
                disk=WalletNative.ReadProfile(profile);saved=WalletNative.Marker(disk.Data["Variables"],o.Field);
            }
            if(!p.TruthObserved||saved!=p.TruthProof||!profile.Variables.TryGetValue(o.Field,out live)||live!=p.TruthProof)
                throw new InvalidDataException("The original truth notification, loaded profile and saved proofs do not all match this reward.");
            if(!p.TruthComplete){p.TruthComplete=true;journal.SavePerson(p);}
            Send(adventure,o,new Report{Kind="truth",Profile=p.Profile,Terms=o.Terms(),Seal=p.TruthProof,TruthBefore=p.TruthBefore,TruthAfter=p.TruthAfter});
        }
    }
}
