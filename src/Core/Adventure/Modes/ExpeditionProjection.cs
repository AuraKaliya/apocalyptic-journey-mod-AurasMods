using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes;

internal static class ExpeditionProjection
{
    internal const string Header="expedition.choices";
    internal const string Cards="ownCardTags";
    private const int ChunkSize=12000;

    // Member projections deliver a batch of changed keys together. Use a new key set for
    // every large snapshot so a receiver never combines a stale part with a new revision.
    internal static void Write(ExpeditionProgress status,IDictionary<string,string> fields)
        =>Write(Header,status,fields);

    internal static void Write(string key,object snapshot,IDictionary<string,string> fields)
    {
        string json=JsonConvert.SerializeObject(snapshot);
        if(Encoding.UTF8.GetByteCount(json)<=ChunkSize){fields[key]=json;return;}
        var payload=Convert.ToBase64String(AtomicFileStore.Utf8(json));
        var id=AtomicFileStore.Key(payload);
        int count=(payload.Length+ChunkSize-1)/ChunkSize;
        fields[key]=id+"/"+count.ToString(CultureInfo.InvariantCulture);
        for(int i=0;i<count;i++)
            fields[key+"/"+id+"/"+i.ToString(CultureInfo.InvariantCulture)]=payload.Substring(i*ChunkSize,Math.Min(ChunkSize,payload.Length-i*ChunkSize));
    }

    internal static ExpeditionProgress? Read(string header,IReadOnlyDictionary<string,string?> fields)
        =>Read<ExpeditionProgress>(Header,header,fields);

    internal static T? Read<T>(string key,string header,IReadOnlyDictionary<string,string?> fields) where T:class
    {
        try
        {
            if(header.StartsWith("{",StringComparison.Ordinal))return JsonConvert.DeserializeObject<T>(header);
            var pieces=header.Split('/');
            if(pieces.Length!=2||pieces[0].Length!=64||!int.TryParse(pieces[1],NumberStyles.None,CultureInfo.InvariantCulture,out var count)||
                count<=0||count>fields.Count-1)return null;
            var payload=new StringBuilder();
            for(int i=0;i<count;i++)
            {
                if(!fields.TryGetValue(key+"/"+pieces[0]+"/"+i.ToString(CultureInfo.InvariantCulture),out var part)||
                    part is not {Length:>0 and <=ChunkSize}||i+1<count&&part.Length!=ChunkSize)return null;
                payload.Append(part);
            }
            var encoded=payload.ToString();
            if(AtomicFileStore.Key(encoded)!=pieces[0])return null;
            return JsonConvert.DeserializeObject<T>(AtomicFileStore.ReadUtf8(Convert.FromBase64String(encoded)));
        }
        catch(JsonException){return null;}
        catch(FormatException){return null;}
        catch(ArgumentException){return null;}
    }
}
