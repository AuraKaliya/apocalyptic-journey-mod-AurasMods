using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions.Collection
{
    internal sealed partial class CompanionCollectionService
    {
        internal Result<CaptureCollectionFile> DevelopmentFile(SessionAccess actor,string collection,bool write)
        {
            var allowed=write?actor.CheckControl():actor.CheckRead(actor.Runtime);
            if(!allowed.IsSuccess)return Result<CaptureCollectionFile>.Failure(allowed.Error);
            if(write&&!Declared(collection))return Result<CaptureCollectionFile>.Failure(CoreErrorCode.SourceUnavailable,"The collection provider is absent.");
            return Open(actor.LocalPlayer);
        }
    }

    internal sealed partial class CaptureCollectionFile
    {
        // All four sections live in the same atomic owner document as the original capture. v1 capture-only files have empty sections.
        internal sealed class Development
        {
            internal readonly JObject Individuals,Items,Receipts,Party;
            internal readonly long Revision;
            internal Development(JObject body,long revision)
            {
                Revision=revision;Individuals=(JObject)body["individuals"]!;
                var section=Object(body,"development");Items=Object(section,"items");Receipts=Object(section,"receipts");Party=Object(section,"party");
                var equipped=new HashSet<string>(StringComparer.Ordinal);
                foreach(var source in Items.Properties())
                {
                    if(source.Value is not JObject item||!Named(source.Name)||!Named((string?)item["rule"])||!Named((string?)item["origin"])||
                        item["level"]?.Type!=JTokenType.Integer||(long)item["level"]!<1||(long)item["level"]!>int.MaxValue||
                        item["revision"]?.Type!=JTokenType.Integer||(long)item["revision"]!<1)throw new InvalidDataException("Invalid equipment record: "+source.Name);
                }
                foreach(var row in Individuals.Properties())
                    foreach(var slot in ((JObject)row.Value["equipment"]!).Properties())
                        if(Items[(string)slot.Value!] is not JObject piece||(string?)piece["wearer"]!=row.Name||!equipped.Add((string)slot.Value!))
                            throw new InvalidDataException("Equipment ownership disagrees with its individual: "+row.Name+"/"+slot.Name);
                if(Items.Properties().Any(p=>p.Value["wearer"]?.Type==JTokenType.String&&!equipped.Contains(p.Name)))
                    throw new InvalidDataException("An equipment record names an absent wearer.");
            }
            private static JObject Object(JObject parent,string key)
            {
                if(parent[key]==null){var empty=new JObject();parent[key]=empty;return empty;}
                return parent[key] as JObject??throw new InvalidDataException("Invalid development section: "+key);
            }
            internal Result<JObject> Settled(string id,Revision? expected=null)
            {
                if(!Named(id)||Individuals[id] is not JObject row)return Fail<JObject>(CoreErrorCode.SourceUnavailable,"Unknown individual.");
                if(!((bool?)row["settled"]??true))return Fail<JObject>(CoreErrorCode.Conflict,"捕获双方仍在结算。");
                if(expected.HasValue&&(long)row["revision"]! !=expected.Value.Value)return Fail<JObject>(CoreErrorCode.StaleRevision,"The individual has changed.");
                return Result<JObject>.Success(row);
            }
            internal IReadOnlyList<CompanionEquipment> Equipment()=>Items.Properties().OrderBy(p=>p.Name,StringComparer.Ordinal).Select(p=>
                new CompanionEquipment(p.Name,(string)p.Value["rule"]!,(int)p.Value["level"]!,(long)p.Value["revision"]!,(string?)p.Value["wearer"],(string)p.Value["origin"]!)).ToArray();
        }

        internal Result<T> ReadDevelopment<T>(string collection,Func<Development,Result<T>> read)
        {
            var opened=Open(collection,false,false);
            if(!opened.IsSuccess)return Absent(opened.Error)?read(new Development(Empty(collection),0)):Result<T>.Failure(opened.Error);
            try
            {
                var doc=Decode(collection,opened.Value);if(!doc.IsSuccess)return Result<T>.Failure(doc.Error);
                return read(new Development(doc.Value.Body,doc.Value.Revision));
            }
            catch(Exception ex){return Fail<T>(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
            finally{files.CloseSystemFile(opened.Value,DirtyFilePolicy.Discard);}
        }

        internal static Result<CompanionDevelopmentReceipt> Original(Development doc,string provider,string intent,string? signature=null)
        {
            if(!Named(intent))return Fail<CompanionDevelopmentReceipt>(CoreErrorCode.InvalidInput,"A stable intent is required.");
            if(doc.Receipts[Key(provider,intent)] is not JObject r)return Fail<CompanionDevelopmentReceipt>(CoreErrorCode.SourceUnavailable,"No durable receipt exists for this intent.");
            if((string?)r["provider"]!=provider||(string?)r["intent"]!=intent||signature!=null&&signature!=(string?)r["signature"])
                return Fail<CompanionDevelopmentReceipt>(CoreErrorCode.Conflict,"This original intent was used for a different change.");
            return Result<CompanionDevelopmentReceipt>.Success(new CompanionDevelopmentReceipt(intent,provider,(string)r["action"]!,(string)r["item"]!,
                (long)r["before"]!,(long)r["after"]!,(long)r["revision"]!));
        }

        internal Result<CompanionDevelopmentReceipt> ChangeDevelopment(string collection,string provider,string intent,string action,JArray arguments,
            Func<Development,Result<(string Item,long Before,long After)>> apply)
        {
            if(!Named(intent)||!Named(provider))return Fail<CompanionDevelopmentReceipt>(CoreErrorCode.InvalidInput,"A durable change requires an explicit intent.");
            string signature=Key(action,arguments.ToString(Formatting.None)),key=Key(provider,intent);
            var opened=Open(collection,true,action=="grant"||action=="select");if(!opened.IsSuccess)return Result<CompanionDevelopmentReceipt>.Failure(opened.Error);
            try
            {
                var doc=Decode(collection,opened.Value);if(!doc.IsSuccess)return Result<CompanionDevelopmentReceipt>.Failure(doc.Error);
                var data=new Development(doc.Value.Body,doc.Value.Revision);
                if(data.Receipts[key]!=null)return Original(data,provider,intent,signature);
                var changed=apply(data);if(!changed.IsSuccess)return Result<CompanionDevelopmentReceipt>.Failure(changed.Error);
                var r=changed.Value;data.Receipts.Add(key,new JObject{["intent"]=intent,["provider"]=provider,["action"]=action,["item"]=r.Item,
                    ["before"]=r.Before,["after"]=r.After,["revision"]=checked(data.Revision+1),["signature"]=signature});
                var saved=Write(opened.Value,data.Revision,doc.Value.Body,"development/"+key+"/"+signature+"/"+data.Revision);
                if(!saved.IsSuccess)return Result<CompanionDevelopmentReceipt>.Failure(saved.Error);
            }
            catch(Exception ex){return Fail<CompanionDevelopmentReceipt>(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
            finally{files.CloseSystemFile(opened.Value,DirtyFilePolicy.Discard);}
            return ReadDevelopment(collection,d=>Original(d,provider,intent,signature));
        }
    }
}
