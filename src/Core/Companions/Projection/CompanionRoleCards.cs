using System;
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
            public string Career="",Source="",Grant="",TemplateSource="",Issue="";
            public int Batch;
            public string? ClockCard;
            public int? Remaining;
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
            internal DateTime Deadline;
            internal bool Attempted,Delivered,Finished;
            internal DataConfig? Generated;
        }
        private sealed class RoleAdmission
        {
            internal string Owner="",Definition="",Room="",Issue="",ConsumedBy="";
            internal long Membership;
            internal RoleFace Face=null!;
            internal IStatusManager? OriginalBody;
        }
        private readonly Dictionary<(ScopeRef Scope,string Play),LocalRoleCard> localRoleInputs=new();
        private readonly Dictionary<(ScopeRef Scope,string Owner,string Grant),RoleAdmission> roleOffers=new();
        private const string RoleGrantKey="Aura.Companion.RoleGrant";
        private const string RoleSourceKey="Aura.Companion.RoleSource";

        private static bool IsRoleEffect(CompanionCardEffect effect)=>effect.Kind==CompanionCardEffectKind.GrantRoleCard||effect.Kind==CompanionCardEffectKind.ProjectRole;
        private static bool ValidRoleDeclaration(SessionAccess source,CompanionCardEffect spec)
        {
            bool Owned(string? s)=>Named(s)&&s!.StartsWith(source.Provider.Value+"_",StringComparison.Ordinal);
            return spec.Kind switch
            {
                CompanionCardEffectKind.GrantRoleCard=>Owned(spec.RoleCardTemplate)&&spec.RoleCardTemplate!=spec.CardDefinition&&spec.BasicRoleAction==null,
                CompanionCardEffectKind.ProjectRole=>Named(spec.PartnerDefinition)&&Owned(spec.BasicRoleAction)&&spec.BasicRoleAction!=spec.CardDefinition&&spec.RoleCardTemplate==null,
                _=>spec.RoleCardTemplate==null&&spec.BasicRoleAction==null
            };
        }
        private static readonly System.Reflection.FieldInfo NativeBatch=HarmonyLib.AccessTools.Field(typeof(FightManager),"lastConsumedActionIntentBatchRevision");
        private static int BatchOf(FightManager fight)=>(int)NativeBatch.GetValue(fight);
        private static string RoleProof(string declaration,RoleInput p)
        {
            string original=Hash(declaration,p.Career,p.Source,p.Grant,p.TemplateSource,p.Issue,Invariant(p.Batch));
            return p.ClockCard==null && p.Remaining==null ? original : Hash(original,p.ClockCard??"",p.Remaining.HasValue?Invariant(p.Remaining.Value):"absent");
        }
        private static string PhysicalIssue(string roomId,long membership,string owner,string grant,string physical)=>
            Hash("companion-role-issued-card",roomId,Invariant(membership),owner,grant,physical);
        private static string RowHash(IDictionary<string,string> data)=>Hash(JsonConvert.SerializeObject(data.OrderBy(r=>r.Key,StringComparer.Ordinal)
            .Select(r=>new[]{r.Key,r.Value}),Formatting.None));
        private static string InstalledCard(string id)
        {
            var manager=GameConfigManager.Instance;
            var row=manager?.GetOne(DataType.Card,id);
            if(row==null||manager==null||!manager.DataConfigCache.TryGetValue(id,out var cached)||cached.Type!=DataType.Card||cached.isCompiling||
                RowHash(cached.data)!=RowHash(row))throw new InvalidOperationException("原生衍生卡表与编译原件尚未就绪。");
            return RowHash(row);
        }
        private static RoleFace ReadRoleFace(RoleTable role)
        {
            if(role?.Career?.data==null||!role.Career.data.TryGetValue("Id",out string id))throw new InvalidOperationException("原玩家缺少真实职业。");
            var game=GameConfigManager.Instance;var schema=game.GetOne(DataType.Career,id);
            if(schema==null||!game.DataConfigCache.TryGetValue(id,out var cache)||cache.Type!=DataType.Career||cache.isCompiling||
                RowHash(schema)!=RowHash(role.Career.data)||RowHash(cache.data)!=RowHash(schema))throw new InvalidOperationException("原职业与本机生效的职业行不一致。");
            var profile=game.GetOne(DataType.RoleData,id);
            string First(params string?[] possible)=>possible.FirstOrDefault(s=>!string.IsNullOrWhiteSpace(s))??"";
            string Field(IDictionary<string,string>? row,string key)=>row!=null&&row.TryGetValue(key,out var value)?value:"";
            return new RoleFace{Career=id,Source=Hash(id,RowHash(schema),profile==null?"":RowHash(profile)),
                Name=First(Field(schema,"Name"),Field(profile,"Name"),id),
                Image=First(Field(schema,"CareerImage"),Field(schema,"Character"),Field(profile,"CharacterImage"),Field(schema,"Avatar"),Field(schema,"ChoiceIcon")),
                Model=First(Field(schema,"Animation"),Field(profile,"Animation"))};
        }
        private RoleTable? NativeRole(string player)
        {
            if(RoleTable.Instance?.Id==player&&authority?.LocalPlayer.Id==player)return RoleTable.Instance;
            return GameServer.Instance?.RoleTables?.TryGetValue(player,out var role)==true&&role.Id==player?role:null;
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
                string template=grants?declaration.RoleCardTemplate!:declaration.CardDefinition;
                var face=ReadRoleFace(role);
                string origin=play;
                var member=network.CurrentMembership;
                string originalIssue=grants?"battle-role-"+Guid.NewGuid().ToString("N"):physical;
                if(!grants)
                {
                    if(!original.Vars.TryGetValue(RoleGrantKey,out origin)||!original.Vars.TryGetValue(RoleSourceKey,out var source)||
                        !localRoleInputs.TryGetValue((scope,origin),out var previous)||previous.Generated==null||previous.Input.Source!=source||previous.Template!=template||
                        previous.PlannedPhysical!=physical||!nativeCards.IsIssuedOriginal(previous.Generated,physical,original)||
                        previous.Room!=member.RoomId||previous.Membership!=member.Generation||
                        !ReferenceEquals(previous.Owner,role)||!ReferenceEquals(previous.Body,body)||previous.Face.Career!=face.Career||previous.Face.Source!=face.Source)
                        throw new InvalidOperationException("这张衍生卡无法对应本人的职业、原战斗与已发放的原单。");
                    face=previous.Face;
                }
                var input=new RoleInput{Grant=origin,Career=face.Career,Source=face.Source,TemplateSource=InstalledCard(template),Batch=BatchOf(fight),
                    Issue=PhysicalIssue(member.RoomId,member.Generation,owner.Id,origin,originalIssue)};
                if(!grants && VerifiedClockCard(role) is {} clockCard)
                {
                    input.ClockCard=clockCard;
                    if(role.SkillTime?.TryGetValue(clockCard,out var remaining)==true)input.Remaining=Math.Max(0,remaining);
                }
                localRoleInputs[(scope,play)]=new LocalRoleCard{Input=input,Face=face,Fight=fight,Body=body,Owner=role,Template=template,
                    Room=member.RoomId,Membership=member.Generation,Deadline=DateTime.UtcNow.AddSeconds(30),PlannedPhysical=originalIssue};
                return RoleProof(effect.Signature,input);
            }
            catch(Exception e){RoleIssue(play,e.GetBaseException().Message);return null;}
        }
        private void RoleIssue(string play,string why)
        {Diag.For(log, "companion.role-card-unavailable")?.Write(("play", play), ("reason", why));Witch.UI.UIManager.Instance?.ShowTip(why);}
        private Result<Unit> CheckRoleInput(NetworkActionContext<EffectRequest> c,CompanionCardEffect spec,PublicCardPlay play)
        {
            var input=c.Payload.Role;bool grants=spec.Kind==CompanionCardEffectKind.GrantRoleCard;
            var role=NativeRole(c.Player.Id);
            if(!play.NativeAdventure||input==null||!Named(input.Career)||!Named(input.Grant)||!Digest(input.Source)||!Digest(input.TemplateSource)||!Digest(input.Issue)||
                FightManager.Instance==null||FightManager.Instance.IsFake||FightManager.Instance.fightType!=FightType.Player||FightUI.IsReset||
                RoleBody(c.Player.Id)==null||BatchOf(FightManager.Instance)!=input.Batch||!FightManager.Instance.TempRoleList.ContainsKey(c.Player.Id))
                return Fail<Unit>(CoreErrorCode.NotAuthorized,"投影需要正式冒险中已付款的原行动、实际成员与职业。");
            if(role==null)return Fail<Unit>(CoreErrorCode.SourceUnavailable,WaitingRoleTable);
            try
            {
                var face=ReadRoleFace(role);string template=grants?spec.RoleCardTemplate!:spec.CardDefinition;
                if(input.Source!=face.Source||input.Career!=face.Career||InstalledCard(template)!=input.TemplateSource)
                    throw new InvalidOperationException("受理时的职业或衍生卡原件已更换。");
                if(input.ClockCard!=(grants?null:VerifiedClockCard(role)) || input.Remaining<0 || input.ClockCard==null&&input.Remaining.HasValue)
                    return Fail<Unit>(CoreErrorCode.InvalidInput,"原付款凭据的技能计时键与本人当前生效的原职业不匹配。");
                if(grants)return input.Grant==play.PlayId?Ok():Fail<Unit>(CoreErrorCode.InvalidInput,"发牌原单不匹配。");
                if(!roleOffers.TryGetValue((c.Scope,c.Player.Id,input.Grant),out var offer)||offer.Definition!=template||offer.Face.Source!=input.Source||
                    offer.Issue!=input.Issue||offer.Room!=room||offer.Membership!=roomGeneration||!ReferenceEquals(offer.OriginalBody,RoleBody(c.Player.Id)))
                    throw new InvalidOperationException("原房间没有批准这一玩家和原职业的衍生卡。");
                if(offer.ConsumedBy.Length!=0)return Fail<Unit>(CoreErrorCode.Conflict,"这份衍生卡已交给原召唤单 "+offer.ConsumedBy+"。");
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
                roleOffers.Add((c.Scope,c.Player.Id,input.Grant),new RoleAdmission{Owner=c.Player.Id,OriginalBody=RoleBody(c.Player.Id),Face=ReadRoleFace(role),
                    Room=room,Membership=roomGeneration,Definition=spec.RoleCardTemplate!,Issue=input.Issue});
                Diag.For(log, "companion.role-card-admitted")?.Write(
                    ("player", c.Player.Id), ("play", c.Payload.Play), ("step", step),
                    ("career", input.Career));return;
            }
            var issued=roleOffers[(c.Scope,c.Player.Id,input.Grant)];
            issued.ConsumedBy=c.Payload.Play;
            SpawnRoleBody(c.Scope,operation,c.Player,role,issued.Face,input,spec,c.Payload.Play,step);
        }
        private void ReceiveRoleGrant(ScopeRef scope,PendingEffect p)
        {
            if(!localRoleInputs.TryGetValue((scope,p.Play),out var local)||local.Attempted||local.Input.Grant!=p.Play)return;
            local.Attempted=true;
            try
            {
                if(!scopes.IsLive(scope)||!ReferenceEquals(RoleTable.Instance,local.Owner)||!ReferenceEquals(local.Fight,FightManager.Instance)||
                    !ReferenceEquals(local.Body,FightPlayer.Instance?.Status)||local.Room!=room||local.Membership!=roomGeneration||BatchOf(local.Fight)!=local.Input.Batch||
                    local.Fight.fightType!=FightType.Player||FightUI.IsReset||
                    ReadRoleFace(local.Owner).Source!=local.Input.Source||InstalledCard(local.Template)!=local.Input.TemplateSource||
                    cards?.Source is not NativeCombatCards nc)throw new InvalidOperationException("衍生卡到达前原施放者或原件已变更。");
                var ui=Witch.UI.UIManager.Instance?.GetUI<FightUI>("FightUI")??throw new InvalidOperationException("原战斗的手牌窗口已关闭。");
                var card=new DataConfig(local.Template,DataType.Card);
                card.Vars[RoleGrantKey]=p.Play;card.Vars[RoleSourceKey]=local.Input.Source;
                local.Generated=card;
                var fields=new Dictionary<string,string>(card.data,StringComparer.Ordinal);
                if(local.Face.Image.Length!=0)fields["Icon"]=local.Face.Image;
                card.data=fields;
                string physical=local.PlannedPhysical;
                nc.RegisterIssuedOriginal(card,physical);
                ui.CreateCardItem(card);
                var actual=nc.Read(authority!.LocalPlayer).Find(physical);
                local.Delivered=actual!=null;
                Diag.For(log, "companion.role-card-delivered")?.Write(
                    ("player", p.Player), ("play", p.Play), ("physical", physical),
                    ("zone", (actual?.Zone.ToString()??"awaiting-entry")));
            }
            catch(Exception e){RoleIssue(p.Play,e.GetBaseException().Message);}
        }
        private void ClearRoleBattle(ScopeRef scope)
        {
            foreach(var key in roleCompletions.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())roleCompletions.Remove(key);
            foreach(var actor in actors.Values.Where(a=>a.Unit.Battle.Equals(scope)&&a.Model is Partner))observedRoleTurns.Remove((Partner)actor.Model!);
            foreach(var key in localRoleInputs.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())localRoleInputs.Remove(key);
            foreach(var key in roleOffers.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())roleOffers.Remove(key);
            foreach(var key in roleDecks.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())roleDecks.Remove(key);
        }
        private const string WaitingRoleTable="正在等待原召唤者的主机角色表。";
        private Result<Unit> CheckRoleSeat(ScopeRef scope,OwnerRef owner,string nativeId)
        {
            var fight=FightManager.Instance;var party=fight?.patternManager;
            if(fight==null||party==null||!fight.isServer||!fight.TempRoleList.ContainsKey(owner.Id)||RoleBody(owner.Id)==null||
                GameConfigManager.Instance.GetOne(DataType.FightParent,nativeId)==null)
                return Fail<Unit>(CoreErrorCode.SourceUnavailable,"缺少原生投影载体、玩家身体或房主席位。");
            var roleTypes=new HashSet<string>(actors.Values.Where(a=>a.Unit.Battle.Equals(scope)&&a.Data.RoleCareer.Length!=0).Select(a=>a.Data.Definition),StringComparer.Ordinal){nativeId};
            foreach(var r in cardRules.Values.Where(r=>r.Spec.Kind==CompanionCardEffectKind.ProjectRole))roleTypes.Add(r.Spec.PartnerDefinition!);
            int shown=0;
            foreach(var p in party.PatternList.Where(p=>p!=null&&p.Status!=null&&roleTypes.Contains(p.Id)))
            {
                if(!actors.TryGetValue((scope,p.InstanceId),out var actor)||!ReferenceEquals(actor.Model,p)||actor.Data.RoleCareer.Length==0||actor.Data.Uncertain)
                    return Fail<Unit>(CoreErrorCode.Conflict,"现存投影身体的主人或原生成结果尚待核实。");
                if(actor.Data.Retired)continue;
                if(actor.Data.Owner==owner.Id)return Fail<Unit>(CoreErrorCode.Conflict,"原玩家已有一个在场投影。");
                shown++;
            }
            return fight.TempRoleList.Count+shown<4?Ok():Fail<Unit>(CoreErrorCode.Conflict,"四个玩家和职业投影席位均已占用。");
        }
        internal bool AwaitRolePayments(FightManager fight,string player)
        {
            if(Battle is not ScopeRef scope||network?.CurrentMembership.Connected!=true||fight.fightType!=FightType.Player||fight.IsFake||
                RoleTable.Instance?.Id!=player||FightUI.IsReset||RoleBody(player)==null)return false;
            var now=DateTime.UtcNow;int batch=BatchOf(fight);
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
