using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Newtonsoft.Json;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class HandMark { public string Career="",Skill="",Permit="",Declaration=""; }
        private sealed class Marked
        {
            public string[] Tags=Array.Empty<string>(),Once=Array.Empty<string>();
            public string Provider="",Member="",Room="";
            public long Membership;
            public HandStamp? Hand;
        }
        private sealed class PendingSkill
        {
            internal Active Actor=null!;
            internal FormSkillUse? FormUse;
            internal string Skill="";
            internal string Player="",Room="",Intent="";
            internal ScopeRef Battle;
            internal SessionAccess Source=null!;
            internal ScriptExecutor Executor=null!;
            internal NetworkTicket Ticket=null!;
            internal Action<ICareerTurn> Committed=null!;
        }
        private NetworkActionService network=null!;
        private SessionAccess system=null!;
        private INetworkActionApi commands=null!;
        private IDisposable projection=null!;
        private readonly Dictionary<(ScopeRef Scope,string Id,string Member),Marked> marks=new Dictionary<(ScopeRef,string,string),Marked>();
        private readonly HashSet<(ScopeRef,string)> seen=new HashSet<(ScopeRef,string)>();
        private readonly Dictionary<DataConfig,(ScopeRef Scope,Marked Mark)> generated=new Dictionary<DataConfig,(ScopeRef,Marked)>();
        private readonly Dictionary<(ScopeRef,string,string),int> cooldowns=new Dictionary<(ScopeRef,string,string),int>();
        private readonly Dictionary<(ScopeRef Scope,string Member,string Career),string> permits=new Dictionary<(ScopeRef,string,string),string>();
        private readonly Dictionary<(ScopeRef Scope,string Career),string> replicaPermits=new Dictionary<(ScopeRef,string),string>();
        private readonly Dictionary<(ScopeRef Scope,string Career),PendingSkill> pendingSkills=new Dictionary<(ScopeRef,string),PendingSkill>();
        private readonly Dictionary<ScopeRef,int> turns=new Dictionary<ScopeRef,int>();
        private readonly Dictionary<ScopeRef,object> turnListeners=new Dictionary<ScopeRef,object>();
        private const string PartyAction="CareerPartyHands";
        private void ConfigureNetwork(NetworkActionService transport,OperationCoordinator operations)
        {
            network=transport;system=new SessionAccess(scopes,"Core/Career","Rules",log);commands=network.Bind(system);
            RegisterHandEvidence(operations);
            var result=commands.RegisterNetworkAction<HandMark>(new NetworkActionSpec(PartyAction,1,ScopeKind.Battle,NetworkInitiator.RoomMember,
                "Career.SkillOwner.v1","Career.HandTags.v1"),CheckMark,(stage,context)=>
            {
                string id=context.Player.Id+"/"+context.IntentId;
                var group=FreezeRecipients(context.Scope,declarations[context.Payload.Career]);
                var mutation=operations.StageMemory(system,stage,"career-hands/"+id,()=>CheckMark(context),()=>
                {
                    var rule=declarations[context.Payload.Career];
                    foreach(var member in group)marks[(context.Scope,id,member.Member)]=member;
                    permits.Remove((context.Scope,context.Player.Id,rule.Spec.Career));
                    cooldowns[(context.Scope,context.Player.Id,rule.Spec.Career)]=DifficultyNextSkill(context.Scope,TurnNumber(context.Scope),rule.Spec.PartyHandCooldown);
                },()=>
                {
                    var rule=declarations[context.Payload.Career].Spec;
                    Aura.Core.Companions.NativeCompanions.TagSeatHands(rule.PartyHandTags,rule.OnceHandTags);
                    foreach(var m in group.Where(m=>m.Member==scopes.LocalPlayer.Id))ApplyMark(context.Scope,id,m);
                    network.ProjectionsChanged();
                });
                return mutation.IsSuccess?Result<string>.Success(JsonConvert.SerializeObject(group.Select(m=>new{m.Member,observed=m.Hand!=null,count=m.Hand?.Count}))):Result<string>.Failure(mutation.Error);
            });
            if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);
            projection=network.RegisterMemberProjection("Combat.CareerHands.v1",(scope,member)=>
            {
                var room=network.CurrentMembership;
                var values=marks.Where(x=>x.Key.Scope.Equals(scope)&&x.Key.Member==member&&x.Value.Room==room.RoomId&&x.Value.Membership==room.Generation)
                    .ToDictionary(x=>"fact/"+x.Key.Id,x=>JsonConvert.SerializeObject(x.Value));
                foreach(var receipt in deliveredHands.Where(x=>x.Key.Scope.Equals(scope)&&x.Key.Intent.StartsWith(member+"/",StringComparison.Ordinal)))
                    values["report/"+receipt.Key.Member+"/"+receipt.Key.Intent]=JsonConvert.SerializeObject(receipt.Value);
                var role=NativeCareer(member);
                if(role!=null&&declarations.TryGetValue(role,out var declaration)&&Permit(scope,member,declaration) is string permit)
                    values["permit/"+role]=permit;
                return values;
            },(scope,delta)=>
            {
                foreach(var p in delta)
                {
                    if(p.Key.StartsWith("permit/",StringComparison.Ordinal))
                    {
                        var key=(scope,p.Key.Substring(7));if(p.Value==null)replicaPermits.Remove(key);else replicaPermits[key]=p.Value;
                    }
                    else if(p.Key.StartsWith("fact/",StringComparison.Ordinal)&&p.Value!=null&&JsonConvert.DeserializeObject<Marked>(p.Value) is Marked mark)
                        ApplyMark(scope,p.Key.Substring(5),mark);
                    else if(p.Key.StartsWith("report/",StringComparison.Ordinal)&&p.Value!=null&&JsonConvert.DeserializeObject<HandOutcome>(p.Value) is HandOutcome report)
                    {
                        string end="/"+report.Intent;
                        if(p.Key.EndsWith(end,StringComparison.Ordinal))PresentHandReport(scope,p.Key.Substring(7,p.Key.Length-7-end.Length),report);
                    }
                }
            });
        }
        private void MarkFromSeat(ScopeRef scope,Declaration rule,ActorCardFrame frame)
        {
            // Freeze real hands using their original revisions. A projection has neither a
            // player connection nor a real player's skill permit to spend.
            string id="seat/"+frame.Deployment+"/"+frame.Action;
            var recipients=FreezeRecipients(scope,rule);
            foreach(var member in recipients)marks[(scope,id,member.Member)]=member;
            Aura.Core.Companions.NativeCompanions.TagSeatHands(rule.Spec.PartyHandTags,rule.Spec.OnceHandTags);
            foreach(var member in recipients.Where(m=>m.Member==scopes.LocalPlayer.Id))ApplyMark(scope,id,member);
            network.ProjectionsChanged();
        }
        private string? NativeCareer(string member)
        {
            if(member!=scopes.LocalPlayer.Id&&cards.Current is ScopeRef battle&&formViews.TryGetValue((battle,member),out var form)&&
                RankSeat(battle,form.Seat,form.Room,form.Epoch))return form.Role;
            RoleTable? role=null;
            if(member==scopes.LocalPlayer.Id)role=RoleTable.Instance;
            else if(GameServer.Instance?.RoleTables!=null)GameServer.Instance.RoleTables.TryGetValue(member,out role);
            return role?.Career?.data!=null&&role.Career.data.TryGetValue("Id",out var id)?id:null;
        }
        private string? Permit(ScopeRef scope,string member,Declaration d)
        {
            if(scope.Kind!=ScopeKind.Battle||d.Spec.PartyHandSkill==null||d.Spec.PartyHandTags.Count==0)return null;
            var key=(scope,member,d.Spec.Career);
            if(cooldowns.TryGetValue(key,out int ready)&&TurnNumber(scope)<ready)return null;
            if(!permits.TryGetValue(key,out var token))permits[key]=token=Guid.NewGuid().ToString("N");
            return token;
        }
        private Result<Unit> RequestMark(Active a,CareerMoment moment,string skill,ScriptExecutor executor,SessionAccess source,Action<ICareerTurn> committed)
        {
            var scope=a.Battle??cards.Current;
            if(moment!=CareerMoment.Skill||a.Rule.Spec.PartyHandSkill!=skill||!scope.HasValue||committed==null)
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Only the declared native skill can contribute these hand tags.");
            var key=(scope.Value,a.Rule.Spec.Career);
            if(pendingSkills.ContainsKey(key))return Result<Unit>.Failure(CoreErrorCode.Conflict,"上一笔职业技能仍在等待主机回执。");
            string? permit=network.CurrentMembership.IsHost?Permit(scope.Value,scopes.LocalPlayer.Id,a.Rule):
                replicaPermits.TryGetValue((scope.Value,a.Rule.Spec.Career),out var remote)?remote:null;
            if(permit==null)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"主机尚未确认本回合的职业技能。");
            string intent="hands-"+permit,local=scopes.LocalPlayer.Id,room=network.CurrentMembership.RoomId;
            var submitted=commands.SubmitNetworkAction(new NetworkActionRequest<HandMark>(system.Provider.Value+"/"+PartyAction,1,scope.Value,
                intent,new HandMark{Career=a.Rule.Spec.Career,Skill=skill,Permit=permit,Declaration=DeclarationKey(a.Rule)}));
            if(!submitted.IsSuccess)return Result<Unit>.Failure(submitted.Error);
            pendingSkills.Add(key,new PendingSkill{Actor=a,Skill=skill,Executor=executor,Ticket=submitted.Value,Committed=committed,
                Battle=scope.Value,Source=source,Player=local,Room=room,Intent=intent,FormUse=OriginalFormSkill(scope.Value,local,skill)});
            FinishSkill(key);
            return Result<Unit>.Success(Unit.Value);
        }
        private static string DeclarationKey(Declaration d)=>Aura.Foundation.Storage.AtomicFileStore.Key(JsonConvert.SerializeObject(new {
            d.Provider,d.Spec.Career,d.Spec.Version,d.Spec.PartyHandSkill,d.Spec.PartyHandCooldown,
            skills=d.Spec.Skills.OrderBy(x=>x,StringComparer.Ordinal),cards=d.Spec.Cards.OrderBy(x=>x,StringComparer.Ordinal),
            tags=d.Spec.PartyHandTags.OrderBy(x=>x,StringComparer.Ordinal),once=d.Spec.OnceHandTags.OrderBy(x=>x,StringComparer.Ordinal)}));
        private bool OriginalSkillOwner(PendingSkill p)
        {
            var role=RoleTable.Instance?.Career;
            var fight=FightManager.Instance;
            return p.Source.IsActive&&fight!=null&&fight.fightType!=FightType.Win&&fight.fightType!=FightType.Loss&&fight.fightType!=FightType.Escape&&
                scopes.IsLive(p.Battle)&&cards.Current.Equals(p.Battle)&&p.Player==scopes.LocalPlayer.Id&&
                p.Room==network.CurrentMembership.RoomId&&ReferenceEquals(role,p.Actor.Executor.dataConfig)&&
                ReferenceEquals(p.Actor.Unit,FightPlayer.Instance?.Status)&&ReferenceEquals(p.Actor.Unit,p.Executor.Self);
        }
        private void PublishSkillOutcome(PendingSkill p,string hostStatus,string localStatus,string reason)
        {
            if(hostStatus==OperationStatus.Committed.ToString()&&localStatus=="Completed")
            {ConfirmedFormSkill(p.FormUse);PublishMediaSkill(p.Battle,p.Player,p.Skill,"career-party/"+p.Player+"/"+p.Intent);}
            Diag.For(log, "career.party-skill")?.Write(
                ("intent", p.Intent), ("ticket", p.Ticket.Value), ("player", p.Player),
                ("scope", p.Battle.InstanceId), ("skill", p.Skill), ("authority", hostStatus),
                ("local", localStatus), ("reason", reason));
            if(reason.Length>0)UIManager.Instance?.GetUI<CaptionUI>("CaptionUI")?.ShowCaption(reason,CaptionStyle.Top,3f,1.5f,3);
        }
        private void FinishSkill((ScopeRef Scope,string Career) key,bool scopeEnded=false)
        {
            if(!pendingSkills.TryGetValue(key,out var p))return;
            var reply=commands.GetNetworkResult(p.Ticket);
            if(reply.IsSuccess&&reply.Value.Status==OperationStatus.Accepted&&!scopeEnded)return;
            pendingSkills.Remove(key);
            string status=reply.IsSuccess?reply.Value.Status.ToString():"Unknown";
            if(!reply.IsSuccess||reply.Value.Status!=OperationStatus.Committed)
            {
                string reason=reply.IsSuccess?reply.Value.Error?.Message??(scopeEnded?"原战斗已结束，主机结果尚待核实，本机职业技能续步未执行。":status):reply.Error.Message;
                PublishSkillOutcome(p,status,"Skipped",reason);return;
            }
            if(scopeEnded||!OriginalSkillOwner(p))
            {
                PublishSkillOutcome(p,status,"NeedsReconciliation","主机已处理队伍效果，原玩家、战斗或发起模块已退出，本机职业技能续步未执行。");return;
            }
            var turn=new Turn(this,p.Actor,p.Executor,CareerMoment.Skill,p.Skill,0,null,p.Source,()=>OriginalSkillOwner(p));
            try
            {
                p.Committed(turn);PublishSkillOutcome(p,status,"Completed","");
            }
            catch(Exception ex){PublishSkillOutcome(p,status,"NeedsReconciliation","主机已处理队伍效果，本机职业技能续步未完成。"+ex.GetBaseException().Message);}
            finally{turn.Closed=true;}
        }
        private Result<Unit> CheckMark(NetworkActionContext<HandMark> request)
        {
            var p=request.Payload;
            if(p==null||p.Career==null||!declarations.TryGetValue(p.Career,out var d)||p.Skill!=d.Spec.PartyHandSkill||d.Spec.PartyHandTags.Count==0||p.Declaration!=DeclarationKey(d))
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"This native skill has no declared party-hand effect.");
            if(NativeCareer(request.Player.Id)!=p.Career||FightManager.Instance?.fightType!=FightType.Player||!CanAct(request.Player.Id))
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"The authenticated player does not hold this active native career and turn.");
            if(!permits.TryGetValue((request.Scope,request.Player.Id,p.Career),out var permit)||p.Permit!=permit||request.IntentId!="hands-"+permit)
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"The current owner and skill permit do not match this request.");
            if(cooldowns.TryGetValue((request.Scope,request.Player.Id,p.Career),out int ready)&&TurnNumber(request.Scope)<ready)
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"This party skill is cooling down.");
            return Result<Unit>.Success(Unit.Value);
        }
        private static bool CanAct(string player)
        {
            var units=FightManager.Instance.statuses;
            var ids=TempDataManager.Instance?.RoleStatusMap;
            var candidates=units.Values.Where(u=>u!=null&&(u.fatherObject is FightPlayer||u.fatherObject is OtherPlayer)&&
                (u.InstanceId==player||ids!=null&&ids.TryGetValue(player,out var members)&&members.Contains(u.InstanceId))).Distinct().ToArray();
            return candidates.Length==1&&candidates[0].CurHp>0&&candidates[0].state!=IStatusManager.State.Dead&&candidates[0].state!=IStatusManager.State.NoAction;
        }
        private int TurnNumber(ScopeRef scope)=>turns.TryGetValue(scope,out var t)?t:0;
        private void TickNetwork()
        {
            if(cards.Current is ScopeRef current)ObserveHand(current,true);
            foreach(var key in pendingSkills.Keys.ToArray())FinishSkill(key);
            var b=cards.Current;var status=FightPlayer.Instance?.Status;if(!b.HasValue||status==null||turnListeners.ContainsKey(b.Value))return;
            var scope=b.Value;var token=new object();turnListeners.Add(scope,token);
            EventCenter.Instance.AddEventListener("StartRound"+status.InstanceId,(Action)(()=>{turns[scope]=TurnNumber(scope)+1;network.ProjectionsChanged();}),token,EventDispose.OnFightEnd);
        }
        private void ApplyMark(ScopeRef scope,string id,Marked m)
        {
            if(!scopes.IsLive(scope)||seen.Contains((scope,id)))return;
            var room=network.CurrentMembership;
            if(!room.Connected||m.Member!=room.LocalMember||m.Room!=room.RoomId||m.Membership!=room.Generation)return;
            var local=ObserveHand(scope,false);
            if(m.Hand==null||local==null||!SameStamp(local.Stamp,m.Hand))
            {
                seen.Add((scope,id));
                ReportHand(scope,id,m,false,0,"原手牌修订未取得或已经改变，无法核实这次同步的原手牌。");return;
            }
            foreach(var pair in local.Items)ApplyPhysicalTags(scope,pair.Key,pair.Value,id,m);
            seen.Add((scope,id));
            ReportHand(scope,id,m,true,local.Items.Count,"");
        }
        private void MarkCreated(Active a,DataConfig data)
        {
            if(!(a.Battle??cards.Current).HasValue)return;
            var scope=(a.Battle??cards.Current)!.Value;
            generated[data]=(scope,new Marked{Provider=a.Rule.Provider,Tags=a.Rule.Spec.PartyHandTags.ToArray(),Once=a.Rule.Spec.OnceHandTags.ToArray()});
        }
        private static void GeneratedCardInHand(ModHookContext input)
        {
            var w=CareerScriptBridge.Current;
            if(w==null||input.Arguments.Length!=1||input.Arguments[0] is not DataConfig data)return;
            if(w.cards.Current is ScopeRef battle){w.ObserveHand(battle,false);foreach(var entry in w.active.Values)entry.RecordDeck?.Invalidate();}
            if(!w.generated.TryGetValue(data,out var pending))return;
            var item=FightUI.cardItemList?.LastOrDefault(c=>c!=null&&ReferenceEquals(c.dataConfig,data));
            if(item==null||w.cards.GetBattleCardId(item) is not string physical)return;
            w.ApplyPhysicalTags(pending.Scope,physical,item,"generated/"+physical,pending.Mark);w.generated.Remove(data);
        }
        private void ReleaseNetwork(ScopeRef scope)
        {
            foreach(var k in marks.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())marks.Remove(k);
            ReleaseHandEvidence(scope);ReleasePhysicalTags(scope);
            foreach(var c in generated.Where(c=>c.Value.Scope.Equals(scope)).Select(c=>c.Key).ToArray())generated.Remove(c);
            foreach(var k in cooldowns.Keys.Where(k=>k.Item1.Equals(scope)).ToArray())cooldowns.Remove(k);
            foreach(var k in permits.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())permits.Remove(k);
            foreach(var k in replicaPermits.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())replicaPermits.Remove(k);
            foreach(var k in pendingSkills.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())FinishSkill(k,true);
            seen.RemoveWhere(k=>k.Item1.Equals(scope));turns.Remove(scope);
            if(turnListeners.TryGetValue(scope,out var l)){EventCenter.Instance?.Clear(l);turnListeners.Remove(scope);}
        }
        private void CloseNetwork(){foreach(var s in turnListeners.Keys.Concat(pendingSkills.Keys.Select(k=>k.Scope)).Distinct().ToArray())ReleaseNetwork(s);CloseHandEvidence();ClosePhysicalTags();projection.Dispose();system.Close();}
    }
}
