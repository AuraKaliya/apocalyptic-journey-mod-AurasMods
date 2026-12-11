using System;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch.Core;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private static string FactKey(string operation)=>"Aura.Core.Record.Fact."+operation;
    private static void RecordIncomingRole(ModHookContext input)
    {
        var service=CareerScriptBridge.Current;
        if(service==null||!service.IsFieldAuthority||input.Arguments.Length!=1||input.Arguments[0] is not RoleTable received)return;
        var save=GameSaveManager.GetNowSave();
        if(save?.GameVars==null||received.SpecialVarMap==null||string.IsNullOrWhiteSpace(received.Id))return;
        try
        {
            foreach(string key in received.SpecialVarMap.Keys.Where(k=>k.StartsWith(SignalPrefix,StringComparison.Ordinal)).ToArray())
            {
                string transfer=received.SpecialVarMap[key];received.SpecialVarMap.Remove(key);
                try
                {
                    var proposal=JsonConvert.DeserializeObject<RecordChange>(transfer);
                    if(proposal==null||proposal.Phase!="Applied"||!proposal.Valid()||proposal.Actor!=received.Id||receivingRecordPlayer!=received.Id||
                        proposal.Adventure!=RecordAdventureId(save)||key!=SignalKey(proposal.Field)||
                        !service.RecordSourceAvailable(save,proposal))continue;
                    if(proposal.Fields!=(int)CareerStatusFields.None&&Held(received,FactKey(proposal.Operation))!=NativeRecordFact(proposal))continue;
                    if(HasHealth(proposal))
                    {
                        var real=HealthOf(received,proposal.Adventure,proposal.Operation);
                        if(!RealHealth(proposal,real)||service.observedHealth.TryGetValue(proposal.Operation,out var earlier)&&!Later(real!,earlier))continue;
                        service.observedHealth[proposal.Operation]=real!;
                    }
                    foreach(var old in service.originalRecordInputs.Where(e=>e.Key!=proposal.Operation&&e.Value.Actor==received.Id&&e.Value.Field==proposal.Field).Select(e=>e.Key).ToArray())
                        service.originalRecordInputs.Remove(old);
                    service.originalRecordInputs[proposal.Operation]=proposal;
                }
                catch(Exception invalid){Diag.For(service.log, "career.record-native-proposal-invalid")?.Write(("actor", received.Id), ("reason", invalid.GetBaseException()));}
            }
            // Native CollectRoleTables can deliver a pre-commit role after a later save. The host retains the
            // registered field and its matching seal from the authoritative adventure without changing unrelated fields.
            foreach(var pair in save.GameVars.Where(p=>p.Key.StartsWith(AnchorPrefix,StringComparison.Ordinal)))
            {
                var a=JsonConvert.DeserializeObject<RecordAnchor>(pair.Value);
                if(a==null||a.Actor!=received.Id||a.Adventure!=RecordAdventureId(save)||pair.Key!=HostAnchor(a.Actor,a.Field)||ContentHash(a.Value)!=a.After)continue;
                if(a.Health!=null&&receivingRecordPlayer!=received.Id)
                {
                    // A frame without the authentic owner may not advance the health witness.
                    Put(received,HealthKey(a.Health.Operation),null);
                }
                service.RetainReceivedHealth(received,a);
                Put(received,a.Field,a.Value);Put(received,AnchorKey(a.Field),a.Operation);
            }
        }
        catch(Exception error){Diag.For(service.log, "career.record-native-role-rejected")?.Write(("actor", received.Id), ("reason", error.GetBaseException()));}
    }
    private static string HostAnchor(string actor,string field)=>AnchorPrefix+RecordHash(new[]{actor,field});
    private Result<Unit> CheckRecordInput(NetworkActionContext<RecordRequest> ctx,bool write)=>CommitRecord(ctx.Player.Id,ctx.Scope,ctx.Payload,write);
    private Result<Unit> CommitRecord(string actor,ScopeRef scope,RecordRequest r,bool write)
    {
        Result<Unit> Fail(CoreErrorCode code,string reason)=>Result<Unit>.Failure(code,reason);
        try
        {
            var save=WalletNative.CurrentSave();var room=network.CurrentMembership;
            if(!IsFieldAuthority||!scopes.IsLive(scope)||scope.Kind!=ScopeKind.Adventure||save?.roleTable==null||r==null||actor!=r.Actor||
                room.Connected&&!room.Members.Contains(actor)||RecordAdventureId(save)!=r.Adventure||!ValidId(r.Field)||
                !WalletNative.Digest(r.Operation)||!WalletNative.Digest(r.Evidence))
                return Fail(CoreErrorCode.NotAuthorized,"原玩家、冒险或具名操作不可用。");
            string stable=HostAnchor(actor,r.Field),nativeMark=AnchorKey(r.Field),opMarker=OperationKey(r.Operation);
            var disk=WalletNative.ReadAdventure(save).Data;
            var vars=disk["GameVars"] as JObject;var roleFields=disk["roleTable"]?[actor]?["SpecialVarMap"] as JObject;
            if(vars==null||roleFields==null||(string?)disk["roleTable"]?[actor]?["Id"]!=actor)return Fail(CoreErrorCode.SourceUnavailable,"原存档缺少该玩家。");
            var head=vars[stable]?.Value<string>() is string text?JsonConvert.DeserializeObject<RecordAnchor>(text):null;
            if(head!=null&&(head.Actor!=actor||head.Field!=r.Field||head.Adventure!=r.Adventure||head.After!=ContentHash(head.Value)||
                (string?)roleFields[r.Field]!=head.Value||(string?)roleFields[nativeMark]!=head.Operation||
                head.Health!=null&&DiskHealth(disk["roleTable"]?[actor],head)==null))
                return Fail(CoreErrorCode.NeedsReconciliation,"原冒险中的业务记录及角色印章未能相互证实。");
            if(vars[opMarker]!=null)return head!=null&&(string?)vars[opMarker]==r.Evidence?Result<Unit>.Success(Unit.Value):
                Fail(CoreErrorCode.Conflict,"原操作印章与请求不同。");
            if(!originalRecordInputs.TryGetValue(r.Operation,out var delta)||!delta.Valid()||delta.Actor!=actor||delta.Field!=r.Field||
                delta.Adventure!=r.Adventure||delta.Evidence()!=r.Evidence)
                return Fail(CoreErrorCode.SourceUnavailable,"等待原角色实际提交这次面相变更。");
            if(!RecordSourceAvailable(save,delta))
                return Fail(CoreErrorCode.SourceUnavailable,"等待原字段的注册来源。");
            if((head?.Operation??"")!=delta.Parent||ContentHash((string?)roleFields[r.Field])!=delta.Before)
                return Fail(CoreErrorCode.NeedsReconciliation,"原档头部与本步骤的前置记录不同。");
            if(!write)return Result<Unit>.Success(Unit.Value);
            RoleTable? native=RoleTable.Instance?.Id==actor?RoleTable.Instance:
                GameServer.Instance?.RoleTables?.TryGetValue(actor,out var connected)==true?connected:null;
            if(native==null||native.Id!=actor||!save.roleTable.ContainsKey(actor))return Fail(CoreErrorCode.SourceUnavailable,"等待该参与者的原生角色。");
            if(delta.Fields!=(int)CareerStatusFields.None&&Held(native,FactKey(delta.Operation))!=NativeRecordFact(delta))
                return Fail(CoreErrorCode.SourceUnavailable,"原角色的战斗实值变更印章尚未抵达。");
            var anchor=new RecordAnchor{Actor=actor,Adventure=r.Adventure,Field=r.Field,Operation=r.Operation,Evidence=r.Evidence,After=delta.After,Value=delta.Value};
            if(HasHealth(delta))
            {
                var proof=HealthOf(native,r.Adventure,delta.Operation);
                if(!RealHealth(delta,proof)||actor!=system.LocalPlayer.Id&&(!observedHealth.TryGetValue(delta.Operation,out var authenticated)||!Later(proof!,authenticated)))
                    return Fail(CoreErrorCode.NeedsReconciliation,"原角色实际生命及上限与本人已执行的原步骤尚未互证。");
                anchor.Health=proof;
            }
            else if(head?.Health!=null)
            {
                var proof=HealthOf(native,r.Adventure,head.Health.Operation);
                if(proof==null||!Later(proof,head.Health))return Fail(CoreErrorCode.NeedsReconciliation,"原角色此前的生命变更尚未对账。");
                anchor.Health=proof;
            }
            string serialized=JsonConvert.SerializeObject(anchor,Formatting.None);
            string? oldField=Held(native,r.Field),oldSeal=Held(native,nativeMark);
            string? awardKey=MaximumCompletionKey(delta);
            save.GameVars.TryGetValue(stable,out string? oldAnchor);save.GameVars.TryGetValue(opMarker,out string? oldOp);
            var oldRole=save.roleTable[actor];
            try
            {
                Put(native,r.Field,delta.Value);Put(native,nativeMark,r.Operation);save.roleTable[actor]=native;
                save.GameVars[stable]=serialized;save.GameVars[opMarker]=r.Evidence;
                if(awardKey!=null)save.GameVars[awardKey]=delta.Operation;
                NativeAdventureSave.Write(save);
            }
            catch
            {
                Put(native,r.Field,oldField);Put(native,nativeMark,oldSeal);save.roleTable[actor]=oldRole;
                if(awardKey!=null)save.GameVars.Remove(awardKey);
                if(oldAnchor==null)save.GameVars.Remove(stable);else save.GameVars[stable]=oldAnchor;
                if(oldOp==null)save.GameVars.Remove(opMarker);else save.GameVars[opMarker]=oldOp;
                throw;
            }
            var written=WalletNative.ReadAdventure(save).Data;
            if(awardKey!=null&&(string?)written["GameVars"]?[awardKey]!=delta.Operation||(string?)written["GameVars"]?[stable]!=serialized||(string?)written["GameVars"]?[opMarker]!=r.Evidence||
                (string?)written["roleTable"]?[actor]?["SpecialVarMap"]?[nativeMark]!=r.Operation||
                (string?)written["roleTable"]?[actor]?["SpecialVarMap"]?[r.Field]!=delta.Value||
                anchor.Health!=null&&DiskHealth(written["roleTable"]?[actor],anchor)==null)
                return Fail(CoreErrorCode.NeedsReconciliation,"原存档落盘后的角色与冒险记录尚未一致。");
            originalRecordInputs.Remove(r.Operation);network.ProjectionsChanged();return Result<Unit>.Success(Unit.Value);
        }
        catch(Exception e){Diag.For(log, "career.record-verification-failed")?.Write(("actor", actor), ("reason", e.GetBaseException()));
            return Fail(CoreErrorCode.NeedsReconciliation,"房主尚未核实原存档。");}
    }
}
