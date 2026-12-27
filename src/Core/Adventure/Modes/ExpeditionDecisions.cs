using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch.UI.Window;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes
{
    internal sealed class ExpeditionAnswer
    {
        public string Order="",Action="",Target="",Intent="",PhysicalStep="";
        public Dictionary<string,string>? Draws;
        public int Slot,Revision;
    }
    internal sealed partial class AdventureModeService
    {
        private INetworkActionApi? choiceChannel;
        internal ExpeditionChoicePanel? expeditionChoices;
        internal static RoleTable? OriginalExpeditionRole(string player)=>HostRole(player);
        internal NativeModes? ExpeditionHost=>native;
        private void AttachExpeditionChoices(NetworkActionService network,INetworkActionApi channel)
        {
            choiceChannel=channel;
            var spec=new NetworkActionSpec("ExpeditionChoice",1,ScopeKind.Adventure,NetworkInitiator.RoomMember,"CheckExpeditionChoice.v1","WriteExpeditionChoice.v1");
            Result<Unit> Check(ScopeRef scope,string who,ExpeditionAnswer a)=>scopes.IsLive(scope)&&scope.Equals(ActiveScope)&&native!=null&&VerifiedFinaleMembers().Contains(who)?
                native.ChangeExpeditionChoice(who,a,false):No(CoreErrorCode.ScopeClosed,"原存档、房间或玩家已经离开。");
            var r=channel.RegisterNetworkAction<ExpeditionAnswer>(spec,c=>Check(c.Scope,c.Player.Id,c.Payload),(tx,c)=>
            {
                string who=c.Player.Id;var a=c.Payload;
                var staged=operations.StageNativeStep(netOwner!,tx,"ExpeditionChoice."+a.Order+"."+a.Intent,()=>Check(c.Scope,who,a),()=>
                {var applied=native!.ChangeExpeditionChoice(who,a,true);if(!applied.IsSuccess)throw new InvalidOperationException(applied.Error.Message);});
                return staged.IsSuccess?NetworkCommandWire.TextReceipt(a.Order):Result<string>.Failure(staged.Error);
            });
            if(!r.IsSuccess)throw new InvalidOperationException(r.Error.Message);
        }
        internal Result<Unit> ChooseExpedition(ExpeditionDecision row,string action,int slot,string target)
        {
            if(choiceChannel==null||native==null)return No(CoreErrorCode.SourceUnavailable,"模式指令尚未就绪。");
            var answer=new ExpeditionAnswer{Order=row.Id,Action=action,Revision=row.Revision,Slot=slot,Target=target};
            answer.Intent=OpeningOrder.Hash(new object[]{row.Id,row.Revision,action,slot,target,LocalMember});
            if(!IsRemote)return native.ChangeExpeditionChoice(LocalMember,answer,true);
            var result=choiceChannel.SubmitNetworkAction(new NetworkActionRequest<ExpeditionAnswer>("Core/ExpeditionChoice",1,ActiveScope,answer.Intent,answer));
            if(result.IsSuccess){choiceOrder=row.Id;choiceTicket=result.Value;}
            return result.IsSuccess?Ok():Result<Unit>.Failure(result.Error);
        }
    }
    internal sealed partial class NativeModes
    {
        private const string ChoiceColumn="Aura.Core.Expedition.Decisions";
        private ExpeditionDecision[] replicaChoices=Array.Empty<ExpeditionDecision>();
        private string seenChoices="";
        private TimeSpan pollDecisions;
        private ExpeditionChoiceBook? lastBook;
        private string? lastBookText;
        private ExpeditionChoiceBook ChoiceBook(ExpeditionFloor f,bool edit=false)
        {
            var save=GameSaveManager.GetNowSave();
            if(World.IsRemote||save?.GameVars==null||World.CurrentSave!=f.Save)throw new InvalidOperationException("原房主的存档不可读。");
            NativeWriteReceipt.Check(save);
            if(!save.GameVars.TryGetValue(ChoiceColumn,out var json))return ExpeditionChoiceBook.Empty(f);
            if(lastBook==null||lastBook.Run!=f.Run||lastBook.Mode!=f.Mode||lastBook.Save!=f.Save||lastBookText!=json)
            {
                lastBook=ExpeditionChoiceBook.Read(json,f);lastBookText=json;
            }
            return edit?lastBook.ForEdit():lastBook;
        }
        private void PersistDecisions(ExpeditionFloor f,ExpeditionChoiceBook book,int pressureAdd=0,int evolve=0)
        {
            var save=GameSaveManager.GetNowSave();
            if(World.IsRemote||save==null||f.Run!=book.Run||World.CurrentSave!=f.Save||installedPlan?.ModeId!=f.Mode)throw new InvalidOperationException("原房主的存档不能确认。");
            int before=f.Pressure,earlier=f.Evolution;
            NativeWriteReceipt.Check(save);
            string text;
            try
            {
                f.Pressure=checked(before+pressureAdd);f.Evolution=checked(earlier+evolve);
                text=JsonConvert.SerializeObject(f,Formatting.None);
                NativeWriteReceipt.Commit(save,()=>{},()=>{},(ExpeditionKey,text),(ChoiceColumn,book.Encode()));
            }
            catch
            {
                f.Pressure=before;f.Evolution=earlier;
                cachedFloor=null;cachedFloorText="";lastBook=null;lastBookText=null;
                throw;
            }
            cachedFloorText=text;cachedFloor=f;World.PublishFinale();
        }
        private bool AddDecision(ExpeditionChoiceBook book,ExpeditionFloor floor,string key,string member,bool hazard,int position=-1)
        {
            var policy=installedPlan!.Expedition!.Choices!;
            int needed=hazard?Math.Min(policy.MaximumRequired,1+(floor.Pressure-1)/policy.PressureStep):1;
            int growth=hazard&&floor.Floor>=installedPlan.Expedition.EndlessFloor?policy.EndlessPressurePerVictory:0;
            var row=ExpeditionDecision.Create(floor,key,member,hazard?policy.Hazards:policy.Milestones,needed,growth,Stamp(installedPlan),position);
            if(book.Rows.ContainsKey(row.Id))return false;
            row.AwaitingPackOffer=!hazard&&row.Pool.Any(option=>option.Terms.Any(term=>term.Kind is ExpeditionEffect.GivePackCard or ExpeditionEffect.ChooseRelic));
            book.Rows.Add(row.Id,row);
            return true;
        }
        private void CreateFloorDecisions(ExpeditionFloor f)
        {
            var plan=installedPlan;var policy=plan?.Expedition?.Choices;
            if(policy==null||World.IsRemote||AuthorityFinale()!=null)return;
            var members=World.VerifiedFinaleMembers();if(members.Length==0)return;
            var book=ChoiceBook(f,true);bool changed=false;
            if(!f.PressureSeeded)
            {
                int pressure=policy.InitialPressure-f.Pressure;
                if(f.Floor>=plan!.Expedition!.EndlessFloor)pressure=Math.Max(pressure,policy.EndlessPressureMinimum-f.Pressure);
                f.PressureSeeded=true;
                try{PersistDecisions(f,book,pressure,0);}catch{f.PressureSeeded=false;throw;}
            }
            // Process earlier unfinished hazards before the guard for a new floor. No existing
            // player approval, physical original or grant receipt can change package identity.
            string release=Stamp(plan!);
            ExpeditionOffer[]? milestones=null,hazards=null;
            foreach(var row in book.Rows.Values.Where(r=>!r.SharedApplied&&(r.Hazard||r.Floor==f.Floor||r.Accepted)))
            {
                var current=row.Hazard?(hazards??=policy.Hazards.Select(ExpeditionOffer.Freeze).ToArray()):
                    (milestones??=policy.Milestones.Select(ExpeditionOffer.Freeze).ToArray());
                changed|=row.RefreshUnapproved(release,current,ExpeditionGrant.PublishedCard);
                if(row.CanReselect&&row.Source==release&&members.Contains(row.Owner)&&row.Picks.Count==1&&
                    AdventureModeService.OriginalExpeditionRole(row.Owner) is {IsStarted:true} owner&&ExpeditionGrant.Identified(owner))
                {
                    if(LostTarget(row,owner,row.Owner==World.LocalMember))
                    {row.ReturnUnapproved();changed=true;}
                }
            }
            if(!World.CanTravelOpening(true,out _)||ExpeditionProgress.Shock(book.Rows.Values,members,f.Floor)!=null)
            {if(changed)PersistDecisions(f,book);return;}
            if(f.Floor<plan!.Expedition!.EndlessFloor)changed|=AddDecision(book,f,"floor","",true);
            if(f.Floor>=policy.FirstMilestone&&ExpeditionProgress.Shock(book.Rows.Values,members,f.Floor)==null)
                foreach(string member in members)changed|=AddDecision(book,f,"milestone",member,false);
            if(changed)PersistDecisions(f,book);
        }
        internal static void ExpeditionWon(BattlePolicy? battle)
        {
            var h=ActiveExpedition();var node=battle?.Expedition;
            if(h==null||node==null||h.World.IsRemote||!battle!.IsCurrent(battle.Adventure)||h.installedPlan?.Expedition?.Choices==null||
                node.Floor<h.installedPlan.Expedition.EndlessFloor)return;
            var f=h.ReadFloor();
            if(f?.Visited==null||EncounterStamp(f)!=OpeningEquivalent(f,node))return;
            var book=h.ChoiceBook(f,true);string key="victory."+node.Position+"."+node.Destination;
            if(h.AddDecision(book,f,key,"",true,node.Position))h.PersistDecisions(f,book);
        }
        private static string OpeningEquivalent(ExpeditionFloor f,ExpeditionEncounter encounter)=>Aura.Foundation.Storage.AtomicFileStore.Key(f.Save+"\n"+f.Mode+"\n"+JsonConvert.SerializeObject(encounter));
        private bool NeedsDecisions()
        {
            var f=ReadFloor();if(installedPlan?.Expedition?.Choices==null)return false;
            if(f==null)return true;
            if(!World.IsRemote)CreateFloorDecisions(f);
            return LocalProgress(f).Pending;
        }
        internal ExpeditionDecision[] LocalExpeditionRows()
        {
            if(ActiveExpedition()!=this||installedPlan?.Expedition?.Choices==null||!World.HostAccess.HasLocalPlayer)return Array.Empty<ExpeditionDecision>();
            var f=ReadFloor();if(f==null)return Array.Empty<ExpeditionDecision>();
            return World.IsRemote?replicaChoices:ProjectExpeditionRows(ChoiceBook(f),f,World.LocalMember);
        }
        private ExpeditionDecision[] ProjectExpeditionRows(ExpeditionChoiceBook book,ExpeditionFloor f,string member)
        {
            var shock=ExpeditionProgress.Shock(book.Rows.Values,World.VerifiedFinaleMembers(),f.Floor);
            return book.Rows.Values.Where(d=>(shock==null||shock==d||d.Accepted)&&d.VisibleTo(member)&&(d.Floor==f.Floor||d.Reselect||d.Hazard&&!d.SharedApplied||d.Accepted&&d.Members.Contains(member)&&!d.Proofs.ContainsKey(member))&&
                (!d.SharedApplied||d.Members.Contains(member)&&!d.Proofs.ContainsKey(member))).OrderBy(d=>d.Floor).ThenBy(d=>d.Position)
                .ThenByDescending(d=>d.Hazard).ThenBy(d=>d.Id,StringComparer.Ordinal).Select(d=>MemberDecision(d,member)).ToArray();
        }
        internal static ExpeditionDecision MemberDecision(ExpeditionDecision decision,string member)
        {
            if(string.IsNullOrEmpty(member)||!decision.VisibleTo(member))throw new InvalidOperationException("不能读取其他玩家的选择。");
            var copy=JObject.FromObject(decision).ToObject<ExpeditionDecision>()!;
            void KeepOwn<T>(Dictionary<string,T> rows)
            {
                foreach(var other in rows.Keys.Where(id=>id!=member).ToArray())rows.Remove(other);
            }
            KeepOwn(copy.Proofs);KeepOwn(copy.Missing);KeepOwn(copy.OriginalRoles);
            KeepOwn(copy.ExpectedMissing);KeepOwn(copy.Checkpoints);KeepOwn(copy.Approvals);
            if(copy.Approvals.TryGetValue(member,out var approved)){approved.Last=null;approved.Observed.Clear();}
            copy.CostKeys=null;
            return copy;
        }
        internal void ProjectExpeditionChoices(string recipient,IDictionary<string,string> values)
        {
            if(ActiveExpedition()!=this||World.IsRemote||installedPlan?.Expedition?.Choices==null)return;
            var f=ReadFloor();if(f==null)return;
            var book=ChoiceBook(f);var status=Progress(f,book);
            status.Rows=ProjectExpeditionRows(book,f,recipient);
            status.Deferred=book.DeferredFor(recipient);
            if(status.Deferred.Length!=0)
            {
                status.DeferredKey=DeferredKey(f,recipient,status.Deferred);
                status.DeferredAllowed=deferredConsent.Allowed(recipient,status.DeferredKey);
            }
            if(status.Stage=="shock"&&status.Rows.Any(r=>r.Id==readyOrder)&&readyCosts.TryGetValue(recipient,out var key))
                status.ReadyKey=key;
            ExpeditionProjection.Write(status,values);
        }
        internal void ReceiveExpeditionChoices(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
        {
            if(!World.IsRemote||scope.Kind!=ScopeKind.Adventure||!delta.TryGetValue(ExpeditionProjection.Header,out var json))return;
            replicaChoicesScope=null;
            if(json==null)
            {
                remoteProgress=new ExpeditionProgress();replicaChoices=Array.Empty<ExpeditionDecision>();
                pendingRoleGrant=false;LocalChoiceCount=0;
                return;
            }
            var progress=ExpeditionProjection.Read(json,delta);
            if(progress==null)return;
            var all=progress.Rows;
            var f=ReadFloor();if(f==null||all.Any(d=>!d.Valid(f.Run,f.Save,f.Mode)||!d.VisibleTo(World.LocalMember))||
                progress.Deferred==null||progress.Deferred.Any(card=>card==null||!card.ValidFor(World.LocalMember)))return;
            remoteProgress=progress;replicaChoices=all;replicaChoicesScope=scope;
        }
        internal Result<Unit> ChangeExpeditionChoice(string actor,ExpeditionAnswer a,bool write)
        {
            try
            {
                var f=ReadFloor();
                if(ActiveExpedition()!=this||World.IsRemote||installedPlan?.Expedition?.Choices==null||f==null||AuthorityFinale()!=null||
                    !World.VerifiedFinaleMembers().Contains(actor)||a?.Order?.Length!=64||a.Intent?.Length!=64||a.Target==null||a.Target.Length>220)
                    return AdventureModeService.No(CoreErrorCode.ScopeClosed,"原房间、存档或目标不可用。");
                var book=ChoiceBook(f,true);
                if(!book.Rows.TryGetValue(a.Order,out var row))return AdventureModeService.No(CoreErrorCode.SourceUnavailable,"原选择未找到。");
                if(a.Action=="deferred-exit")return ChangeDeferredConsent(f,book,actor,a,write);
                if(!row.Accepted&&!row.SharedApplied)
                {
                    var members=World.VerifiedFinaleMembers();
                    var shock=ExpeditionProgress.Shock(book.Rows.Values,members,f.Floor);
                    if(!World.CanTravelOpening(true,out _)||shock!=null&&shock!=row||!row.Hazard&&Progress(f,book).Stage!="milestone")
                        return AdventureModeService.No(CoreErrorCode.Conflict,"请先完成首图整备和队伍震荡。");
                }
                if(a.Action=="ready")return ObserveMapReturn(row,actor,a,write);
                if(a.Action=="pack-offer")return StorePersonalOffer(f,book,row,actor,a,write);
                if(row.AwaitingPackOffer)return AdventureModeService.No(CoreErrorCode.SourceUnavailable,"正在等候受益人生成本次卡包奖励。");
                if(a.Action=="review-offer")return ReviewPersonalOffer(f,book,row,actor,a,write);
                if(a.Action=="prepare"||a.Action=="checkpoint"||a.Action=="complete")return VerifyRecipient(f,book,row,actor,a,write);
                if(!row.CanControl(actor,World.LocalMember)||
                    row.Floor!=f.Floor&&!((row.Hazard||row.Reselect)&&!row.SharedApplied&&row.Floor<f.Floor))
                    return AdventureModeService.No(CoreErrorCode.NotAuthorized,"该玩家无权改变原选项。");
                if(row.Revision!=a.Revision||row.Accepted||row.SharedApplied||row.Hazard&&a.Target.Length>0)return AdventureModeService.No(CoreErrorCode.StaleRevision,"原选择已变更，请重新读取。");
                if(a.Intent!=OpeningOrder.Hash(new object[]{row.Id,a.Revision,a.Action,a.Slot,a.Target,actor}))
                    return AdventureModeService.No(CoreErrorCode.InvalidInput,"该意图与原选择不匹配。");
                var role=AdventureModeService.OriginalExpeditionRole(actor);
                if(role==null||role.Id!=actor||!role.IsStarted||!ExpeditionGrant.Identified(role))return AdventureModeService.No(CoreErrorCode.SourceUnavailable,"原生角色未就绪。");
                bool Own=true;
                bool Available(string id)=>row.Hazard||ExpeditionGrant.Available(row.Pool.Single(p=>p.Id==id),role,actor==World.LocalMember);
                if(!row.Hazard&&a.Action=="confirm"&&row.Picks.Count==1)
                    Own=ExpeditionGrant.TargetAllowed(row.Pool.Single(p=>p.Id==row.Picks[0]),role,a.Target,actor==World.LocalMember);
                if(!Own)return AdventureModeService.No(CoreErrorCode.StaleRevision,"原玩家的目标或选中资源已不可用，保留领取资格。");
                string error=row.Change(a.Action,a.Slot,a.Target,World.VerifiedFinaleMembers(),Available);
                if(error.Length!=0)return AdventureModeService.No(CoreErrorCode.InvalidInput,error);
                if(row.Accepted)
                {
                    var roles=new Dictionary<string,RoleTable>(StringComparer.Ordinal);
                    foreach(var id in row.Members)
                    {
                        var original=AdventureModeService.OriginalExpeditionRole(id);
                        if(original?.Id!=id||!original.IsStarted||book.Rows.Values.Any(d=>d.Id!=row.Id&&d.Accepted&&d.Members.Contains(id)&&!d.Proofs.ContainsKey(id)))
                            return AdventureModeService.No(CoreErrorCode.Conflict,"原角色尚未就绪，或其上一笔实际回执尚在收集。");
                        roles[id]=original;
                    }
                    if(row.Hazard)
                    {
                        if(!ClearMap()||roles.Values.Any(role=>!ReadyForCosts(row,role)))
                            return AdventureModeService.No(CoreErrorCode.Conflict,"请等全员退出战后奖励并核对装备和主牌组。");
                        row.CostKeys=roles.ToDictionary(pair=>pair.Key,pair=>ExpeditionGrant.CostKey(row,pair.Value),StringComparer.Ordinal);
                        row.TeamMissing=row.TeamPenalty(row.Members,(member,option)=>ExpeditionGrant.MissingFor(roles[member],option.Terms));
                    }
                }
                if(write)PersistDecisions(f,book);
                return AdventureModeService.Ok();
            }
            catch(Exception e)
            {
                ExpeditionProblem(e);
                return AdventureModeService.No(CoreErrorCode.NeedsReconciliation,"保存的原选择或角色来源暂时无法核实，请保留原单并查看房主日志。");
            }
        }
        private ScopeRef? replicaChoicesScope;
        internal bool GrantStateReady(ScopeRef scope,string mode)=>ActiveExpedition()==this&&lifetime?.Adventure is ScopeRef current&&
            current.Equals(scope)&&installedPlan?.ModeId==mode&&ReadFloor()!=null&&(!World.IsRemote||replicaChoicesScope.Equals(scope));
        private bool pendingRoleGrant;
        internal int LocalChoiceCount {get;private set;}
        internal bool AwaitingRoleGrant(bool recheck)=>ActiveExpedition()==this&&
            (recheck?HasRoleGrant(LocalExpeditionRows()):pendingRoleGrant);
        private bool HasRoleGrant(IEnumerable<ExpeditionDecision> rows)=>rows.Any(d=>d.Accepted&&
            d.Members.Contains(World.LocalMember)&&!d.Proofs.ContainsKey(World.LocalMember));
        internal void TickDecisions()
        {
            if(ActiveExpedition()!=this||installedPlan?.Expedition?.Choices==null||RuntimeClock.Elapsed<pollDecisions)return;
            pollDecisions=RuntimeClock.AfterMilliseconds(300);
            try
            {
                World.ObserveChoiceReceipt();
                var f=ReadFloor();if(f==null)return;
                var view=UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI");
                if(!World.IsRemote&&view!=null&&OwnsView(view)&&view.isActiveAndEnabled&&World.EncounterBattle==null)CreateFloorDecisions(f);
                if(view!=null&&OwnsView(view)&&ClearMap())
                {
                    SettleExpeditionGrants(f);
                    SettleDeferredCards(f);
                }
            }catch(Exception e){ExpeditionProblem(e);}
            // A failed settlement must not hide its source decision or unlock the original role.
            try
            {
                var local=LocalExpeditionRows();LocalChoiceCount=local.Length;pendingRoleGrant=HasRoleGrant(local);
                ReportMapReturn(local);
                if(ClearMap())CapturePersonalOffer(local);
                RefreshExpeditionPanel(local);
                string fingerprint=OpeningOrder.Hash(local.Select(d=>new {d.Id,d.Revision,d.SharedApplied,Done=d.Proofs.ContainsKey(World.LocalMember)}).ToArray());
                if(seenChoices!=fingerprint){seenChoices=fingerprint;World.expeditionChoices?.Notice();}
            }catch(Exception e){pendingRoleGrant=true;ExpeditionProblem(e);}
        }
    }
}
