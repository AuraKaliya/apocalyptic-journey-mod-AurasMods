using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.Content.Catalog;
using Aura.Core.Presentation;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class AdventureModeService
    {
        private OpeningPreparationPanel? openingPanel;
        internal Aura.Core.Api.Presentation.IChoiceApi? MenuChoices;
        internal Func<DataType,string,string> OpeningSource=(type,id)=>throw new InvalidOperationException("开局数据源未接入。");
        internal bool WantsOpening(ScopeRef scope)=>OpeningMode(scope)!=null;
        internal bool LocalPreparationPending(ScopeRef scope)=>scope.Equals(ActiveScope)&&FirstMap&&WantsOpening(scope)&&!PreparationReady(false,out _);
        private ScopeRef? pendingMap;
        internal bool ShowPreparation(ScopeRef scope)=>pendingMap.Equals(scope);
        internal string RoleSettlementRestriction(ScopeRef scope,bool recheck)=>RoleRestriction(scope,recheck,false);
        internal string VaultRestriction(ScopeRef scope,bool recheck)=>RoleRestriction(scope,recheck,true);
        private string RoleRestriction(ScopeRef scope,bool recheck,bool vault)
        {
            try
            {
                if(Leaving||!scopes.IsLive(scope)||IsRemote&&(!HasRemoteMode||!replicaAdventure.Equals(scope)))
                    return "请等待本局模式与玩家同步。";
                if(recheck)
                {
                    if(!scope.Equals(ActiveScope)||MapManager.Instance?.ModeMapManager==null||RoleTable.Instance==null||
                        !host.HasLocalPlayer||RoleTable.Instance.Id!=host.LocalPlayer.Id)return "请等待本局地图和本人角色就绪。";
                    var plan=Plan(host,scope);
                    if(!plan.IsSuccess)return plan.Error.Message;
                    if(plan.Value.Expedition?.Choices!=null&&native?.GrantStateReady(scope,plan.Value.ModeId)!=true)
                        return "请等待本层奖励记录同步。";
                }
                if(native?.AwaitingRoleGrant(recheck)==true)return "请等待本层奖励与角色数据核对完成。";
                if(!(recheck?LocalPreparationPending(scope):ShowPreparation(scope)))return "";
                // A withdrawn original must remain returnable until the opening order takes ownership.
                if(vault&&RoleTable.Instance is {} role&&Inventory.NativeInventoryHost.HasWithdrawnOpeningCard(role)&&
                    OpeningMode(scope) is {} planWithDraft&&OriginalOrder(planWithDraft.ModeId,role.Id)==null&&draftTicket==null)return "";
                return "请先完成本人的开局整备和角色确认。";
            }
            catch(Exception error){return "暂时无法核对本局角色记录。"+error.GetBaseException().Message;}
        }
        internal void AttachOpeningPanel(Aura.Core.Api.Presentation.IViewApi view,Aura.Core.Api.Presentation.IChoiceApi choices,string dataRoot)
        {MenuChoices=choices;openingPanel=new OpeningPreparationPanel(this,BindOpening(host),view,choices,dataRoot);openingPanel.Attach();
            expeditionChoices=new ExpeditionChoicePanel(this,view,choices);expeditionChoices.Attach();}
        internal void OpenPreparationPanel(){if(ActiveScope.Kind==ScopeKind.Adventure)openingPanel?.Open(ActiveScope);}
        private const string OpeningCommand="PrepareOpening",ConfirmCommand="ObserveOpening";
        private IDisposable? openingProjection;
        private INetworkActionApi? openingActions;
        private OpeningOrder? openingReplica;
        private NetworkTicket? draftTicket,confirmationTicket;
        private string draftScope="",lastOpeningError="",lastOpeningMessage="";
        private long nextOpeningPoll,nextNativeCollect;
        private sealed class OpeningProof { public string Save="",Mode="",Signature="",Actual=""; }

        internal IOpeningPreparationApi BindOpening(SessionAccess access,ViewHost? views=null)=>new OpeningApi(this,access,views);
        internal bool OpeningWaiting=>draftTicket!=null&&draftScope==Save||host.IsAuthority&&host.HasLocalPlayer&&PendingAdmission(host.LocalPlayer.Id);
        internal IReadOnlyList<ExpeditionTheme>? OpeningThemes(ScopeRef scope)=>OpeningMode(scope)?.Expedition?.Themes;
        internal string? OpeningIdentity(ScopeRef scope)=>OpeningMode(scope)?.ModeId;
        private sealed class OpeningApi:IOpeningPreparationApi,IExpeditionPanelRegistry
        {
            private readonly AdventureModeService world;private readonly SessionAccess actor;
            private readonly ViewHost? views;
            internal OpeningApi(AdventureModeService world,SessionAccess actor,ViewHost? views){this.world=world;this.actor=actor;this.views=views;}
            public Result<Unit> RegisterExpeditionPanel(string localMode,IExpeditionPanel panel)
            {
                var allowed=actor.CheckContentControl();if(!allowed.IsSuccess)return allowed;
                if(!Id(localMode)||panel==null||views==null||world.expeditionChoices==null)
                    return No(CoreErrorCode.InvalidInput,"缺少循环地图界面或宿主。");
                return world.expeditionChoices.Register(actor,views.Bind(actor),NativeId(actor.Provider.Value,localMode),localMode,panel);
            }
            public Result<Unit> RegisterPanel(string localMode,IOpeningPanel panel)
            {
                var allowed=actor.CheckContentControl();if(!allowed.IsSuccess)return allowed;
                if(!Id(localMode)||panel==null||views==null||world.openingPanel==null)
                    return No(CoreErrorCode.InvalidInput,"缺少模式整备界面或宿主。");
                return world.openingPanel.Register(actor,views.Bind(actor),NativeId(actor.Provider.Value,localMode),localMode,panel);
            }
            public Result<OpeningForm> GetOpening(ScopeRef scope)
            {
                var allowed=actor.CheckRead(scope);
                if(!allowed.IsSuccess)return Result<OpeningForm>.Failure(allowed.Error);
                try{return world.Form(scope);}
                catch(Exception ex)
                {
                    Diag.For(world.Log,"mode.opening-pending")?.Write(("scope",scope.InstanceId),("reason",ex.GetBaseException()));
                    return Result<OpeningForm>.Failure(CoreErrorCode.NeedsReconciliation,OpeningNotice(ex.GetBaseException().Message));
                }
            }
            public Result<Unit> SubmitOpening(ScopeRef scope,string revision,OpeningSelection selection,string intent)
            {
                var control=actor.CheckControl();if(!control.IsSuccess)return control;
                if(world.OpeningWaiting)return No(CoreErrorCode.Conflict,"正在核对原整备，请等待房主确认。");
                var current=GetOpening(scope);if(!current.IsSuccess)return Result<Unit>.Failure(current.Error);
                if(selection==null||string.IsNullOrWhiteSpace(intent)||intent.Length>100||intent.Any(char.IsControl)||
                    selection.OriginAdds.Keys.Except(OpeningBaseline.Names,StringComparer.Ordinal).Any())return No(CoreErrorCode.InvalidInput,"整备参数或原意图无效。");
                var form=current.Value;
                if(form.State!=OpeningState.Editing&&form.Intent!=intent)return No(CoreErrorCode.Conflict,"该玩家已经提交整备。");
                if(form.State==OpeningState.Editing&&form.Revision!=revision)return No(CoreErrorCode.StaleRevision,"开局角色或模式规则有变，请重新查看。");
                var draft=OpeningDraft.From(form,selection,intent);draft.Revision=revision;
                try{return world.SubmitDraft(scope,draft);}
                catch(Exception ex)
                {
                    Diag.For(world.Log,"mode.opening-pending")?.Write(("scope",scope.InstanceId),("reason",ex.GetBaseException()));
                    return No(CoreErrorCode.NeedsReconciliation,OpeningNotice(ex.GetBaseException().Message));
                }
            }
        }
        private ModePlan? OpeningMode(ScopeRef scope)
        {
            if(scope.Kind!=ScopeKind.Adventure||Leaving||!scopes.IsLive(scope)||!scope.Equals(ActiveScope))return null;
            var result=Plan(host,scope);
            return result.IsSuccess&&result.Value.Spec.Preparation!=null?result.Value:null;
        }
        internal bool FirstMap=>MapManager.Instance?.ModeMapManager!=null&&MapManager.Instance.Level<=0&&native?.InitialExpeditionMap!=false;
        private static RoleTable? HostRole(string player)
        {
            var own=RoleTable.Instance;
            if(own!=null&&own.Id==player)return own;
            return GameServer.Instance?.RoleTables!=null&&GameServer.Instance.RoleTables.TryGetValue(player,out var remote)?remote:null;
        }
        private const string OpeningRight="Aura.Core.Opening.NewRole";
        private readonly HashSet<string> pendingOpeningRoles=new HashSet<string>(StringComparer.Ordinal);
        private string Entitlement(string mode,string member)=>OpeningOrder.Hash(new[]{Save,mode,member,"native-new-role"});
        internal void ObserveStartMembers(ModePlan mode,IDictionary<string,RoleTable>? existing)
        {
            if(!host.IsAuthority||mode.Spec.Preparation==null||string.IsNullOrEmpty(Save)||GameServer.Instance?.LobbyInfo?.AddedPlayers==null)return;
            var save=GameSaveManager.GetNowSave();if(save==null)return;bool changed=false;
            foreach(var member in GameServer.Instance.LobbyInfo.AddedPlayers)
            {
                if(existing?.TryGetValue(member.Id,out var previous)==true&&previous!=null||save.roleTable?.TryGetValue(member.Id,out var savedRole)==true&&savedRole!=null)continue;
                string key=Entitlement(mode.ModeId,member.Id);
                pendingOpeningRoles.Add(key);
                if(!save.GameVars.ContainsKey(OpeningRight+"."+key)){save.GameVars[OpeningRight+"."+key]="1";changed=true;}
            }
            if(changed&&(!Indexed(mode)||save.roleTable?.Count>0))NativeAdventureSave.Write(save);
        }
        internal void MarkNewOpening(RoleTable role,ModePlan mode)
        {
            if(!host.IsAuthority||mode.Spec.Preparation==null||string.IsNullOrEmpty(Save))return;
            string right=Entitlement(mode.ModeId,role.Id);
            if(pendingOpeningRoles.Contains(right))role.SpecialVarMap[OpeningRight]=right;
        }
        private bool NeedsOpening(ModePlan mode,RoleTable role)
        {
            string right=Entitlement(mode.ModeId,role.Id);
            if(IsRemote)return role.SpecialVarMap.TryGetValue(OpeningRight,out var receipt)&&receipt==right||replicaEntitled;
            return pendingOpeningRoles.Contains(right)||GameSaveManager.GetNowSave()?.GameVars.TryGetValue(OpeningRight+"."+right,out var v)==true&&v=="1";
        }
        private static string SaveField(string mode,string player)=>"Aura.Core.Opening."+OpeningOrder.Hash(new[]{mode,player});
        private OpeningOrder? OriginalOrder(string mode,string player)
        {
            if(IsRemote)return openingReplica?.Save==Save&&openingReplica.Mode==mode&&openingReplica.Player==player?openingReplica:null;
            var save=GameSaveManager.GetNowSave();if(save?.GameVars==null)return null;
            if(PendingAdmission(player))return null;
            NativeWriteReceipt.Check(save);
            return save.GameVars.TryGetValue(SaveField(mode,player),out string raw)?OpeningOrder.Decode(raw,Save,mode,player):null;
        }
        private static void CommitOpening(OpeningOrder row,RoleTable verified)
        {
            var save=GameSaveManager.GetNowSave()??throw new InvalidOperationException("当前原生存档不可用。");
            string key=SaveField(row.Mode,row.Player);
            bool hadRole=save.roleTable.TryGetValue(row.Player,out var originalRole);
            var server=GameServer.Instance;
            void PublishVerified()
            {
                if(server!=null&&ReferenceEquals(GameServer.Instance,server)&&ReferenceEquals(GameSaveManager.GetNowSave(),save)&&
                    save.roleTable.TryGetValue(row.Player,out var held)&&ReferenceEquals(held,verified))server.RoleTables[row.Player]=verified;
            }
            NativeWriteReceipt.Commit(save,()=>
            {
                GameSaveManager.UpdateRoles(verified);
                if(!save.roleTable.TryGetValue(row.Player,out var current)||!ReferenceEquals(current,verified)||
                    !OpeningNativeRole.HasSeal(current,row))throw new InvalidOperationException("原生角色尚未确认整备结果。");
            },()=>
            {
                if(!save.roleTable.TryGetValue(row.Player,out var held)||!ReferenceEquals(held,verified))return;
                if(hadRole)save.roleTable[row.Player]=originalRole;else save.roleTable.Remove(row.Player);
            },NativeAdventureSave.Write,SaveInfo.Load,PublishVerified,(key,OpeningOrder.Encode(row)));
            PublishVerified();
        }
        private Result<OpeningForm> Form(ScopeRef scope)
        {
            var plan=OpeningMode(scope);var role=RoleTable.Instance;
            if(plan==null||string.IsNullOrEmpty(Save)||!host.HasLocalPlayer||role==null||role.Id!=host.LocalPlayer.Id||!role.IsStarted)
                return Result<OpeningForm>.Failure(CoreErrorCode.SourceUnavailable,"当前冒险没有可用的角色整备。");
            var rules=plan.Spec.Preparation!;
            var order=OriginalOrder(plan.ModeId,role.Id);
            bool inherited=order==null&&(!FirstMap||!NeedsOpening(plan,role));
            var state=order==null?(inherited?OpeningState.Inherited:OpeningState.Editing):order.Committed?OpeningState.Committed:OpeningState.Authorized;
            var baseline=order?.Before??OpeningBaseline.Read(role);
            var game=GameConfigManager.Instance;
            var display=new OrdinaryStartCatalog.CandidateText(game,OpeningProvider);
            var pool=state==OpeningState.Editing?new OpeningPool(rules,display:display,themes:plan.Expedition?.Themes):null;
            OpeningCandidate Candidate(DataType type,string id)=>game.AllowedRow(type,id) is {} row?
                display.Describe(type,row):new OpeningCandidate(id,"已失效",0);
            var milestones=OpeningBaseline.Names.ToDictionary(n=>n,n=>(IReadOnlyList<OpeningCandidate>)Array.AsReadOnly(
                Enumerable.Range(0,4).Select(i=>Candidate(DataType.Bless,OpeningBaseline.Milestone(n,i))).ToArray()),StringComparer.Ordinal);
            var accepted=order==null?null:new OpeningSelection(order.Cards.Select(c=>c.Definition),
                OpeningBaseline.Additions(order.OriginAdds),order.Blessings.Select(c=>c.Definition));
            var revision=order?.OriginalRevision??baseline.Revision(Save,plan.ModeId,role.Id,plan.Revision.Value);
            string detail=lastOpeningError.Length>0?lastOpeningError:state==OpeningState.Authorized?"已受理，等待主机核对原生角色。":
                state==OpeningState.Committed?"角色与原操作已写入主机存档。":inherited?"沿用这份存档中已经开始的角色。":"";
            return Result<OpeningForm>.Success(new OpeningForm(plan.ModeId,Save,role.Id,revision,order?.Intent,detail,rules,state,
                rules.DeckSize>0,rules.OriginPoints>0,rules.BlessingsPerTier.Count>0,
                order?.OriginalPacks??pool?.Packs??Array.Empty<string>(),
                pool?.Cards??accepted?.Cards.Distinct().Select(id=>Candidate(DataType.Card,id)).ToArray()??Array.Empty<OpeningCandidate>(),
                pool?.Blessings??accepted?.Blessings.Distinct().Select(id=>Candidate(DataType.Bless,id)).ToArray()??Array.Empty<OpeningCandidate>(),
                baseline.Origins(),baseline.Career,baseline.Career.Length==0?"":Candidate(DataType.Career,baseline.Career).Name,
                baseline.Chosen,milestones,accepted));
        }
        private Result<Unit> ValidateOpening(ScopeRef scope,string member,OpeningDraft draft,out OpeningOrder? approved)
        {
            approved=null;
            var mode=OpeningMode(scope);var role=HostRole(member);
            if(draft==null||mode==null||mode.ModeId!=draft.Mode||Save!=draft.Save||string.IsNullOrEmpty(Save)||!host.IsAuthority||
                !Members().Contains(member)||role==null||role.Id!=member)return No(CoreErrorCode.ScopeClosed,"原存档、模式或在场玩家已改变。");
            if(string.IsNullOrWhiteSpace(draft.Intent)||draft.Intent.Length>100||draft.Intent.Any(char.IsControl)||draft.Cards==null||draft.Cards.Length>128||
                draft.Packs==null||draft.Packs.Length>256||draft.Packs.Any(s=>string.IsNullOrEmpty(s)||s.Length>200)||draft.Blessings==null||draft.Blessings.Length>128||draft.OriginAdds?.Length!=4)return No(CoreErrorCode.InvalidInput,"整备提交内容不完整。");
            if(PendingAdmission(member))return No(CoreErrorCode.NeedsReconciliation,"房主正在核对已提交的整备原单。");
            var prior=OriginalOrder(mode.ModeId,member);
            if(prior!=null)return prior.Intent==draft.Intent&&prior.Signature==OpeningOrder.Hash(draft)?Ok():No(CoreErrorCode.Conflict,"此角色的原整备已经受理。");
            if(!FirstMap||!NeedsOpening(mode,role))return No(CoreErrorCode.Conflict,"该角色已离开初始整备窗口。");
            if(!role.IsStarted)return No(CoreErrorCode.StaleRevision,"主机正读取角色，稍后可用原选择再次提交。");
            var rules=mode.Spec.Preparation!;var before=OpeningBaseline.Read(role);
            if(before.Revision(Save,draft.Mode,member,mode.Revision.Value)!=draft.Revision)
                return No(CoreErrorCode.StaleRevision,"主机记录的角色或启用规则已不同，请刷新后确认。");
            var valid=new OpeningPool(rules,member==host.LocalPlayer.Id?null:draft.Packs,themes:mode.Expedition?.Themes).Validate(draft,before,rules);
            if(!valid.IsSuccess)return valid;
            approved=OpeningOrder.Authorize(draft,member,before,rules,OpeningSource);return Ok();
        }
        private Result<Unit> SubmitDraft(ScopeRef scope,OpeningDraft draft)
        {
            if(RoleTable.Instance is {} current&&Inventory.NativeInventoryHost.HasWithdrawnOpeningCard(current))
                return No(CoreErrorCode.Conflict,"请先从地图保险箱归还本次暂取的卡，再提交整备。");
            if(host.IsAuthority)
            {
                var check=ValidateOpening(scope,host.LocalPlayer.Id,draft,out var row);
                if(!check.IsSuccess)return check;
                if(row!=null)AcceptOpening(row);
                return Ok();
            }
            var local=RoleTable.Instance;
            var mode=OpeningMode(scope);
            if(local==null||mode==null||openingActions==null)return No(CoreErrorCode.ScopeClosed,"本机角色或主机已离开。");
            if(OriginalOrder(mode.ModeId,local.Id)==null)
            {
                var validation=new OpeningPool(mode.Spec.Preparation!,themes:mode.Expedition?.Themes).Validate(draft,OpeningBaseline.Read(local),mode.Spec.Preparation!);
                if(!validation.IsSuccess)return validation;
            }
            var sent=openingActions.SubmitNetworkAction(new NetworkActionRequest<OpeningDraft>("Core/"+OpeningCommand,1,scope,
                "opening/"+OpeningOrder.Hash(draft)+"/"+Guid.NewGuid().ToString("N"),draft));
            if(!sent.IsSuccess)return Result<Unit>.Failure(sent.Error);
            nextOpeningQuery=OpeningAfter(3);
            draftScope=draft.Save;draftTicket=sent.Value;lastOpeningError="";return Ok();
        }
        private void AcceptOpening(OpeningOrder row)
        {
            var pending=new OpeningAdmission(row);
            openingAdmissions.Add(row.Player,pending);
            PersistAdmission(pending);
        }
    }
}
