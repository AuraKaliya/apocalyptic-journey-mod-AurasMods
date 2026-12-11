using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class SkillStamp
        {
            public string Room="",Nonce="",Actor="",Career="",Skill="",Operation="",Signature="";
            public long Members;public int Cooldown;
        }
        private sealed class OutgoingFieldSkill
        {
            internal FieldRule Rule=null!;internal CareerFieldTrigger Trigger=null!;internal SkillStamp Stamp=null!;
            internal RoleTable Role=null!;internal string Key="";internal NetworkTicket? Ticket;internal int Attempt;internal double Retry;
        }
        private readonly Dictionary<(ScopeRef Scope,string Action),OutgoingFieldSkill> fieldOutbox=new Dictionary<(ScopeRef,string),OutgoingFieldSkill>();
        private static string StampKey(SkillStamp s)=>"Aura.Career.FieldEvidence/"+AtomicFileStore.Key(s.Operation);
        private static string StampDigest(SkillStamp s)=>AtomicFileStore.Key(JsonConvert.SerializeObject(new{s.Room,s.Members,s.Nonce,s.Actor,s.Career,s.Skill,s.Operation,s.Signature,s.Cooldown}));
        private void ConfigureFieldSkills()
        {
            var registered=commands.RegisterNetworkAction<SkillStamp>(new NetworkActionSpec("ConfirmedCareerField",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
                "Field.OriginalNativeSkill.v1","Field.ApplyRegisteredSkill.v1","Field.Application.v1"),CheckFieldSkill,(stage,c)=>
            {
                var stamp=c.Payload;var key=FieldKey(c.Player.Id,stamp.Operation,1);
                if(appliedFields.ContainsKey((c.Scope,key)))return NetworkCommandWire.TextReceipt(key);
                var found=FindTrigger(stamp.Skill,true);if(!found.HasValue)return Result<string>.Failure(CoreErrorCode.SourceUnavailable,"Original field declaration is unavailable.");
                var frozen=found.Value;
                var change=transactions.StageMemory(system,stage,"career/field/"+key,()=>CheckFieldSkill(c),
                    ()=>ApplyField(c.Scope,c.Player.Id,stamp.Operation,1,frozen.Rule,frozen.Trigger,false),()=>{network.ProjectionsChanged();PumpWorldEffects();});
                return change.IsSuccess?NetworkCommandWire.TextReceipt(key):Result<string>.Failure(change.Error);
            });
            if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
        }
        private Result<Unit> CheckFieldSkill(NetworkActionContext<SkillStamp> ctx)
        {
            var p=ctx.Payload;var room=network.CurrentMembership;
            if(p==null||!room.Connected||!room.IsHost||ctx.Scope.Kind!=ScopeKind.Battle||!scopes.IsLive(ctx.Scope)||p.Room!=room.RoomId||
                p.Members!=room.Generation||p.Actor!=ctx.Player.Id||!room.Members.Contains(p.Actor)||p.Nonce!=FieldSlot(ctx.Scope).Nonce||
                p.Operation==null||!p.Operation.StartsWith("career-skill/",StringComparison.Ordinal)||!Guid.TryParseExact(p.Operation.Substring("career-skill/".Length),"N",out _)||
                !ctx.IntentId.StartsWith(p.Operation+"/",StringComparison.Ordinal))return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Skill evidence belongs to another room, player or battle.");
            string key=FieldKey(p.Actor,p.Operation,1);
            if(appliedFields.TryGetValue((ctx.Scope,key),out var already))return already.Signature==p.Signature&&already.Application.Definition==p.Skill?
                Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.Conflict,"The original skill already has a different field result.");
            var found=FindTrigger(p.Skill,true);
            if(!found.HasValue||found.Value.Rule.Signature!=p.Signature||found.Value.Rule.Spec.Career!=p.Career||NativeCareer(p.Actor)!=p.Career||
                !CanAct(p.Actor))return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"The authenticated native combatant cannot use this declared field skill.");
            RoleTable? role=null;if(p.Actor==scopes.LocalPlayer.Id)role=RoleTable.Instance;
            else if(GameServer.Instance?.RoleTables!=null)GameServer.Instance.RoleTables.TryGetValue(p.Actor,out role);
            if(role?.Career==null||role.Id!=p.Actor||!role.Career.Vars.TryGetValue(StampKey(p),out string original)||original!=StampDigest(p))
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The host has not received the original player's native skill evidence.");
            return Result<Unit>.Success(Unit.Value);
        }
        private void OnFieldSkill(ScopeRef scope,string actor,string skill,string operation)
        {
            var chosen=FindTrigger(skill,true);if(!chosen.HasValue||actor!=scopes.LocalPlayer.Id||RoleTable.Instance?.Id!=actor)return;
            var found=chosen.Value;RememberBenefitOwner(scope,operation);CaptureFieldOwner(scope,operation,skill,found.Rule);
            if(IsFieldAuthority){ApplyField(scope,actor,operation,1,found.Rule,found.Trigger);PumpWorldEffects();return;}
            var room=network.CurrentMembership;var role=RoleTable.Instance;
            fieldOutbox[(scope,operation)]=new OutgoingFieldSkill{Role=role,Rule=found.Rule,Trigger=found.Trigger,Stamp=new SkillStamp{Room=room.RoomId,Members=room.Generation,
                Actor=actor,Career=found.Rule.Spec.Career,Skill=skill,Signature=found.Rule.Signature,Operation=operation,Cooldown=role.SkillTime.TryGetValue(skill,out int cd)?cd:0}};
        }
        private void PumpFieldSkills()
        {
            var room=network.CurrentMembership;
            foreach(var item in fieldOutbox.ToArray())
            {
                var p=item.Value;var s=p.Stamp;
                if(room.RoomId!=s.Room||room.Generation!=s.Members||!scopes.IsLive(item.Key.Scope)||!ReferenceEquals(p.Role,RoleTable.Instance)||s.Actor!=scopes.LocalPlayer.Id)
                {EndStamp(item.Key,p,"original room, member or combatant ended");continue;}
                if(UnityEngine.Time.realtimeSinceStartup<p.Retry)continue;
                p.Retry=UnityEngine.Time.realtimeSinceStartup+.75;
                if(p.Ticket!=null)
                {
                    var previous=commands.GetNetworkResult(p.Ticket);
                    if(!previous.IsSuccess||previous.Value.Status==OperationStatus.Accepted)continue;
                    if(previous.Value.Status==OperationStatus.Committed){EndStamp(item.Key,p,"committed");continue;}
                    if(previous.Value.Error?.Code!=CoreErrorCode.SourceUnavailable){EndStamp(item.Key,p,previous.Value.Error?.Message??previous.Value.Status.ToString());continue;}
                    p.Ticket=null;p.Attempt++;
                }
                if(!fieldSlots.TryGetValue(item.Key.Scope,out var slot)||slot.Membership!=s.Members||slot.Room!=s.Room||PlayerManager.Instance==null)continue;
                if(s.Nonce.Length>0&&s.Nonce!=slot.Nonce){EndStamp(item.Key,p,"original battlefield nonce expired");continue;}
                s.Nonce=slot.Nonce;p.Key=StampKey(s);p.Role.Career.Vars[p.Key]=StampDigest(s);
                PlayerManager.Instance.CmdSyncRoleTable(p.Role);
                var sent=commands.SubmitNetworkAction(new NetworkActionRequest<SkillStamp>(system.Provider.Value+"/ConfirmedCareerField",1,item.Key.Scope,s.Operation+"/"+p.Attempt,s));
                if(sent.IsSuccess)p.Ticket=sent.Value;
                else if(sent.Error.Code!=CoreErrorCode.SourceUnavailable)EndStamp(item.Key,p,sent.Error.Message);
            }
        }
        private void EndStamp((ScopeRef Scope,string Action) key,OutgoingFieldSkill row,string result)
        {
            fieldOutbox.Remove(key);
            if(row.Key.Length>0&&row.Role?.Career?.Vars.TryGetValue(row.Key,out var old)==true&&old==StampDigest(row.Stamp))
                row.Role.Career.Vars.Remove(row.Key);
            Diag.For(log, "career.field-skill")?.Write(("original", key.Action), ("result", result));
        }
        private void ReleaseFieldSkills(ScopeRef scope)
        {foreach(var row in fieldOutbox.Where(k=>k.Key.Scope.Equals(scope)).ToArray())EndStamp(row.Key,row.Value,"original scope closed");}
    }
}
