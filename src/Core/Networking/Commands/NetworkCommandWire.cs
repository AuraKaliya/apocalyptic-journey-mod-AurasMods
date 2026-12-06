using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.State.Transactions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Networking.Commands
{
    internal static class NetworkCommandWire
    {
        internal const int MaximumBytes=24576;

        // Execute returns JSON. An opaque order or actor ID must remain a string
        // even when all of its characters happen to be decimal digits.
        internal static Result<string> TextReceipt(string value) =>
            Result<string>.Success(JsonConvert.ToString(value));
        internal static readonly ScopeKind[] Scopes={ScopeKind.Runtime,ScopeKind.Lobby,ScopeKind.Adventure,ScopeKind.Battle};
        internal static bool Part(string? text,int limit=150)=>!string.IsNullOrWhiteSpace(text)&&text.Length<=limit&&text==text.Trim()&&!text.Any(char.IsControl);
        internal static bool Local(string? id)=>id!=null&&Part(id)&&!id.Contains("/")&&!id.Contains("\\");
        internal static bool Action(string? key)=>key?.Split('/') is string[] parts&&parts.All(Local)&&
            (parts.Length==2||parts.Length==3&&parts[0]=="Core");
        internal static bool Nonce(string? val)=>val!=null&&val.Length==32&&Guid.TryParseExact(val,"N",out _);
        internal static bool Digest(string? val)=>val!=null&&val.Length==64&&val.All(Uri.IsHexDigit);
        internal static string NewNonce()=>Guid.NewGuid().ToString("N");
        internal static JObject Parse(string json)
        {
            if(json==null||Encoding.UTF8.GetByteCount(json)>MaximumBytes)throw new FormatException("Network action exceeds its message limit.");
            var obj=OperationJournal.Parse(json) as JObject ?? throw new FormatException("Expected a network object.");
            if(obj["protocol"]?.Type!=JTokenType.Integer || (int)obj["protocol"]! !=1)throw new FormatException("Unknown network protocol.");
            return obj;
        }
        internal static JObject Packet(string type)=>new JObject{["protocol"]=1,["type"]=type};
        internal static string Text(JObject obj,string name,int limit=150)
        {
            if(obj[name]?.Type!=JTokenType.String || !Part((string?)obj[name],limit))throw new FormatException("Invalid "+name+".");
            return (string)obj[name]!;
        }
        internal static JObject Error(CoreError error)=>new JObject{["code"]=(int)error.Code,["message"]=error.Message.Length>1200?error.Message.Substring(0,1200):error.Message,
            ["field"]=error.FieldPath,["revision"]=error.CurrentRevision,["ids"]=new JArray(error.RelatedIds.Take(12))};
        internal static CoreError ReadError(JObject value)
        {
            if(value["code"]?.Type!=JTokenType.Integer||!Enum.IsDefined(typeof(CoreErrorCode),(int)value["code"]!))throw new FormatException("Invalid receipt error.");
            return new CoreError((CoreErrorCode)(int)value["code"]!,(string?)value["message"]??"", (string?)value["field"],(long?)value["revision"],
                (value["ids"] as JArray)?.Select(x=>(string)x!));
        }
        internal static string Encode(JObject packet)
        {
            string json=packet.ToString(Formatting.None);
            if(Encoding.UTF8.GetByteCount(json)>MaximumBytes)throw new FormatException("Network action exceeds its message limit.");
            return json;
        }
    }
}
