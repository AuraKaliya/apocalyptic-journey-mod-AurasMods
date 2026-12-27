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
            new SystemFileField("bodies",FileValueKind.Object),new SystemFileField("runs",FileValueKind.Object),new SystemFileField("actions",FileValueKind.Object),
            new SystemFileField("rules",FileValueKind.Object),
            new SystemFileField("departures",FileValueKind.Object,false,"{}"),
            new SystemFileField("history",FileValueKind.Object,false,"{}")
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
                value["history"]!=null&&value["history"] is not JObject||value["departures"]!=null&&value["departures"] is not JObject)
                throw new InvalidDataException("本人使魔文件字段缺失。");
            return Result<Unit>.Success(Unit.Value);
        }
        catch(Exception e){return Result<Unit>.Failure(CoreErrorCode.InvalidInput,e.Message);}
    }
    internal static string Key(params object[] values)=>AtomicFileStore.Key(JsonConvert.SerializeObject(values));
    private static JObject Empty(string player,string profile,string plan)=>new(){["player"]=player,["profile"]=profile,["plan"]=plan,["history"]=new JObject(),["bodies"]=new JObject(),["runs"]=new JObject(),["actions"]=new JObject(),["rules"]=new JObject()};
    private Result<ISystemFileSession> Open(OwnerRef player,string profile,string plan,bool writing)
    {
        var id=new SystemFileId(Kind,Key(plan,profile),player);var opened=files.OpenSystemFile(id,!writing);
        return writing&&!opened.IsSuccess&&CompanionCollectionFile.Absent(opened.Error)?files.CreateSystemFile(id,Empty(player.Id,profile,plan).ToString(Formatting.None)):opened;
    }
    internal Result<T> Read<T>(OwnerRef player,string profile,string plan,Func<JObject,long,T> read)
    {
        var opened=Open(player,profile,plan,false);
        try
        {
            if(!opened.IsSuccess)
                return CompanionCollectionFile.Absent(opened.Error)?Result<T>.Success(read(Empty(player.Id,profile,plan),0)):Result<T>.Failure(opened.Error);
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
    private static bool Digest(string? value)=>value!=null&&value.Length==64&&value.All(Uri.IsHexDigit);
    private static string? ActionSignature(JObject doc,string intent)
    {
        const string prefix="departure/";
        const string adventure="adventure/";
        var value=doc["actions"]![intent];
        if(value==null)
        {
            if(intent.StartsWith(prefix,StringComparison.Ordinal)&&doc["departures"]?[intent.Substring(prefix.Length)]!=null)
                throw new InvalidDataException("本人出发时的原采样缺少操作凭据。");
            if(intent.StartsWith(adventure,StringComparison.Ordinal)&&doc["runs"]?[intent.Substring(adventure.Length)]!=null)
                throw new InvalidDataException("本人冒险使魔快照缺少操作凭据。");
            return null;
        }
        if(value.Type!=JTokenType.String||!Digest((string?)value))throw new InvalidDataException("本人使魔操作凭据损坏。");
        if(intent.StartsWith(prefix,StringComparison.Ordinal)&&
            (doc["departures"]?[intent.Substring(prefix.Length)] is not JObject sample||Key(sample)!=(string?)value))
            throw new InvalidDataException("本人出发时的采样与原凭据不符。");
        if(intent.StartsWith(adventure,StringComparison.Ordinal)&&
            (doc["runs"]?[intent.Substring(adventure.Length)] is not JObject run||!JToken.DeepEquals(run["signature"],value)||
             run["raw"]?.Type!=JTokenType.String||!TrainingCatalog.Name((string?)run["raw"])||
             run["partner"]?.Type!=JTokenType.String||!TrainingCatalog.Name((string?)run["partner"])||
             run["original"] is not JObject original||!JToken.DeepEquals(original["Partner"],run["partner"])))
            throw new InvalidDataException("本人冒险使魔快照与原凭据不符。");
        return (string)value!;
    }
    internal static IReadOnlyList<FamiliarLife> Lives(JObject doc,string key)
    {
        var value=doc["history"]?[key];
        if(value!=null&&value is not JArray)throw new InvalidDataException("该使魔的往轮记录损坏。");
        var cycles=(JArray?)value??new JArray();
        return Array.AsReadOnly(cycles.Select(x=>new FamiliarLife((int)x["cycle"]!,(int)x["level"]!,(int)x["aptitude"]!,
            x["blessings"]!.Select(b=>new FamiliarBlessingOption((string)b["Id"]!,(string)b["Name"]!,
                (string)b["Description"]!,(string)b["Icon"]!)))).OrderByDescending(x=>x.Cycle).ToArray());
    }
    internal static void Remember(JObject doc,FamiliarBody b,TrainingCatalog rules)
    {
        var history=(JObject)(doc["history"]??=new JObject());
        var cycles=(JArray)(history[b.Partner]??=new JArray());
        if(cycles.Any(x=>(int?)x["cycle"]==b.Rebirth+1))throw new InvalidDataException("该轮成长记录已经存在，请核对原档。");
        cycles.Add(new JObject{["cycle"]=checked(b.Rebirth+1),["level"]=b.Level,["aptitude"]=b.Aptitude,
            ["blessings"]=JArray.FromObject(b.View(rules).Blessings)});
    }
    internal static JObject? ReadRun(JObject doc,string operation)
        =>ActionSignature(doc,"adventure/"+operation)==null?null:(JObject)doc["runs"]![operation]!;
    internal Result<Unit> Write(OwnerRef player,string profile,string plan,string intent,string fingerprint,long? expected,Action<JObject> edit)
    {
        if(!Digest(fingerprint))return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"本人使魔操作摘要无效。");
        // The first empty file may open at revision one. An absent roster was displayed as revision zero.
        var before=Read(player,profile,plan,(doc,rev)=>(Original:ActionSignature(doc,intent),Revision:rev));
        if(!before.IsSuccess)return Result<Unit>.Failure(before.Error);
        if(before.Value.Original!=null)return Repeat(before.Value.Original,fingerprint);
        if(expected.HasValue&&expected!=before.Value.Revision)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"本人养成记录已经改变。");
        var opened=Open(player,profile,plan,true);if(!opened.IsSuccess)return Result<Unit>.Failure(opened.Error);
        try
        {
            var state=files.ReadSystemFile(opened.Value);if(!state.IsSuccess)return Result<Unit>.Failure(state.Error);
            var doc=Decode(state.Value,player,profile,plan);
            if(ActionSignature(doc,intent) is string prior)return Repeat(prior,fingerprint);
            if(before.Value.Revision!=0&&state.Value.Revision.Value!=before.Value.Revision||before.Value.Revision==0&&((JObject)doc["actions"]!).Count>0)
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"原文件在准备写入期间已变更。");
            edit(doc);doc["actions"]![intent]=fingerprint;
            ActionSignature(doc,intent);
            string key=Key(plan,profile,intent,state.Value.Revision.Value,fingerprint);
            // The store and intent keep the raw digest. The journal requires a JSON value, even for a scalar.
            var start=operations.BeginOperation(new OperationRequest(opened.Value.Scope,"familiar/"+key,player,"FamiliarTraining.Write",JsonConvert.SerializeObject(fingerprint)));
            if(!start.IsSuccess)return Result<Unit>.Failure(start.Error);
            if(start.Value.Transaction is IWriteTransaction tx)
            {
                var staged=files.SaveSystemFile(tx,opened.Value,state.Value.Revision,doc.ToString(Formatting.None));
                if(!staged.IsSuccess){operations.Cancel(tx,CancelReason.PrerequisiteLost);return Result<Unit>.Failure(staged.Error);}
                var committed=operations.Commit(tx);if(!committed.IsSuccess)return Result<Unit>.Failure(committed.Error);
            }
            var result=operations.GetOperationResult(start.Value.Operation);
            if(!result.IsSuccess||result.Value.Status!=OperationStatus.Committed)return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"等待本人原文件提交回执。");
            // A previous receipt can survive restoration of an older player file. Read a fresh handle from disk.
            var saved=Read(player,profile,plan,(current,rev)=>rev==state.Value.Revision.Value+1&&JToken.DeepEquals(current,JObject.Parse(doc.ToString(Formatting.None))));
            if(!saved.IsSuccess)return Result<Unit>.Failure(saved.Error);
            return saved.Value?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"本人使魔操作已提交，但原文件修订或正文未能对上。");
        }
        catch(Exception e){return Result<Unit>.Failure(CoreErrorCode.Conflict,e.GetBaseException().Message);}
        finally{files.CloseSystemFile(opened.Value,DirtyFilePolicy.Discard);}
    }
    internal static Result<Unit> Repeat(string actual,string expected)=>actual==expected?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.Conflict,"同一原意图已使用其他内容。");
    internal Result<JObject> SampleDeparture(OwnerRef player,string profile,string plan,string key,string kind,string source)=>
        Read(player,profile,plan,(doc,rev)=>ReadDeparture(doc,key,kind,source,player.Id,profile,plan)??
            new JObject{["source"]=kind,["identity"]=source,["player"]=player.Id,["profile"]=profile,["plan"]=plan,
                ["revision"]=rev,["bodies"]=doc["bodies"]!.DeepClone()});
    internal Result<Unit> SaveDeparture(OwnerRef player,string profile,string plan,string key,JObject snapshot)=>
        Write(player,profile,plan,"departure/"+key,Key(snapshot),null,doc=>
        {
            var all=(JObject)(doc["departures"]??(doc["departures"]=new JObject()));
            if(all[key]!=null&&!JToken.DeepEquals(all[key],snapshot))throw new InvalidDataException("本人出发时的原修订冲突。");
            all[key]=snapshot.DeepClone();
        });
    internal static JObject? ReadDeparture(JObject doc,string key,string kind,string source,string player,string profile,string plan)
    {
        var value=doc["departures"]?[key];
        var signed=ActionSignature(doc,"departure/"+key);
        if(value==null&&signed==null)return null; // Older rosters have no departure journal.
        if(value is not JObject original||!JToken.DeepEquals(original["source"],new JValue(kind))||
            !JToken.DeepEquals(original["identity"],new JValue(source))||!JToken.DeepEquals(original["player"],new JValue(player))||
            !JToken.DeepEquals(original["profile"],new JValue(profile))||!JToken.DeepEquals(original["plan"],new JValue(plan))||
            original["bodies"] is not JObject||original["revision"]?.Type!=JTokenType.Integer||(long)original["revision"]!<0)
            throw new InvalidDataException("本人出发时的原身份、修订或内容不符。");
        return original;
    }
    // Keep old edits, history and signed departure copies on the key that owns the record.
    // When both exist the host partner owns adventure progress. Never sum or delete bodies.
    internal static string StoredPartner(JObject doc,string partner,TrainingCatalog rules)
    {
        var key=rules.PartnerKey(partner);
        var bodies=doc["bodies"]!;
        if(bodies[key]!=null||!rules.SpeciesById.TryGetValue(key,out var species)||!species.NativeRow)return key;
        if(bodies[species.FullSpeciesId]!=null)return species.FullSpeciesId;
        if(bodies[species.SpeciesId]!=null)return species.SpeciesId;
        var locked="*"+species.SpeciesId;
        return bodies[locked]!=null?locked:key;
    }
    internal static IReadOnlyList<FamiliarLife> History(JObject doc,string partner,TrainingCatalog rules)
    {
        var key=StoredPartner(doc,partner,rules);
        var current=Lives(doc,key);
        if(current.Count!=0||doc["history"] is not JObject history)return current;
        // A single journal from before the first native departure may be the only surviving history.
        var old=history.Properties().Where(p=>p.Name!=key&&rules.PartnerKey(p.Name)==rules.PartnerKey(key)&&p.Value.HasValues).Take(2).ToArray();
        return old.Length==1?Lives(doc,old[0].Name):current;
    }
    internal static FamiliarBody Profile(JObject doc,string partner,TrainingCatalog rules)
    {
        var body=Body(doc,StoredPartner(doc,partner,rules),rules);
        // Before identity resolution the host could save the id as a name while the UI saved
        // the player's nickname on the other row. Only borrow an unambiguous custom name.
        if(body.Name==body.Partner&&rules.SpeciesById.TryGetValue(body.Partner,out var species)&&species.NativeRow)
        {
            var names=new[]{species.SpeciesId,"*"+species.SpeciesId}
                .Where(id=>(string?)doc["bodies"]![id]?["Partner"]==id)
                .Select(id=>(string?)doc["bodies"]![id]!["Name"])
                .Where(n=>TrainingCatalog.Name(n)&&n!.Length<=24&&n!=species.DisplayName&&rules.PartnerKey(n)!=body.Partner)
                .Distinct().ToArray();
            if(names.Length==1)body.Name=names[0]!;
        }
        return body;
    }
    // Victory receipts already carry the exact body key frozen on departure.
    internal static FamiliarBody Body(JObject doc,string partner,TrainingCatalog rules)
    {
        var value=doc["bodies"]![partner];if(value==null)return FamiliarBody.Fresh(partner,rules);
        var result=value.ToObject<FamiliarBody>()??throw new InvalidDataException("原使魔身份缺失。");
        if(result.Partner!=partner)throw new InvalidDataException("原使魔物种与个人文件不一致。");result.Validate(rules);return result;
    }
    internal static void Put(JObject doc,FamiliarBody body)=>doc["bodies"]![body.Partner]=JObject.FromObject(body);
}
