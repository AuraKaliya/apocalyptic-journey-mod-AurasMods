using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Api.Rewards;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Rewards;

internal sealed class CheckedRewardDraw
{
    public int Roll,Count;
    public string Pool="",Relic="",Source="",Release="",Asset="";
    internal string Signature()=>CheckedRewardOrder.Hash(Roll,Count,Pool,Relic,Source,Release,Asset);
}

internal sealed class CheckedRewardOrder
{
    public int Schema=1,Step,Threshold,Rarity;
    public string Id="",Save="",Actor="",Host="",Play="",Card="",Rule="",OwnerProof="",Original="",Physical="",Profile="",State="Admitted",Location="",Detail="";
    public string[] Excluded=Array.Empty<string>();
    [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public bool VictoryBlessing;
    [JsonIgnore] internal DataType AssetType=>VictoryBlessing?DataType.Bless:DataType.Relic;
    public CheckedRewardDraw? Draw;
    internal string Field=>"Aura.CheckedPrize.Asset/1/"+Id;
    internal string MotionField=>"Aura.CheckedPrize.Movement/1/"+Id;
    public long Motion;
    public string MotionProof="";
    public long ObservedMotion=-1;
    public string FirstLocation="";
    internal string NextMotion(long serial,string previous,string area)=>Hash("original-prize-move",Stamp(),serial,previous,area);
    internal string Reservation=>"Aura.CheckedPrize.Order/1/"+Id;
    internal string Key()=>Hash("paid-prize-v1",Save,Host,Actor,Play,Step,Rule);
    internal string Stamp()=>NativePrizeAsset.Stamp(Id,Actor,Save,AssetType,Draw!.Relic,Draw.Asset);
    internal static string Hash(params object[] parts)=>AtomicFileStore.Key(JsonConvert.SerializeObject(parts));
    internal static bool Digest(string? value)=>value?.Length==64&&value.All(Uri.IsHexDigit);
    internal CheckedRewardReceipt Receipt(string? reason=null)=>new(Id,Play,Step,Draw?.Roll,Draw?.Relic??"",Draw?.Asset??"",reason==null?State:"NeedsReconciliation",reason??Detail,Location,ObservedMotion);
}

internal sealed class PersonalCheckedReward
{
    [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public string[][]? VictoryPool;
    [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public string? VictoryRandom;
    public string Id="",Save="",Actor="",Host="",Play="",Rule="",Physical="",Profile="",State="Checking",Resolved="",Location="",Detail="";
    public int Step;
    public CheckedRewardDraw? Draw;
    internal string Outcome()=>CheckedRewardOrder.Hash("native-prize-die",Save,Host,Actor,Play,Rule,Physical,Step,Profile,Draw!.Signature());
    public string Hand="";
    public System.Collections.Generic.List<PrizeMotion> Motions=new();
    public string InventoryBefore="",OtherAfter="",VariablesProof="";
    public System.Collections.Generic.SortedDictionary<string,string>? AssetVariables;
}

internal sealed class PrizeMotion
{
    public long Serial;
    public string Before="",After="",Prior="",Proof="";
}

internal static class CheckedRewardJournal
{
    internal static FileStream Lock(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return new FileStream(Path.ChangeExtension(path,".lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }
    internal static string PathFor(string root,string owner,string save,string id)
    {
        if(!CheckedRewardOrder.Digest(id))throw new InvalidDataException("原检定编号无效。");
        string group=CheckedRewardOrder.Hash(owner,save).Substring(0,14);
        return AtomicFileStore.Resolve(root,"CardPrizes/"+group+"/"+id.Substring(0,24)+".json");
    }
    internal static PersonalCheckedReward? Read(string path,string id,string owner,string save)
    {
        byte[] bytes;
        try{bytes=File.ReadAllBytes(path);}catch(FileNotFoundException){return null;}catch(DirectoryNotFoundException){return null;}
        var doc=JObject.Parse(AtomicFileStore.ReadUtf8(bytes));var body=(string?)doc["body"];
        if((int?)doc["schema"]!=1||body==null||(string?)doc["sha256"]!=AtomicFileStore.Digest(AtomicFileStore.Utf8(body)))throw new InvalidDataException("个人检定原件损坏。");
        var p=JsonConvert.DeserializeObject<PersonalCheckedReward>(body);
        if(p==null||p.Id!=id||p.Actor!=owner||p.Save!=save)throw new InvalidDataException("个人检定原件身份不同。");
        return p;
    }
    internal static void Save(string root,PersonalCheckedReward p)
    {
        string path=PathFor(root,p.Actor,p.Save,p.Id);
        Read(path,p.Id,p.Actor,p.Save);
        var raw=JsonConvert.SerializeObject(p);
        var envelope=new JObject{["schema"]=1,["body"]=raw,["sha256"]=AtomicFileStore.Digest(AtomicFileStore.Utf8(raw))};
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFileStore.Write(path,AtomicFileStore.Utf8(envelope.ToString(Formatting.None)));
    }
}
