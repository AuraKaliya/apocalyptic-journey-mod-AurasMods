using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Companions.Collection;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed class FamiliarTrainingStore
{
    private const string Kind="FamiliarTraining";
    private readonly ISystemFileApi files;
    private readonly IOperationApi operations;
    internal FamiliarTrainingStore(ISystemFileApi files,IOperationApi operations)
    {
        this.files=files;this.operations=operations;
        var schema=files.RegisterSystemFile(new SystemFileSchema(Kind,1,new[]{
            new SystemFileField("player",FileValueKind.String),new SystemFileField("profile",FileValueKind.String),new SystemFileField("plan",FileValueKind.String),
            new SystemFileField("bodies",FileValueKind.Object),new SystemFileField("runs",FileValueKind.Object),new SystemFileField("actions",FileValueKind.Object)
            ,new SystemFileField("rules",FileValueKind.Object),new SystemFileField("legacy",FileValueKind.Object),
            new SystemFileField("departures",FileValueKind.Object,false,"{}")
        },validatorId:"FamiliarTraining.Roster.v1",validate:CheckSchema));
        if(!schema.IsSuccess)throw new InvalidDataException(schema.Error.Message);
    }
    private static Result<Unit> CheckSchema(string json)
    {
        try
        {
            var value=JObject.Parse(json,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
            if(!TrainingCatalog.Name((string?)value["player"])||!TrainingCatalog.Name((string?)value["profile"])||!TrainingCatalog.Name((string?)value["plan"])||
                value["bodies"] is not JObject||value["runs"] is not JObject||value["actions"] is not JObject||value["rules"] is not JObject||
                value["legacy"] is not JObject||value["departures"]!=null&&value["departures"] is not JObject)
                throw new InvalidDataException("本人使魔文件字段缺失。");
            return Result<Unit>.Success(Unit.Value);
        }
        catch(Exception e){return Result<Unit>.Failure(CoreErrorCode.InvalidInput,e.Message);}
    }
    internal static string Key(params object[] values)=>AtomicFileStore.Key(JsonConvert.SerializeObject(values));
    private static JObject Empty(string player,string profile,string plan)=>new(){["player"]=player,["profile"]=profile,["plan"]=plan,["bodies"]=new JObject(),["runs"]=new JObject(),["actions"]=new JObject(),["rules"]=new JObject(),["legacy"]=new JObject()};
    private Result<ISystemFileSession> Open(OwnerRef player,string profile,string plan,bool writing)
    {
        var id=new SystemFileId(Kind,Key(plan,profile),player);var opened=files.OpenSystemFile(id,!writing);
        return writing&&!opened.IsSuccess&&CaptureCollectionFile.Absent(opened.Error)?files.CreateSystemFile(id,Empty(player.Id,profile,plan).ToString(Formatting.None)):opened;
    }
    internal Result<T> Read<T>(OwnerRef player,string profile,string plan,Func<JObject,long,T> read)
    {
        var opened=Open(player,profile,plan,false);
        try
        {
            if(!opened.IsSuccess)
                return CaptureCollectionFile.Absent(opened.Error)?Result<T>.Success(read(Empty(player.Id,profile,plan),0)):Result<T>.Failure(opened.Error);
            var state=files.ReadSystemFile(opened.Value);if(!state.IsSuccess)return Result<T>.Failure(state.Error);
            return Result<T>.Success(read(Decode(state.Value,player,profile,plan),state.Value.Revision.Value));
        }
        catch(Exception e){return Result<T>.Failure(CoreErrorCode.NeedsReconciliation,e.GetBaseException().Message);}
        finally{if(opened.IsSuccess)files.CloseSystemFile(opened.Value,DirtyFilePolicy.Discard);}
    }
    private static JObject Decode(SystemFileSnapshot state,OwnerRef player,string profile,string plan)
    {
        var body=JObject.Parse(state.Json);
        if((string?)body["player"]!=player.Id||(string?)body["profile"]!=profile||(string?)body["plan"]!=plan)
            throw new InvalidDataException("该培养本体属于其他原账号或规则。");
        return body;
    }
    internal Result<Unit> Write(OwnerRef player,string profile,string plan,string intent,string fingerprint,long? expected,Action<JObject> edit)
    {
        // The first empty file may open at revision one. An absent roster was displayed as revision zero.
        var before=Read(player,profile,plan,(doc,rev)=>(Original:(string?)doc["actions"]?[intent],Revision:rev));
        if(!before.IsSuccess)return Result<Unit>.Failure(before.Error);
        if(before.Value.Original!=null)return Repeat(before.Value.Original,fingerprint);
        if(expected.HasValue&&expected!=before.Value.Revision)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"本人养成记录已经改变。");
        var opened=Open(player,profile,plan,true);if(!opened.IsSuccess)return Result<Unit>.Failure(opened.Error);
        try
        {
            var state=files.ReadSystemFile(opened.Value);if(!state.IsSuccess)return Result<Unit>.Failure(state.Error);
            var doc=Decode(state.Value,player,profile,plan);
            if((string?)doc["actions"]?[intent] is string prior)return Repeat(prior,fingerprint);
            if(before.Value.Revision!=0&&state.Value.Revision.Value!=before.Value.Revision||before.Value.Revision==0&&((JObject)doc["actions"]!).Count>0)
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"原文件在准备写入期间已变更。");
            edit(doc);doc["actions"]![intent]=fingerprint;
            string key=Key(plan,profile,intent,state.Value.Revision.Value,fingerprint);
            var start=operations.BeginOperation(new OperationRequest(opened.Value.Scope,"familiar/"+key,player,"FamiliarTraining.Write",fingerprint));
            if(!start.IsSuccess)return Result<Unit>.Failure(start.Error);
            if(start.Value.Transaction is IWriteTransaction tx)
            {
                var staged=files.SaveSystemFile(tx,opened.Value,state.Value.Revision,doc.ToString(Formatting.None));
                if(!staged.IsSuccess){operations.Cancel(tx,CancelReason.PrerequisiteLost);return Result<Unit>.Failure(staged.Error);}
                var committed=operations.Commit(tx);if(!committed.IsSuccess)return Result<Unit>.Failure(committed.Error);
            }
            var result=operations.GetOperationResult(start.Value.Operation);
            return result.IsSuccess&&result.Value.Status==OperationStatus.Committed?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"等待本人原文件提交回执。");
        }
        catch(Exception e){return Result<Unit>.Failure(CoreErrorCode.Conflict,e.GetBaseException().Message);}
        finally{files.CloseSystemFile(opened.Value,DirtyFilePolicy.Discard);}
    }
    internal static Result<Unit> Repeat(string actual,string expected)=>actual==expected?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.Conflict,"同一原意图已使用其他内容。");
    internal static FamiliarBody Body(JObject doc,string partner,TrainingCatalog rules)
    {
        var value=doc["bodies"]![partner];if(value==null)return FamiliarBody.Fresh(partner,rules);
        var result=value.ToObject<FamiliarBody>()??throw new InvalidDataException("原使魔身份缺失。");
        if(result.Partner!=partner)throw new InvalidDataException("原使魔物种与个人文件不一致。");result.Validate(rules);return result;
    }
    internal static void Put(JObject doc,FamiliarBody body)=>doc["bodies"]![body.Partner]=JObject.FromObject(body);
}
