using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Replay.LegacyV17.Contract;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Replay.LegacyV17.Native;

// Visual commits may interleave with unrelated or newer truth. Signed V17 collections use stable row identities.
internal sealed class V17VisibleCommits
{
    private sealed class Field
    {
        internal string Path="", Parent="", Name="";
        internal int Depth;
        internal JToken? Value;
        internal long Sequence;
    }

    private Dictionary<string,Field> previous;
    private readonly Dictionary<string,Field> shown;
    private readonly Dictionary<long,List<Field>> pending=new();
    internal bool Waiting=>pending.Count!=0;

    internal V17VisibleCommits(ReplayVisibleStateV17 initial)
    {
        previous=Read(initial,0);
        shown=new Dictionary<string,Field>(previous,StringComparer.Ordinal);
    }

    internal bool Observe(ReplayVisibleStateV17 after,long sequence,bool wait)
    {
        var next=Read(after,sequence);
        var fields=new List<Field>();
        foreach(var pair in next)
            if(!previous.TryGetValue(pair.Key,out var before)||!JToken.DeepEquals(before.Value,pair.Value.Value))
                fields.Add(pair.Value);
        foreach(var pair in previous)
            if(!next.ContainsKey(pair.Key))
                fields.Add(new Field{Path=pair.Key,Sequence=sequence});
        previous=next;
        if(wait){pending.Add(sequence,fields);return false;}
        return Apply(fields);
    }

    internal bool Commit(long sequence)
    {
        if(!pending.TryGetValue(sequence,out var fields))return false;
        pending.Remove(sequence);
        return Apply(fields);
    }

    private bool Apply(List<Field> fields)
    {
        bool changed=false;
        foreach(var field in fields)
        {
            if(shown.TryGetValue(field.Path,out var current)&&current.Sequence>=field.Sequence)continue;
            shown[field.Path]=field;
            changed=true;
        }
        return changed;
    }

    internal ReplayVisibleStateV17 State()
    {
        var objects=new Dictionary<string,JToken>(StringComparer.Ordinal);
        foreach(var field in shown.Values.Where(f=>f.Value!=null).OrderBy(f=>f.Depth))
        {
            JToken value=field.Value!.DeepClone();
            if(field.Depth!=0)
            {
                // A later update can precede its visible add; a retired row must not be reconstructed by an old child.
                if(!objects.TryGetValue(field.Parent,out var parent))continue;
                if(parent is JArray list)list.Add(value);
                else ((JObject)parent).Add(field.Name,value);
            }
            if(value is JObject||value is JArray)objects[field.Path]=value;
        }
        return ReplayStateReducerV17.Normalize(objects[""].ToObject<ReplayVisibleStateV17>()!);
    }

    private static Dictionary<string,Field> Read(ReplayVisibleStateV17 state,long sequence)
    {
        var fields=new Dictionary<string,Field>(StringComparer.Ordinal);
        void Visit(JToken token,string path,string parent,string name,int depth)
        {
            bool rows=token is JArray&&IsTable(name);
            var value=token is JObject?new JObject():rows?new JArray():token;
            fields.Add(path,new Field{Path=path,Parent=parent,Name=name,Depth=depth,Value=value,Sequence=sequence});
            void Child(string id,JToken child)=>Visit(child,path+"/"+id.Replace("~","~0").Replace("/","~1"),path,id,depth+1);
            if(token is JObject obj)foreach(var property in obj.Properties())Child(property.Name,property.Value);
            else if(rows)foreach(var row in (JArray)token)Child(Identity(name,row),row);
        }
        Visit(JObject.FromObject(state),"","","",0);
        return fields;
    }

    private static bool IsTable(string name)=>name is "Entities" or "Cards" or "ZoneCounts" or "Intents" or "Resources" or "Extensions" or "Buffs";
    private static string Identity(string table,JToken row)
    {
        string Part(string key)
        {
            string value=row[key]?.ToString()??throw new InvalidOperationException("原可见行缺少身份 "+key);
            return value.Length.ToString(CultureInfo.InvariantCulture)+":"+value;
        }
        return table switch
        {
            "Entities"=>Part("EntityId")+Part("SpawnGeneration"),
            "Cards"=>Part("CardInstanceId"),
            "ZoneCounts"=>Part("OwnerPlayerId")+Part("Zone"),
            "Intents"=>Part("ActorId")+Part("IntentInstanceId"),
            "Resources"=>Part("OwnerPlayerId")+Part("ResourceId"),
            "Extensions"=>Part("OwnerModId")+Part("TypeId")+Part("InstanceId"),
            "Buffs"=>Part("InstanceId"),
            _=>throw new InvalidOperationException("未知的原可见集合 "+table)
        };
    }
}
