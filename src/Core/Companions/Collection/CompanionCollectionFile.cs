using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions.Collection
{
    /// <summary>One local account's durable participant in cross-endpoint capture. A successful file receipt is re-read from a fresh handle.</summary>
    internal sealed partial class CompanionCollectionFile
    {
        private const string FileKind="CompanionCollection";
        private readonly OwnerRef player;
        private readonly ISystemFileApi files;
        private readonly IOperationApi operations;
        internal Func<string,string,string,JObject?>? BirthInventory;
        internal CompanionCollectionFile(OwnerRef player,ISystemFileApi files,IOperationApi operations)
        {this.player=player;this.files=files;this.operations=operations;}
        private static string Key(params string[] fields)=>AtomicFileStore.Key(new JArray(fields).ToString(Formatting.None));
        private SystemFileId File(string collection)=>new SystemFileId(FileKind,Key(collection),player);
        private static bool Named(string? value)=>!string.IsNullOrWhiteSpace(value)&&value!.Length<=300&&!value.Any(char.IsControl);
        private static Result<T> Fail<T>(CoreErrorCode code,string reason)=>Result<T>.Failure(code,reason);
        private static Result<Unit> Pass()=>Result<Unit>.Success(Unit.Value);
        internal const string CapacityField="capture.collection.capacity";
        internal static bool Absent(CoreError error)=>error.Code==CoreErrorCode.SourceUnavailable&&(error.FieldPath=="systemFile.missing"||error.FieldPath=="capture.missing");
        internal static Result<Unit> Register(ISystemFileApi fileApi)=>fileApi.RegisterSystemFile(new SystemFileSchema(FileKind,1,new[]{
            new SystemFileField("collection",FileValueKind.String),new SystemFileField("player",FileValueKind.String),new SystemFileField("attempts",FileValueKind.Object),
            new SystemFileField("individuals",FileValueKind.Object)},validatorId:"Companions.Collection.v1",validate:Validate));
        private static Result<Unit> Validate(string json)
        {
            try
            {
                var body=(JObject)OperationJournal.Parse(json);
                if(!Named((string?)body["collection"])||!Named((string?)body["player"])||!(body["attempts"] is JObject attempts)||!(body["individuals"] is JObject individuals))throw new InvalidDataException("Invalid collection owner or document.");
                foreach(var capture in attempts.Properties())
                {
                    if(!(capture.Value is JObject row)||!Named(capture.Name)||!Named((string?)row["target"])||!Named((string?)row["species"])||
                        (string?)row["id"]!=Key((string)body["player"]!,(string)body["collection"]!,capture.Name)||
                        !Enum.TryParse((string?)row["state"],out CaptureFileState state)||!Enum.IsDefined(typeof(CaptureFileState),state))throw new InvalidDataException("Invalid capture identity or state.");
                    if((state==CaptureFileState.Owned||state==CaptureFileState.AwaitingWorld)&&!(individuals[(string)row["id"]!] is JObject))throw new InvalidDataException("Recorded capture has no individual.");
                    if(state==CaptureFileState.Consumed&&(individuals[(string)row["id"]!]!=null||row["consumption"] is not JObject proof||
                        !CaptureLedger.DigestId((string?)proof["operation"]??"")||!CaptureLedger.DigestId((string?)proof["target"]??"")||
                        (string?)proof["target"]==(string?)row["id"]||proof["originalRevision"]?.Type!=JTokenType.Integer||(long)proof["originalRevision"]!<1||
                        body["development"]?["ascensions"]?[(string)proof["operation"]!] is not JObject receipt||(string?)receipt["target"]!=(string?)proof["target"]||
                        receipt["materials"] is not JArray materials||materials.Count(v=>v.Value<string>()==(string?)row["id"])!=1))
                        throw new InvalidDataException("归元材料与原捕获的消耗凭据不一致。");
                }
                foreach(var individual in individuals.Properties())
                {
                    if(!(individual.Value is JObject data)||!(data["training"] is JObject training)||training.Properties().Any(p=>!Named(p.Name)||p.Value.Type!=JTokenType.Integer||p.Value.Value<long>()<0||p.Value.Value<long>()>int.MaxValue)||
                        !(data["equipment"] is JObject gear)||gear.Properties().Any(p=>!Named(p.Name)||p.Value.Type!=JTokenType.String||!Named((string?)p.Value))||
                        data["revision"]?.Type!=JTokenType.Integer||(long)data["revision"]!<1||!Named((string?)data["capture"])||attempts[(string)data["capture"]!] is not JObject original||
                        (string?)original["id"]!=individual.Name||((string?)original["state"]!=nameof(CaptureFileState.Owned)&&(string?)original["state"]!=nameof(CaptureFileState.AwaitingWorld))||(string?)original["species"]!=(string?)data["species"]||
                        (data["settled"]!=null&&data["settled"]!.Type!=JTokenType.Boolean)||((bool?)data["settled"]??true)!=((string?)original["state"]==nameof(CaptureFileState.Owned)))
                        throw new InvalidDataException("Individual does not agree with its original capture.");
                }
                ValidateCarry(body,individuals);
                return Pass();
            }
            catch(Exception ex){return Fail<Unit>(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
        }
        internal Action<string,JObject,long,string?>? RestorePending;
        private JObject Empty(string collection)=>new JObject{["collection"]=collection,["player"]=player.Id,["attempts"]=new JObject(),["individuals"]=new JObject()};
        private Result<ISystemFileSession> Open(string collection,bool write,bool create)
        {
            if(player.Kind!=OwnerKind.Player||!Named(collection))return Fail<ISystemFileSession>(CoreErrorCode.InvalidInput,"A player-owned collection is required.");
            var existing=files.OpenSystemFile(File(collection),!write);
            return !existing.IsSuccess&&create&&Absent(existing.Error)?files.CreateSystemFile(File(collection),Empty(collection).ToString(Formatting.None)):existing;
        }
        private Result<(JObject Body,long Revision)> Decode(string collection,ISystemFileSession session)
        {
            var current=files.ReadSystemFile(session);if(!current.IsSuccess)return Result<(JObject,long)>.Failure(current.Error);
            var body=(JObject)OperationJournal.Parse(current.Value.Json);
            if((string?)body["collection"]!=collection||(string?)body["player"]!=player.Id)return Fail<(JObject,long)>(CoreErrorCode.NotAuthorized,"The original collection belongs to a different document or player.");
            return Result<(JObject,long)>.Success((body,current.Value.Revision.Value));
        }
        internal Result<CompanionCollectionSnapshot> Read(string collection,int capacity)
        {
            var opened=Open(collection,false,false);
            if(!opened.IsSuccess)return Absent(opened.Error)?Result<CompanionCollectionSnapshot>.Success(new CompanionCollectionSnapshot(collection,player,0,capacity,0,Array.Empty<CapturedIndividual>())):Result<CompanionCollectionSnapshot>.Failure(opened.Error);
            try
            {
                var doc=Decode(collection,opened.Value);if(!doc.IsSuccess)return Result<CompanionCollectionSnapshot>.Failure(doc.Error);
                var creatures=((JObject)doc.Value.Body["individuals"]!).Properties().Select(p=>Individual(p.Name,(JObject)p.Value));
                int reserved=((JObject)doc.Value.Body["attempts"]!).Properties().Count(p=>(string?)p.Value["state"]==nameof(CaptureFileState.Reserved));
                return Result<CompanionCollectionSnapshot>.Success(new CompanionCollectionSnapshot(collection,player,doc.Value.Revision,capacity,reserved,creatures));
            }
            finally{files.CloseSystemFile(opened.Value,DirtyFilePolicy.Discard);}
        }
        private static CapturedIndividual Individual(string id,JObject data)=>new CapturedIndividual(id,(string)data["species"]!,(string)data["capture"]!,
            (long)data["revision"]!,((JObject)data["training"]!).ToObject<Dictionary<string,int>>()!,((JObject)data["equipment"]!).ToObject<Dictionary<string,string>>()!,(bool?)data["settled"]??true,
            data["originalForm"] is JObject form?PublicForm(form):null,(int?)data["originalCarrySlot"]);
        internal Result<CaptureFileEvidence> Evidence(string collection,string capture)
        {
            var opened=Open(collection,false,false);if(!opened.IsSuccess)return Result<CaptureFileEvidence>.Failure(opened.Error);
            try
            {
                var doc=Decode(collection,opened.Value);if(!doc.IsSuccess)return Result<CaptureFileEvidence>.Failure(doc.Error);
                if(!Named(capture))return Fail<CaptureFileEvidence>(CoreErrorCode.InvalidInput,"A stable capture identity is required.");
                if(doc.Value.Body["attempts"]![capture] is not JObject row)return Result<CaptureFileEvidence>.Failure(new CoreError(CoreErrorCode.SourceUnavailable,"The original capture has no durable local evidence.","capture.missing",null,null));
                return Result<CaptureFileEvidence>.Success(new CaptureFileEvidence(capture,collection,(string)row["target"]!,(string)row["id"]!,player,
                    (CaptureFileState)Enum.Parse(typeof(CaptureFileState),(string)row["state"]!),doc.Value.Revision));
            }finally{files.CloseSystemFile(opened.Value,DirtyFilePolicy.Discard);}
        }
        internal Result<CaptureFileEvidence> Reserve(string collection,int capacity,string capture,string targetGeneration,string species,Revision expected)
            =>Change(collection,capacity,capture,targetGeneration,species,expected,CaptureFileState.Reserved);
        internal Result<CaptureFileEvidence> Confirm(string collection,string capture,string targetGeneration,string species)
            =>Change(collection,0,capture,targetGeneration,species,null,CaptureFileState.Owned);
        internal Result<CaptureFileEvidence> PrepareIndividual(string collection,string capture,string targetGeneration,string species)
            =>Change(collection,0,capture,targetGeneration,species,null,CaptureFileState.AwaitingWorld);
        internal Result<CaptureFileEvidence> Settle(string collection,string capture,string targetGeneration,string species)
            =>Change(collection,0,capture,targetGeneration,species,null,CaptureFileState.Owned,true);
        internal Result<CaptureFileEvidence> PrepareIndividual(CaptureOrder row)
            =>Change(row.Collection,0,row.Id,row.Target,row.Species,null,CaptureFileState.AwaitingWorld,order:row);
        internal Result<CaptureFileEvidence> Settle(CaptureOrder row)
            =>Change(row.Collection,0,row.Id,row.Target,row.Species,null,CaptureFileState.Owned,true,order:row);
        internal Result<CaptureFileEvidence> Suspend(string collection,string capture,string targetGeneration,string species)
            =>Change(collection,0,capture,targetGeneration,species,null,CaptureFileState.AwaitingWorld,true,true);
        internal Result<CaptureFileEvidence> Release(string collection,string capture,string targetGeneration,string species)
            =>Change(collection,0,capture,targetGeneration,species,null,CaptureFileState.Released);
        private Result<CaptureFileEvidence> Change(string collection,int capacity,string capture,string target,string species,Revision? expected,CaptureFileState next,bool requireIndividual=false,bool suspend=false,CaptureOrder? order=null)
        {
            if(!Named(capture)||!Named(target)||!Named(species)||capacity<0)return Fail<CaptureFileEvidence>(CoreErrorCode.InvalidInput,"A stable original capture, target generation and species are required.");
            var opened=Open(collection,true,next==CaptureFileState.Reserved);if(!opened.IsSuccess)return Result<CaptureFileEvidence>.Failure(opened.Error);
            try
            {
                var doc=Decode(collection,opened.Value);if(!doc.IsSuccess)return Result<CaptureFileEvidence>.Failure(doc.Error);
                var body=doc.Value.Body;RestorePending?.Invoke(collection,body,doc.Value.Revision,null);
                var attempts=(JObject)body["attempts"]!;var individuals=(JObject)body["individuals"]!;var row=attempts[capture] as JObject;
                string individual=Key(player.Id,collection,capture);bool already=false;
                if(row!=null)
                {
                    if((string?)row["target"]!=target||(string?)row["species"]!=species||(string?)row["id"]!=individual)return Fail<CaptureFileEvidence>(CoreErrorCode.Conflict,"The same capture ID names a different target or species.");
                    var prior=(CaptureFileState)Enum.Parse(typeof(CaptureFileState),(string)row["state"]!);already=prior==next||next==CaptureFileState.Reserved||!suspend&&prior==CaptureFileState.Owned&&next==CaptureFileState.AwaitingWorld;
                    if(prior==CaptureFileState.Consumed)return Result<CaptureFileEvidence>.Success(new CaptureFileEvidence(capture,collection,target,individual,player,prior,doc.Value.Revision));
                    if(requireIndividual&&prior!=CaptureFileState.AwaitingWorld&&prior!=CaptureFileState.Owned)return Fail<CaptureFileEvidence>(CoreErrorCode.NeedsReconciliation,"The original individual has no durable file proof.");
                    if(!already&&prior!=CaptureFileState.Reserved&&!(prior==CaptureFileState.AwaitingWorld&&next==CaptureFileState.Owned)&&!(suspend&&prior==CaptureFileState.Owned))return Fail<CaptureFileEvidence>(CoreErrorCode.Conflict,"The original capture was already finalized.");
                }
                else
                {
                    if(next!=CaptureFileState.Reserved)return Fail<CaptureFileEvidence>(CoreErrorCode.SourceUnavailable,"No durable reservation exists for this capture.");
                    if(expected?.Value!=doc.Value.Revision)return Fail<CaptureFileEvidence>(CoreErrorCode.StaleRevision,"The collection changed before preflight.");
                    if(individuals.Count+attempts.Properties().Count(p=>(string?)p.Value["state"]==nameof(CaptureFileState.Reserved))>=capacity)
                        return Result<CaptureFileEvidence>.Failure(new CoreError(CoreErrorCode.Conflict,
                            "收藏已满，尚未掷骰。",CapacityField,doc.Value.Revision,null));
                    row=new JObject{["target"]=target,["species"]=species,["id"]=individual};attempts.Add(capture,row);
                }
                if(!already)
                {
                    row!["state"]=next.ToString();
                    if(next==CaptureFileState.AwaitingWorld||next==CaptureFileState.Owned)
                    {
                        if(individuals[individual] is JObject existing){existing["settled"]=next==CaptureFileState.Owned;existing["revision"]=checked((long)existing["revision"]!+1);}
                        else individuals.Add(individual,new JObject{["capture"]=capture,["species"]=species,["settled"]=next==CaptureFileState.Owned,["revision"]=1,["training"]=new JObject(),["equipment"]=new JObject()});
                        var born=(JObject)individuals[individual]!;
                        if(order!=null)RecordOriginalForm(born,order);
                        if(order!=null&&next==CaptureFileState.Owned)
                            CompanionRosters.OfferRunSlot(body,born,individual,order.CarryCapacity,order.Save);
                        if(born["birth"]==null&&BirthInventory?.Invoke(collection,species,order?.Variant??species) is JObject basis)
                            born["birth"]=basis;
                    }
                    var saved=Write(opened.Value,doc.Value.Revision,body,capture+"/"+next+(requireIndividual?"/"+doc.Value.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture):""));
                    if(!saved.IsSuccess)return Result<CaptureFileEvidence>.Failure(saved.Error);
                }
            }
            catch(Exception e){return Fail<CaptureFileEvidence>(CoreErrorCode.NeedsReconciliation,e.GetBaseException().Message);}
            finally{files.CloseSystemFile(opened.Value,DirtyFilePolicy.Discard);}
            return Evidence(collection,capture);
        }
        private Result<Unit> Write(ISystemFileSession document,long revision,JObject body,string intent)
        {
            var start=operations.BeginOperation(new OperationRequest(document.Scope,"collection/"+Key(document.File.Document,intent),player,"Companions.Collection",new JArray(intent,revision).ToString(Formatting.None)));
            if(!start.IsSuccess)return Result<Unit>.Failure(start.Error);
            if(!start.Value.IsNew){var previous=operations.GetOperationResult(start.Value.Operation);return previous.IsSuccess&&previous.Value.Status==OperationStatus.Committed?Pass():Fail<Unit>(CoreErrorCode.NeedsReconciliation,"The original local file operation is unresolved.");}
            var tx=start.Value.Transaction!;var staged=files.SaveSystemFile(tx,document,new Revision(revision),body.ToString(Formatting.None));
            if(!staged.IsSuccess){operations.Cancel(tx,CancelReason.PrerequisiteLost);return Result<Unit>.Failure(staged.Error);}
            var done=operations.Commit(tx);if(!done.IsSuccess)return Result<Unit>.Failure(done.Error);
            return done.Value.Status==OperationStatus.Committed?Pass():Fail<Unit>(CoreErrorCode.NeedsReconciliation,done.Value.Reason);
        }
    }
}
