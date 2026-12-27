using System;
using Aura.Core.Content.Catalog;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;
using Witch.UI.Window;

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        private sealed class RoleInput
        {
            public string Career="",Source="",Grant="",TemplateSource="",Issue="",Physical="";
            public string[] UnlockedForms=Array.Empty<string>();
            public int Batch;
            public string? ClockCard,FormOrigin;
            public int? Remaining;
            public RoleBattleSnapshot? State;
        }
        private sealed class RoleFace
        {
            internal string Career="",Source="",Image="",Model="",Name="";
        }
        private sealed class LocalRoleCard
        {
            internal RoleInput Input=null!;
            internal RoleFace Face=null!;
            internal RoleTable Owner=null!;
            internal FightManager Fight=null!;
            internal IStatusManager Body=null!;
            internal string Template="",Room="",PlannedPhysical="";
            internal long Membership;
            internal long Deadline;
            internal bool Attempted,Delivered,Finished;
            internal DataConfig? Generated;
        }
        private sealed class RoleAdmission
        {
            internal string Owner="",Definition="",Room="",Issue="";
            internal readonly Dictionary<string,string> Consumed=new(StringComparer.Ordinal);
            internal long Membership;
            internal RoleFace Face=null!;
            internal IStatusManager? OriginalBody;
        }
        private readonly Dictionary<(ScopeRef Scope,string Play),LocalRoleCard> localRoleInputs=new();
        // Payment owns the source. Only an actual successful UseScript determines a grant's career.
        private sealed class PaidGrant
        {
            internal RoleTable Owner=null!;
            internal FightManager Fight=null!;
            internal IStatusManager Body=null!;
            internal CompanionCardEffect Rule=null!;
            internal string Signature="",Room="",Physical="";
            internal long Membership;
            internal int Batch;
        }
        private readonly Dictionary<(ScopeRef Scope,string Play),PaidGrant> paidGrants=new();
        private readonly Dictionary<(ScopeRef Scope,string Owner,string Grant),RoleAdmission> roleOffers=new();
        private const string RoleGrantKey="Aura.Companion.RoleGrant";
        private const string RoleSourceKey="Aura.Companion.RoleSource";

        private static bool IsRoleEffect(CompanionCardEffect effect)=>effect.Kind==CompanionCardEffectKind.GrantRoleCard||effect.Kind==CompanionCardEffectKind.ProjectRole;
        private static bool ValidRoleDeclaration(SessionAccess source,CompanionCardEffect spec)
        {
            bool Owned(string? s)=>Named(s)&&s!.StartsWith(source.Provider.Value+"_",StringComparison.Ordinal);
            if(spec.RoleVariants!=null&&(spec.Kind!=CompanionCardEffectKind.GrantRoleCard||spec.RoleVariants.Count>256||
                spec.RoleVariants.Any(p=>!Named(p.Key)||!Owned(p.Value))))return false;
            return spec.Kind switch
            {
                CompanionCardEffectKind.GrantRoleCard=>Owned(spec.RoleCardTemplate)&&spec.RoleCardTemplate!=spec.CardDefinition&&spec.BasicRoleAction==null,
                CompanionCardEffectKind.ProjectRole=>Named(spec.PartnerDefinition)&&Owned(spec.BasicRoleAction)&&spec.BasicRoleAction!=spec.CardDefinition&&spec.RoleCardTemplate==null,
                _=>spec.RoleCardTemplate==null&&spec.BasicRoleAction==null
            };
        }
        private static readonly System.Reflection.FieldInfo NativeBatch=HarmonyLib.AccessTools.Field(typeof(FightManager),"lastConsumedActionIntentBatchRevision");
        internal static int BatchOf(FightManager fight)=>(int)NativeBatch.GetValue(fight);
        private static string RoleProof(string declaration,RoleInput p)
        {
            string original=Hash(declaration,p.Career,p.Source,p.Grant,p.TemplateSource,p.Issue,p.Physical,Invariant(p.Batch));
            if(p.FormOrigin!=null)original=Hash(original,"form",p.FormOrigin);
            if(p.UnlockedForms is {Length:>0})original=Hash(original,"forms",Hash(p.UnlockedForms));
            return p.ClockCard==null && p.Remaining==null ? original : Hash(original,p.ClockCard??"",p.Remaining.HasValue?Invariant(p.Remaining.Value):"absent");
        }
        private static string PhysicalIssue(string roomId,long membership,string owner,string grant,string physical)=>
            Hash("companion-role-issued-card",roomId,Invariant(membership),owner,grant,physical);
        private static string RowHash(IDictionary<string,string> data)=>Hash(JsonConvert.SerializeObject(data.OrderBy(r=>r.Key,StringComparer.Ordinal)
            .Select(r=>new[]{r.Key,r.Value}),Formatting.None));
        private static string InstalledCard(string id)
        {
            var manager=GameConfigManager.Instance;
            var row=manager?.AllowedRow(DataType.Card,id);
            if(row==null||manager==null||!manager.DataConfigCache.TryGetValue(id,out var cached)||cached.Type!=DataType.Card||cached.isCompiling||
                RowHash(cached.data)!=RowHash(row))throw new InvalidOperationException("原生衍生卡表与编译原件尚未就绪。");
            return RowHash(row);
        }
        private static string Variant(CompanionCardEffect effect,string career,string template)
            =>effect.RoleVariants!=null&&effect.RoleVariants.TryGetValue(career,out var selected)?selected:template;
        private static string RoleTemplateHash(CompanionCardEffect effect,string career,string template)
        {
            var variant=Variant(effect,career,template);
            return variant==template?InstalledCard(template):Hash(InstalledCard(template),InstalledCard(variant));
        }
        private static RoleFace ReadRoleFace(RoleTable role)=>ReadRoleFace(role.Career);
        private static RoleFace ReadRoleFace(DataConfig career)
        {
            if(career?.data==null||!career.data.TryGetValue("Id",out string id))throw new InvalidOperationException("原玩家缺少真实职业。");
            return ReadRoleFace(id,career.data);
        }
        private static RoleFace ReadRoleFace(string id,IDictionary<string,string>? current=null)
        {
            var game=GameConfigManager.Instance;var schema=game.AllowedRow(DataType.Career,id);
            if(schema==null||!game.DataConfigCache.TryGetValue(id,out var cache)||cache.Type!=DataType.Career||cache.isCompiling||
                current!=null&&RowHash(schema)!=RowHash(current)||RowHash(cache.data)!=RowHash(schema))throw new InvalidOperationException("原职业与本机生效的职业行不一致。");
            var profile=game.GetOne(DataType.RoleData,id);
            string First(params string?[] possible)=>possible.FirstOrDefault(s=>!string.IsNullOrWhiteSpace(s))??"";
            string Field(IDictionary<string,string>? row,string key)=>row!=null&&row.TryGetValue(key,out var value)?value:"";
            return new RoleFace{Career=id,Source=Hash(id,RowHash(schema),profile==null?"":RowHash(profile)),
                Name=First(Field(schema,"Name"),Field(profile,"Name"),id),
                Image=RoleArtwork.Card(schema,profile),
                Model=First(Field(schema,"Animation"),Field(profile,"Animation"))};
        }
        private RoleTable? NativeRole(string player)
        {
            if(RoleTable.Instance?.Id==player&&authority?.LocalPlayer.Id==player)return RoleTable.Instance;
            return GameServer.Instance?.RoleTables?.TryGetValue(player,out var role)==true&&role.Id==player?role:null;
        }
        // Called by the original UseChecker, before hand removal, Action, and payment.
        private string? ValidateRolePlay(ScopeRef scope,OwnerRef owner,string definition,string physical)
        {
            if(RequiresCaptureOwner?.Invoke(definition)==true&&
                (owner.Kind!=OwnerKind.Player||RoleTable.Instance?.Id!=owner.Id||authority?.LocalPlayer.Id!=owner.Id||
                 !Adventure(scope).HasValue||!ReferenceEquals(RoleBody(owner.Id),FightPlayer.Instance?.Status)))
                return "该牌需要由拥有本人收藏的冒险玩家使用。";
            if(!cardRules.TryGetValue(definition,out var entry)||entry.Spec.Kind!=CompanionCardEffectKind.ProjectRole)return null;
            var fight=FightManager.Instance;
            if(fight==null||!fight.TempRoleList.ContainsKey(owner.Id)||cards?.Source is not NativeCombatCards source||
                source.OriginalPhysicalCard(physical) is not {} original||!original.Vars.TryGetValue(RoleGrantKey,out var grant)||
                !localRoleInputs.TryGetValue((scope,grant),out var issued)||issued.Generated==null||issued.Template!=definition||
                !source.IsIssuedOrCopied(scope,issued.PlannedPhysical,issued.Generated,physical,original)||!ReferenceEquals(issued.Fight,fight)||issued.Input.Source!=original.Vars.GetValueOrDefault(RoleSourceKey,""))
                return "投影牌已不属于本场战斗。";
            int count=fight.TempRoleList.Count;
            foreach(var a in actors.Values)
            {
                if(!a.Unit.Battle.Equals(scope)||a.Data.RoleCareer.Length==0||a.Data.Retired||a.LocalRetired)continue;
                if(a.Data.Owner==owner.Id)return "本人已有在场投影。";
                count++;
            }
            if(count>=4||fight.roleQueue.Count>=4)return "玩家位已满。";
            if(localRoleInputs.Any(x=>x.Key.Scope.Equals(scope)&&x.Key.Play!=x.Value.Input.Grant&&
               !x.Value.Finished&&x.Value.Deadline>ProjectionNow&&ReferenceEquals(x.Value.Owner,issued.Owner)))
                return "前一次召唤尚未完成。";
            return null;
        }
        internal static string EffectKey(string play,int step,bool grant)=>grant?play+"/"+Invariant(step):play;
        private string? CaptureGrantStep(ScopeRef scope,OwnerRef owner,string play,int step)
        {
            if(!paidGrants.TryGetValue((scope,play),out var paid)||paid.Owner.Id!=owner.Id||!scopes.IsLive(scope)||
                !ReferenceEquals(paid.Owner,RoleTable.Instance)||!ReferenceEquals(paid.Body,FightPlayer.Instance?.Status)||
                !ReferenceEquals(paid.Fight,FightManager.Instance)||FightUI.IsReset||BatchOf(paid.Fight)!=paid.Batch||
                network?.CurrentMembership.Connected!=true||paid.Room!=network.CurrentMembership.RoomId||
                paid.Membership!=network.CurrentMembership.Generation||paid.Fight.fightType!=FightType.Player)return null;
            var key=EffectKey(play,step,true);
            if(localRoleInputs.TryGetValue((scope,key),out var known))return RoleProof(paid.Signature,known.Input);
            try
            {
                var face=ReadRoleFace(paid.Owner);
                var template=paid.Rule.RoleCardTemplate!;
                string physical="battle-role-"+Hash(paid.Physical,key,Guid.NewGuid().ToString("N")).Substring(0,32);
                var issue=PhysicalIssue(paid.Room,paid.Membership,owner.Id,key,physical);
                var input=new RoleInput{Grant=key,Career=face.Career,Source=face.Source,Batch=paid.Batch,
                    FormOrigin=Combat.Careers.CareerScriptBridge.Current?.SeatFormOrigin(scope,owner.Id,face.Career),
                    Issue=issue,Physical=issue,TemplateSource=RoleTemplateHash(paid.Rule,face.Career,template)};
                localRoleInputs.Add((scope,key),new LocalRoleCard{Input=input,Face=face,Fight=paid.Fight,Body=paid.Body,
                    Owner=paid.Owner,Room=paid.Room,Membership=paid.Membership,Template=template,
                    Deadline=ProjectionAfter(30000),PlannedPhysical=physical});
                return RoleProof(paid.Signature,input);
            }
            catch(Exception e){RoleIssue(play,"投影牌初始化失败，请检查角色与卡牌来源。",e);return null;}
        }
        private string? CaptureRoleInput(ScopeRef scope,OwnerRef owner,string play,string physical,EffectRegistration effect)
        {
            try
            {
                var role=RoleTable.Instance;var fight=FightManager.Instance;var body=FightPlayer.Instance?.Status;
                if(role?.Id!=owner.Id||fight==null||fight.IsFake||body==null||cards?.Source is not NativeCombatCards nativeCards||
                    network?.CurrentMembership.Connected!=true||network.CurrentMembership.LocalMember!=owner.Id)return null;
                var declaration=effect.Spec;bool grants=declaration.Kind==CompanionCardEffectKind.GrantRoleCard;
                var original=nativeCards.OriginalPhysicalCard(physical);
                if(original?.data.TryGetValue("Id",out var id)!=true||id!=declaration.CardDefinition)return null;
                var member=network.CurrentMembership;
                if(grants)
                {
                    paidGrants.Add((scope,play),new PaidGrant{Owner=role,Fight=fight,Body=body,Rule=declaration,Signature=effect.Signature,
                        Room=member.RoomId,Membership=member.Generation,Batch=BatchOf(fight),Physical=physical});
                    return effect.Signature;
                }
                var template=declaration.CardDefinition;
                if(!original.Vars.TryGetValue(RoleGrantKey,out var origin)||!original.Vars.TryGetValue(RoleSourceKey,out var source)||
                        !localRoleInputs.TryGetValue((scope,origin),out var previous)||previous.Generated==null||previous.Input.Source!=source||previous.Template!=template||
                        !nativeCards.IsIssuedOrCopied(scope,previous.PlannedPhysical,previous.Generated,physical,original)||
                        previous.Room!=member.RoomId||previous.Membership!=member.Generation||
                        !ReferenceEquals(previous.Owner,role)||!ReferenceEquals(previous.Body,body)||!ReferenceEquals(previous.Fight,fight))
                        throw new InvalidOperationException("这张衍生卡无法对应本人的职业、原战斗与已发放的原单。");
                var face=previous.Face;var originalIssue=previous.PlannedPhysical;
                var input=new RoleInput{Grant=origin,Career=face.Career,Source=face.Source,TemplateSource=RoleTemplateHash(declaration,face.Career,template),Batch=BatchOf(fight),
                    Physical=PhysicalIssue(member.RoomId,member.Generation,owner.Id,origin,physical),
                    Issue=PhysicalIssue(member.RoomId,member.Generation,owner.Id,origin,originalIssue)};
                input.UnlockedForms=Combat.Careers.CareerScriptBridge.Current?.UnlockedSeatForms()??Array.Empty<string>();
                if(VerifiedClockCard(face.Career) is {} clockCard)
                {
                    input.ClockCard=clockCard;
                    if(role.SkillTime?.TryGetValue(clockCard,out var remaining)==true)input.Remaining=Math.Max(0,remaining);
                }
                localRoleInputs[(scope,play)]=new LocalRoleCard{Input=input,Face=face,Fight=fight,Body=body,Owner=role,Template=template,
                    Room=member.RoomId,Membership=member.Generation,Deadline=ProjectionAfter(30000),PlannedPhysical=originalIssue};
                return RoleProof(effect.Signature,input);
            }
            catch(Exception e){RoleIssue(play,"无法确认投影牌的来源。",e);return null;}
        }
        private void RoleIssue(string play,string why,Exception? error=null)
        {Diag.For(log, "companion.role-card-unavailable")?.Write(("play", play), ("reason", error?.GetBaseException().Message??why));Witch.UI.UIManager.Instance?.ShowTip(why);}
        private Result<Unit> CheckRoleInput(NetworkActionContext<EffectRequest> c,CompanionCardEffect spec,PublicCardPlay play)
        {
            var input=c.Payload.Role;bool grants=spec.Kind==CompanionCardEffectKind.GrantRoleCard;
            var role=NativeRole(c.Player.Id);
            if(!play.NativeAdventure||input==null||!Named(input.Career)||!Named(input.Grant)||!Digest(input.Source)||!Digest(input.TemplateSource)||!Digest(input.Issue)||!Digest(input.Physical)||
                input.FormOrigin!=null&&(!grants||!Named(input.FormOrigin,64))||
                input.UnlockedForms is not {Length:<=256}||input.UnlockedForms.Any(x=>!Named(x))||
                input.UnlockedForms.Distinct(StringComparer.Ordinal).Count()!=input.UnlockedForms.Length||grants&&input.UnlockedForms.Length!=0||
                FightManager.Instance==null||FightManager.Instance.IsFake||FightManager.Instance.fightType!=FightType.Player||FightUI.IsReset||
                RoleBody(c.Player.Id)==null||BatchOf(FightManager.Instance)!=input.Batch||!FightManager.Instance.TempRoleList.ContainsKey(c.Player.Id))
                return Fail<Unit>(CoreErrorCode.NotAuthorized,"投影需要正式冒险中已付款的原行动、实际成员与职业。");
            if(role==null)return AwaitOriginalRole();
            try
            {
                string template=grants?spec.RoleCardTemplate!:spec.CardDefinition;
                if(RoleTemplateHash(spec,input.Career,template)!=input.TemplateSource)
                    throw new InvalidOperationException("受理时的职业或衍生卡原件已更换。");
                if(input.ClockCard!=(grants?null:VerifiedClockCard(input.Career)) || input.Remaining<0 || input.ClockCard==null&&input.Remaining.HasValue)
                    return Fail<Unit>(CoreErrorCode.InvalidInput,"原付款凭据的技能计时键与本人当前生效的原职业不匹配。");
                if(grants)
                {
                    if(input.Grant!=EffectKey(play.PlayId,c.Payload.Step,true)||input.Issue!=input.Physical||input.State!=null||
                        ReadRoleFace(input.Career).Source!=input.Source)
                        return Fail<Unit>(CoreErrorCode.InvalidInput,"发牌原单不匹配。");
                    // A host may already have left the borrowed form by the time it processes the request.
                    if(c.Player.Id==authority?.LocalPlayer.Id)
                    {
                        if(!localRoleInputs.TryGetValue((c.Scope,input.Grant),out var local)||!ReferenceEquals(local.Body,RoleBody(c.Player.Id)))
                            return Fail<Unit>(CoreErrorCode.SourceUnavailable,"发牌时的战斗角色已离场。");
                    }
                    else if(input.FormOrigin is {} origin?
                        Combat.Careers.CareerScriptBridge.Current?.HasSeatForm(c.Scope,c.Player.Id,input.Career,origin)!=true:
                        ReadRoleFace(role).Career!=input.Career)
                        return AwaitOriginalRole();
                    return Ok();
                }
                if(!roleOffers.TryGetValue((c.Scope,c.Player.Id,input.Grant),out var offer)||offer.Definition!=template||offer.Face.Source!=input.Source||offer.Face.Career!=input.Career||
                    offer.Issue!=input.Issue||offer.Room!=room||offer.Membership!=roomGeneration||!ReferenceEquals(offer.OriginalBody,RoleBody(c.Player.Id)))
                    throw new InvalidOperationException("原房间没有批准这一玩家和原职业的衍生卡。");
                if(!ValidBattle(input.State))return Fail<Unit>(CoreErrorCode.InvalidInput,"召唤快照的牌区、状态或数据来源不完整。");
                if(offer.Consumed.TryGetValue(input.Physical,out var prior))return Fail<Unit>(CoreErrorCode.Conflict,"该实牌已用于召唤 "+prior+"。");
                if(actors.Values.Any(a=>a.Unit.Battle.Equals(c.Scope)&&a.Data.Owner==c.Player.Id&&a.Data.RoleCareer.Length!=0&&!a.Data.Retired))
                    return Fail<Unit>(CoreErrorCode.Conflict,"本人原生战斗席上已有魔女投影。");
                return CheckRoleSeat(c.Scope,c.Player,spec.PartnerDefinition!);
            }
            catch(Exception e){return Fail<Unit>(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
        }
        private void ApplyRoleInput(NetworkActionContext<EffectRequest> c,CompanionCardEffect spec,string step,OperationId operation)
        {
            var input=c.Payload.Role!;var role=NativeRole(c.Player.Id)??throw new InvalidOperationException("原玩家的职业已离场。");
            if(spec.Kind==CompanionCardEffectKind.GrantRoleCard)
            {
                roleOffers.Add((c.Scope,c.Player.Id,input.Grant),new RoleAdmission{Owner=c.Player.Id,OriginalBody=RoleBody(c.Player.Id),
                    Face=ReadRoleFace(input.Career),
                    Room=room,Membership=roomGeneration,Definition=spec.RoleCardTemplate!,Issue=input.Issue});
                Diag.For(log, "companion.role-card-admitted")?.Write(
                    ("player", c.Player.Id), ("play", c.Payload.Play), ("step", step),
                    ("career", input.Career));return;
            }
            var issued=roleOffers[(c.Scope,c.Player.Id,input.Grant)];
            SpawnRoleBody(c.Scope,operation,c.Player,role,issued.Face,input,spec,c.Payload.Play,step);
            issued.Consumed.Add(input.Physical,c.Payload.Play);
        }
        private void ReceiveRoleGrant(ScopeRef scope,PendingEffect p)
        {
            var grant=EffectKey(p.Play,p.Step,true);
            if(!localRoleInputs.TryGetValue((scope,grant),out var local)||local.Attempted||local.Input.Grant!=grant)return;
            local.Attempted=true;
            try
            {
                var declaration=IssuedEffect(scope,p.Card,p.Signature)??throw new InvalidOperationException("模板定义已失效。");
                if(!scopes.IsLive(scope)||!ReferenceEquals(RoleTable.Instance,local.Owner)||!ReferenceEquals(local.Fight,FightManager.Instance)||
                    !ReferenceEquals(local.Body,FightPlayer.Instance?.Status)||local.Room!=room||local.Membership!=roomGeneration||BatchOf(local.Fight)!=local.Input.Batch||
                    local.Fight.fightType!=FightType.Player||FightUI.IsReset||
                    RoleTemplateHash(declaration,local.Input.Career,local.Template)!=local.Input.TemplateSource||
                    cards?.Source is not NativeCombatCards nc)throw new InvalidOperationException("衍生卡到达前原施放者或原件已变更。");
                var ui=Witch.UI.UIManager.Instance?.GetUI<FightUI>("FightUI")??throw new InvalidOperationException("原战斗的手牌窗口已关闭。");
                // Only a registered, compiled row may provide the instance program.
                string variant=Variant(declaration,local.Input.Career,local.Template);
                var card=new DataConfig(variant,DataType.Card);
                card.Vars["Aura.Companion.TemplateRow"]=variant;
                card.Vars["Id"]=local.Template;
                card.Vars[RoleGrantKey]=grant;card.Vars[RoleSourceKey]=local.Input.Source;
                card.Vars[SeatRoleKey]=local.Input.Career;
                var career=GameConfigManager.Instance.AllowedRow(DataType.Career,local.Input.Career)??throw new InvalidOperationException("投影职业已失效。");
                RoleCardFace.Apply(card,local.Template,career,local.Face.Name,local.Face.Image,declaration.RoleTitles);
                string physical=local.PlannedPhysical;
                nc.RegisterIssuedOriginal(card,physical);
                local.Generated=card;
                ui.CreateCardItem(card);
                var actual=nc.Read(authority!.LocalPlayer).Find(physical);
                local.Delivered=actual!=null&&actual.Definition==local.Template&&actual.Zone is CardZone.Hand or CardZone.QueuedHand or CardZone.DrawPile;
                if(!local.Delivered)throw new InvalidOperationException("无法确认投影牌去向。");
                Diag.For(log, "companion.role-card-delivered")?.Write(
                    ("player", p.Player), ("play", p.Play), ("step",p.Step), ("physical", physical),
                    ("zone", (actual?.Zone.ToString()??"awaiting-entry")));
            }
            catch(Exception e){RoleIssue(p.Play,"投影牌的发放结果未确认，请查看手牌和抽牌堆。",e);}
        }
        private void ClearRoleBattle(ScopeRef scope)
        {
            (native as NativeCompanions)?.ResetSeatWait();
            foreach(var key in paidGrants.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())paidGrants.Remove(key);
            foreach(var key in pendingStops.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())pendingStops.Remove(key);
            foreach(var key in replicaRetries.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())replicaRetries.Remove(key);
            foreach(var key in stoppedSeats.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())stoppedSeats.Remove(key);
            foreach(var key in roleCompletions.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())roleCompletions.Remove(key);
            foreach(var actor in actors.Values.Where(a=>a.Unit.Battle.Equals(scope)&&a.Model is Partner))observedRoleTurns.Remove((Partner)actor.Model!);
            foreach(var key in localRoleInputs.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())localRoleInputs.Remove(key);
            foreach(var key in roleOffers.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())roleOffers.Remove(key);
            foreach(var key in roleDecks.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())roleDecks.Remove(key);
        }
        // The fault travels through the existing structured field on the network receipt.
        internal const string SummonerTableField="projection.summoner.roleTable";
        private static Result<Unit> AwaitOriginalRole()=>Result<Unit>.Failure(new CoreError(
            CoreErrorCode.SourceUnavailable,"正在等待原召唤者的主机角色表。",SummonerTableField,null,null));
        internal static bool WaitingForRole(CoreError? error)=>
            error is {Code:CoreErrorCode.SourceUnavailable,FieldPath:SummonerTableField};
        private Result<Unit> CheckRoleSeat(ScopeRef scope,OwnerRef owner,string nativeId)
        {
            var fight=FightManager.Instance;var party=fight?.patternManager;
            if(fight==null||party==null||!fight.isServer||!fight.TempRoleList.ContainsKey(owner.Id)||RoleBody(owner.Id)==null||
                GameConfigManager.Instance.GetOne(DataType.FightParent,nativeId)==null)
                return Fail<Unit>(CoreErrorCode.SourceUnavailable,"缺少原生投影载体、玩家身体或房主席位。");
            int shown=actors.Values.Count(a=>a.Unit.Battle.Equals(scope)&&a.Data.RoleCareer.Length!=0&&!a.Data.Retired);
            return fight.TempRoleList.Count+shown<4&&fight.roleQueue.Count<4?Ok():Fail<Unit>(CoreErrorCode.Conflict,"四个玩家和职业投影席位均已占用。");
        }
        internal bool AwaitRolePayments(FightManager fight,string player)
        {
            if(Battle is not ScopeRef scope||network?.CurrentMembership.Connected!=true||fight.fightType!=FightType.Player||fight.IsFake||
                RoleTable.Instance?.Id!=player||FightUI.IsReset||RoleBody(player)==null)return false;
            // Drain decisions received since the last network tick before allowing CmdAnnounceDone.
            AdvanceEffects(scope,localOnly:true);
            long now=ProjectionNow;int batch=BatchOf(fight);
            if(localCarries.Any(k=>k.Key.Battle.Equals(scope)&&k.Value.Paying!=""&&k.Value.PaymentDeadline>now&&
                ActualCarryOwner(scope,k.Value)&&carryPayments.TryGetValue((scope,k.Value.Paying),out var original)&&original.Batch==batch))return true;
            foreach(var row in localRoleInputs.Where(x=>x.Key.Scope.Equals(scope)&&!x.Value.Finished).ToArray())
            {
                var value=row.Value;
                if(!ReferenceEquals(value.Fight,fight)||!ReferenceEquals(value.Body,FightPlayer.Instance?.Status)||value.Room!=room||value.Membership!=roomGeneration||value.Input.Batch!=batch||
                    value.Deadline<=now)
                {
                    value.Finished=true;
                    RoleIssue(row.Key.Play,"原轮投影受理已失效，保留原单以核对实际结果。");continue;
                }
                return true;
            }
            return false;
        }
    }
}
