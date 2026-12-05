using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class CounterOrigin
    {
        public string Host="",Save="",Id="";
        public CounterOrder? Initial;
        public string Earned="",Paid="";
    }
    private string CounterFolder(string save)=>AtomicFileStore.Resolve(trainingRoot!,"Familiars/Defeats/"+FamiliarTrainingStore.Key(host.LocalPlayer.Id,save).Substring(0,12));
    private static CounterOrigin ReadCounterOrigin(string path)
    {
        var json=JObject.Parse(AtomicFileStore.ReadUtf8(File.ReadAllBytes(path)));
        if((int?)json["schema"]!=1||json["data"] is not JObject body||FamiliarTrainingStore.Key(body)!=(string?)json["digest"])
            throw new InvalidDataException("击退事件的房主原件损坏。");
        var row=body.ToObject<CounterOrigin>();
        if(row?.Initial==null||row.Initial.Identity()!=row.Id||row.Save!=row.Initial.Save||!Key(row.Initial.Original)||!Key(row.Initial.Step)||
            row.Earned!=FamiliarTrainingStore.Key(row.Initial)||!Signed(row.Id)||Path.GetFileNameWithoutExtension(path)!=row.Id.Substring(0,20))
            throw new InvalidDataException("击退事件原账与物理文件的身份不符。");
        return row;
    }
    private void ArchiveCounter(CounterOrder row,bool completed)
    {
        string directory=CounterFolder(row.Save);
        Directory.CreateDirectory(directory);string path=Path.Combine(directory,row.Id.Substring(0,20)+".json");
        using var guard=new FileStream(path+".lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        CounterOrigin original;
        try{original=ReadCounterOrigin(path);}
        catch(FileNotFoundException) when(!completed)
        {
            var initial=row.Copy();initial.Sequence=0;
            original=new CounterOrigin{Host=host.LocalPlayer.Id,Save=row.Save,Id=row.Id,Initial=initial,Earned=FamiliarTrainingStore.Key(initial)};
        }
        if(original.Host!=host.LocalPlayer.Id||original.Id!=row.Id||original.Save!=row.Save)
            throw new InvalidDataException("击退账的完整原身份与同路径文件不同。");
        if(original.Initial!.Original!=row.Original||original.Initial.Step!=row.Step)
            throw new InvalidDataException("同场同一物理敌人的退场已由另一原操作持有。");
        if(original.Paid!=""&&(!completed||original.Paid!=row.Proposal()))throw new InvalidDataException("击退原单已有落盘终态，等待对应原生角色存档。");
        if(completed)original.Paid=row.Proposal();
        var body=JObject.FromObject(original);
        AtomicFileStore.Write(path,AtomicFileStore.Utf8(new JObject{["schema"]=1,["data"]=body,["digest"]=FamiliarTrainingStore.Key(body)}.ToString(Formatting.None)));
    }
    private void RecoverCounterOrigins(SaveInfo save)
    {
        string id=WalletNative.SaveId(save),directory=CounterFolder(id);
        if(!Directory.Exists(directory))return;
        var game=WalletNative.ReadAdventure(save).Data;
        foreach(string path in Directory.EnumerateFiles(directory,"*.json"))
        {
            try
            {
                var archived=ReadCounterOrigin(path);
                if(archived.Host!=host.LocalPlayer.Id||archived.Save!=id)throw new InvalidDataException("击退原账属于其他原冒险。");
                var row=archived.Initial!;
                if(counters.TryGetValue(row.Id,out var live))
                {
                    if(live.Original!=row.Original||live.Step!=row.Step||archived.Paid!=""&&(live.Stage is not ("Done" or "Authorized")||live.Proposal()!=archived.Paid))
                    {invalidCounterIds.Add(row.Id);CounterIssue(row.Id+" 等待与房主原回执相符的角色及冒险。");}
                    continue;
                }
                if(archived.Paid!=""){invalidCounterIds.Add(row.Id);CounterIssue(row.Id+" 原计数已结清，本次冒险未包含其原回执。");continue;}
                string? encounter=(string?)game["GameVars"]?["Aura.Core.CompanionGrowth.Encounter/"+row.Encounter];
                if(encounter==null||!save.roleTable.ContainsKey(row.Player)||invalidCounterIds.Contains(row.Id))continue;
                var record=JObject.Parse(encounter);
                if((string?)record["Id"]==row.Encounter&&(string?)record["Host"]==host.LocalPlayer.Id)
                    uncopiedCounters.TryAdd(row.Id,row);
            }
            catch(Exception e)
            {
                string prefix=Path.GetFileNameWithoutExtension(path);
                foreach(var candidate in counters.Values.Where(c=>c.Id.StartsWith(prefix,StringComparison.Ordinal)))invalidCounterIds.Add(candidate.Id);
                CounterIssue(prefix+" "+e.GetBaseException().Message);
            }
        }
    }
}
