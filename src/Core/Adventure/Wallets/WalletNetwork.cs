using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Api.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Wallets
{
    internal sealed partial class CardWalletService
    {
        private sealed class Report
        {
            public string Id="",Kind="",Profile="",Terms="",Seal="";
            public int Before,Multiplier,Primary,TruthBefore,TruthAfter;public int? AfterCallbacks;
        }
        private sealed class View
        {
            public WalletOrder Order=null!;public bool GoldBaseline;public string Room="",EvidenceError="";public long Membership;
        }
        private sealed class Outgoing
        {
            internal string Digest="";internal int Attempt;internal NetworkTicket? Ticket;internal TimeSpan Retry;
        }
        private readonly Dictionary<string,Outgoing> reports=new Dictionary<string,Outgoing>(StringComparer.Ordinal);
        private readonly HashSet<string> unsealedJournal=new HashSet<string>(StringComparer.Ordinal);
        private INetworkActionApi actions=null!;
        private IDisposable projection=null!;
        private void ConfigureNetwork()
        {
            actions=network.Bind(host);
            var result=actions.RegisterNetworkAction<Report>(new NetworkActionSpec("CardWalletReport",1,ScopeKind.Adventure,NetworkInitiator.RoomMember,
                "Wallet.OriginalOwner.v1","Wallet.AdvanceGrant.v1","Wallet.OriginalReceipt.v1"),c=>Validate(c.Scope,c.Player.Id,c.Payload),(stage,c)=>
                {
                    var r=c.Payload;var step=operations.StageNativeStep(host,stage,"CardWallet/"+r.Id,()=>Validate(c.Scope,c.Player.Id,r),()=>Receive(c.Player.Id,r));
                    return step.IsSuccess?NetworkCommandWire.TextReceipt(r.Id):Result<string>.Failure(step.Error);
                });
            if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);
            projection=network.RegisterMemberProjection("Adventure.CardWallets.v1",Project,Consume);
        }
        private IReadOnlyDictionary<string,string> Project(ScopeRef scope,string actor)
        {
            var rows=new Dictionary<string,string>();if(scope.Kind!=ScopeKind.Adventure||!Authority||currentHost!=host.LocalPlayer.Id)return rows;
            var save=WalletNative.CurrentSave();if(save==null||WalletNative.SaveId(save)!=currentSave)return rows;
            var room=network.CurrentMembership;
            foreach(var order in orders.Values.Where(r=>r.Actor==actor&&!unsealedJournal.Contains(r.Id)))
            {
                string evidence="";bool canWrite=false;
                if(order.Status==CardWalletStatus.GoldSealed||order.Status==CardWalletStatus.Completed||order.Status==CardWalletStatus.GoldAuthorized||order.Status==CardWalletStatus.SavingGold)
                {
                    try
                    {
                        var actual=WalletNative.ReadAdventure(save);
                        RequireVictoryOrigin(actual,order);
                        if(order.Status==CardWalletStatus.GoldAuthorized||order.Status==CardWalletStatus.SavingGold)
                        {
                            string? world=WalletNative.WorldMarker(actual,order),role=WalletNative.RoleMarker(actual,order);
                            canWrite=order.Status==CardWalletStatus.GoldAuthorized&&world==Prepared(order)&&role==WalletNative.RoleReservation(order);
                            if(!canWrite&&!(WalletNative.TryGold(role,order,out _)&&(world==Prepared(order)||world==Sealed(order,role!))))
                                throw new InvalidDataException("The original adventure lacks its matching unspent native gold reservation.");
                        }
                        else RequireSavedGold(order,actual);
                    }
                    catch(Exception e){evidence="The host could not verify the original adventure and role wallet evidence.";Issue(order.Id,e.GetBaseException().Message);}
                }
                rows[order.Id]=JsonConvert.SerializeObject(new View{Order=order,GoldBaseline=canWrite,Room=room.RoomId,Membership=room.Generation,EvidenceError=evidence});
            }
            return rows;
        }
        private void Consume(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
        {
            if(scope.Kind!=ScopeKind.Adventure||Authority||!host.HasLocalPlayer)return;
            if(!replicaScope.Equals(scope)){replica.Clear();reports.Clear();replicaScope=scope;}
            var room=network.CurrentMembership;
            foreach(var kv in delta)
            {
                if(kv.Value==null){replica.Remove(kv.Key);reports.Remove(kv.Key);replicaErrors.Remove(kv.Key);continue;}
                var v=JsonConvert.DeserializeObject<View>(kv.Value);var o=v?.Order;
                if(o==null||!o.Valid()||o.Id!=kv.Key||o.Actor!=host.LocalPlayer.Id||o.Host!=room.HostMember||v!.Room!=room.RoomId||v.Membership!=room.Generation)continue;
                if(v.EvidenceError.Length>0)replicaErrors[o.Id]=v.EvidenceError;else replicaErrors.Remove(o.Id);
                o.OriginalGoldBaseline=v.GoldBaseline;replica[o.Id]=o;
            }
            next=TimeSpan.MinValue;
        }
        private Result<Unit> Validate(ScopeRef scope,string sender,Report r)
        {
            if(!Authority||scope.Kind!=ScopeKind.Adventure||!scopes.IsLive(scope)||r==null||!WalletNative.Digest(r.Id)||!Name(r.Profile)||
                !orders.TryGetValue(r.Id,out var o)||o.Actor!=sender||o.Host!=host.LocalPlayer.Id||unsealedJournal.Contains(o.Id)||
                WalletNative.CurrentSave() is not Data.Save.SaveInfo save||WalletNative.SaveId(save)!=o.Save||
                network.CurrentMembership.Connected&&!network.CurrentMembership.Members.Contains(sender))return Fail("The original authenticated adventure reward is unavailable.");
            if(o.Profile.Length>0&&o.Profile!=r.Profile)return Fail("The native player profile changed.");
            if(o.VictoryPlan!=null)try{RequireVictoryOrigin(WalletNative.ReadAdventure(save),o);}
                catch(Exception){return Fail("The host cannot verify the original winner and admitted dividend.");}
            if(r.Kind=="cancel-trade")
            {
                if(!WalletNative.Digest(o.Trade)||o.GoldReported||o.Status!=CardWalletStatus.AwaitingOwner&&o.Status!=CardWalletStatus.GoldAuthorized&&o.Status!=CardWalletStatus.Cancelled)
                    return Fail("The original trade is already executing.");
                if(o.Status==CardWalletStatus.GoldAuthorized)
                {
                    var evidence=WalletNative.ReadAdventure(save);
                    if(WalletNative.WorldMarker(evidence,o)!=Prepared(o)||WalletNative.RoleMarker(evidence,o)!=WalletNative.RoleReservation(o))
                        return Fail("The native wallet cannot prove the trade was unwritten.");
                }
                return Ok();
            }
            if(r.Kind=="ready")
            {
                if(o.Proposal>0)return o.MoneyBefore==r.Before&&o.Multiplier==r.Multiplier?Ok():Fail("The personal preflight differs from the original.");
                var role=WalletNative.HostRole(sender);
                if(r.Before<0||r.TruthBefore<0||(long)r.TruthBefore+o.Truth>int.MaxValue||role==null||(int)role.Money!=r.Before||role.MoneyMultiplier!=r.Multiplier)
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Waiting for the current original native role and profile wallet.");
                return Ok();
            }
            if(o.Proposal<1||r.Terms!=o.Terms())return Fail("Original wallet terms differ.");
            if(r.Kind=="rebase")
            {
                if(o.Status!=CardWalletStatus.GoldAuthorized||o.GoldReported||r.Before<0||r.TruthBefore<0||(long)r.TruthBefore+o.Truth>int.MaxValue)return Fail("The prior grant is already executing or cannot be rebased.");
                var role=WalletNative.HostRole(sender);var snapshot=WalletNative.ReadAdventure(save);
                if(role==null||(int)role.Money!=r.Before||role.MoneyMultiplier!=r.Multiplier||
                    role.SpecialVarMap.TryGetValue(o.Field,out var actual)&&actual!=WalletNative.RoleReservation(o)||
                    WalletNative.WorldMarker(snapshot,o)!=Prepared(o)||WalletNative.RoleMarker(snapshot,o)!=WalletNative.RoleReservation(o))
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Waiting for both original unwritten native wallet reservations and the current actor balance.");
                return Ok();
            }
            if(r.Kind=="gold")
            {
                if(r.Primary<0||r.Primary>2147483646||r.AfterCallbacks<0||r.AfterCallbacks>2147483646||r.Seal!=WalletNative.RoleStamp(o,r.Primary))return Fail("The original gold notification is inconsistent.");
                if(o.GoldReported)return o.GoldPrimary==r.Primary?Ok():Fail("The original native gold amount conflicts.");
                return o.Status==CardWalletStatus.GoldAuthorized?Ok():Fail("Gold is not authorized in this phase.");
            }
            if(o.FromSettlement)
            {
                if(r.Kind!="gold-final"||o.Status!=CardWalletStatus.GoldSealed&&o.Status!=CardWalletStatus.Completed||r.Seal!=o.GoldSeal)return Fail("The original settlement gold receipt differs.");
                RequireSavedGold(o,WalletNative.ReadAdventure(save));
                return Ok();
            }
            if(r.Kind!="truth"||o.Status!=CardWalletStatus.GoldSealed&&o.Status!=CardWalletStatus.Completed||r.TruthBefore<0||
                (long)r.TruthAfter-r.TruthBefore!=o.Truth||r.Seal!=WalletNative.TruthStamp(o,r.TruthBefore,r.TruthAfter))return Fail("The original truth seal or amount differs.");
            var disk=WalletNative.ReadAdventure(save);
            if(WalletNative.RoleMarker(disk,o)!=o.GoldSeal||WalletNative.WorldMarker(disk,o)!=Sealed(o,o.GoldSeal))
                return Fail("The original upstream gold seal is missing.");
            return o.Status!=CardWalletStatus.Completed||o.TruthSeal==r.Seal?Ok():Fail("The completed personal receipt differs.");
        }
        private static Result<Unit> Fail(string why)=>Result<Unit>.Failure(CoreErrorCode.Conflict,why);
        private static Result<Unit> Ok()=>Result<Unit>.Success(Unit.Value);
        private void Receive(string sender,Report r)
        {
            var o=orders[r.Id];
            if(r.Kind=="cancel-trade"&&o.Status!=CardWalletStatus.Cancelled)
            {o.Status=CardWalletStatus.Cancelled;o.Reason="原出牌、原回合或本人钱包前值已变化，本单未扣付。";Persist(o);}
            else if(r.Kind=="ready"&&o.Proposal==0)
            {
                o.Profile=r.Profile;o.MoneyBefore=r.Before;o.Multiplier=r.Multiplier;o.MoneyAfter=WalletNative.MoneyAfter(r.Before,o.Gold,r.Multiplier);
                o.TruthBefore=r.TruthBefore;o.Proposal=1;Persist(o);
            }
            else if(r.Kind=="gold"&&!o.GoldReported)
            {o.GoldReported=true;o.GoldPrimary=r.Primary;o.GoldAfterCallbacks=r.AfterCallbacks;Persist(o);}
            else if(r.Kind=="rebase")
            {
                o.PreviousReservation=Prepared(o);o.PreviousRoleReservation=WalletNative.RoleReservation(o);o.MoneyBefore=r.Before;o.Multiplier=r.Multiplier;
                o.MoneyAfter=WalletNative.MoneyAfter(r.Before,o.Gold,r.Multiplier);o.TruthBefore=r.TruthBefore;o.Proposal=checked(o.Proposal+1);
                o.Status=CardWalletStatus.AwaitingOwner;o.OriginalGoldBaseline=false;Persist(o);
            }
            else if(r.Kind=="gold-final"&&o.FromSettlement&&o.Status==CardWalletStatus.GoldSealed)
            {o.ActualTruth=0;o.Status=CardWalletStatus.Completed;Persist(o);}
            else if(r.Kind=="truth"&&o.Status==CardWalletStatus.GoldSealed)
            {o.TruthBefore=r.TruthBefore;o.ActualTruth=r.TruthAfter-r.TruthBefore;o.TruthSeal=r.Seal;o.Status=CardWalletStatus.Completed;Persist(o);}
            next=TimeSpan.MinValue;
        }
        private void Send(ScopeRef scope,WalletOrder o,Report report)
        {
            report.Id=o.Id;
            if(Authority)
            {var ok=Validate(scope,host.LocalPlayer.Id,report);if(!ok.IsSuccess)throw new InvalidDataException(ok.Error.Message);Receive(host.LocalPlayer.Id,report);return;}
            string digest=WalletOrder.Hash(new[]{JsonConvert.SerializeObject(report)});
            if(!reports.TryGetValue(o.Id,out var pending)||pending.Digest!=digest)reports[o.Id]=pending=new Outgoing{Digest=digest};
            if(RuntimeClock.Elapsed<pending.Retry)return;pending.Retry=RuntimeClock.AfterSeconds(1);
            if(pending.Ticket!=null)
            {
                var status=actions.GetNetworkResult(pending.Ticket);
                if(status.IsSuccess&&(status.Value.Status==OperationStatus.Accepted||status.Value.Status==OperationStatus.Committed))return;
                pending.Ticket=null;pending.Attempt++;
            }
            var sent=actions.SubmitNetworkAction(new NetworkActionRequest<Report>(host.Provider.Value+"/CardWalletReport",1,scope,
                "wallet/"+digest+"/"+pending.Attempt.ToString(CultureInfo.InvariantCulture),report));
            if(sent.IsSuccess)pending.Ticket=sent.Value;else Issue(o.Id,sent.Error.Message);
        }
    }
}
