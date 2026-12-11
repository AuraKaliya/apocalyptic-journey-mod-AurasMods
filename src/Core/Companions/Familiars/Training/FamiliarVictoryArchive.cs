using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class FamiliarWin
    {
        public int Schema=1;
        public string Host="",Player="",Run="",Choice="",Partner="",Encounter="",Plan="",Source="";
        internal string Id=>FamiliarTrainingStore.Key(Host,Player,Run,Choice,Encounter,Plan,Source);
        internal bool Valid()=>Schema==1&&Key(Host)&&Key(Player)&&Key(Partner)&&Signed(Run)&&Signed(Choice)&&Signed(Encounter)&&PlanId(Plan)&&Signed(Source);
    }
    private string trainingRoot="";
    private readonly Dictionary<(string Kind,string Account),Dictionary<string,FamiliarWin>> knownWins=new();
    private string WinDirectory(string kind,string account)=>AtomicFileStore.Resolve(trainingRoot,"FamiliarWins/"+kind+"/"+FamiliarTrainingStore.Key(account).Substring(0,16));
    private FamiliarWin ReadWin(string path)
    {
        var doc=JObject.Parse(AtomicFileStore.ReadUtf8(File.ReadAllBytes(path)),new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
        string? raw=(string?)doc["record"];
        if(raw==null||(string?)doc["sha256"]!=AtomicFileStore.Digest(AtomicFileStore.Utf8(raw)))throw new InvalidDataException("使魔胜利原单摘要无效。");
        var win=JsonConvert.DeserializeObject<FamiliarWin>(raw);
        if(win==null||!win.Valid()||Path.GetFileNameWithoutExtension(path)!=win.Id.Substring(0,22))throw new InvalidDataException("使魔胜利原单身份不符。");
        return win;
    }
    private Dictionary<string,FamiliarWin> ListWins(string kind,string account)
    {
        var key=(kind,account);
        if(knownWins.TryGetValue(key,out var old))return old;
        var loaded=new Dictionary<string,FamiliarWin>(StringComparer.Ordinal);
        string dir=WinDirectory(kind,account);
        if(Directory.Exists(dir))foreach(string path in Directory.EnumerateFiles(dir,"*.json"))
            try{var w=ReadWin(path);if((kind=="host"?w.Host:w.Player)==account)loaded[w.Id]=w;}
            catch(Exception e){TrainingProblem("胜利记录 "+Path.GetFileName(path)+"　"+e.GetBaseException().Message);}
        return knownWins[key]=loaded;
    }
    private void PutWin(string kind,string account,FamiliarWin w)
    {
        if(!w.Valid()||(kind=="host"?w.Host:w.Player)!=account)throw new InvalidDataException("原房主或本人成长归属无效。");
        var known=ListWins(kind,account);if(known.ContainsKey(w.Id))return;
        string parent=WinDirectory(kind,account);Directory.CreateDirectory(parent);string path=Path.Combine(parent,w.Id.Substring(0,22)+".json");
        if(File.Exists(path)){if(ReadWin(path).Id!=w.Id)throw new InvalidDataException("原胜利短文件名已被其他原件占用。");}
        else
        {
            string raw=JsonConvert.SerializeObject(w);
            var doc=new JObject{["sha256"]=AtomicFileStore.Digest(AtomicFileStore.Utf8(raw)),["record"]=raw};
            AtomicFileStore.Write(path,AtomicFileStore.Utf8(doc.ToString(Formatting.None)));
            if(ReadWin(path).Id!=w.Id)throw new InvalidDataException("原胜利没有写入。");
        }
        known[w.Id]=w;
    }
    private void ArchiveWin(string member,string operation,string encounter)
    {
        var save=GameSaveManager.GetNowSave();if(save==null||!scopes.IsAuthority||!host.HasLocalPlayer)return;
        var selected=Stored(save,member);if(selected?.Training==null||selected.Operation!=operation)return;
        foreach(var plan in selected.Training)
            PutWin("host",host.LocalPlayer.Id,new FamiliarWin{Host=host.LocalPlayer.Id,Player=member,Run=selected.Run,Choice=operation,
                Partner=selected.Partner,Encounter=encounter,Plan=plan.Key,Source=plan.Value});
        if(TrainingAdventure() is ScopeRef scope)ReconcileVictoryGold(scope);
    }
    private void CreditWins(string profile,ISet<string> awaitingDeparture)
    {
        string player=host.LocalPlayer.Id;
        var own=ListWins("owner",player);if(own.Count==0)return;
        foreach(var group in own.Values.GroupBy(x=>x.Plan))
        {
            if(awaitingDeparture.Contains(group.Key))continue;
            var wins=trainingStore!.Read(host.LocalPlayer,profile,group.Key,(doc,_)=>group.Where(w=>doc["runs"]?[w.Choice]!=null&&doc["actions"]?["win/"+w.Id]==null).ToArray());
            if(!wins.IsSuccess){TrainingProblem(wins.Error.Message);continue;}
            foreach(var w in wins.Value)
            {
                var result=trainingStore.Write(host.LocalPlayer,profile,w.Plan,"win/"+w.Id,w.Id,null,doc=>
                {
                    var run=FamiliarTrainingStore.ReadRun(doc,w.Choice)??throw new InvalidDataException("等待原冒险的本人快照。");
                    if((string?)run["raw"]!=w.Partner||(string?)run["signature"]!=w.Source)throw new InvalidDataException("原住民、选择或规则签章不符。");
                    var rule=ReadRules(doc,w.Plan,w.Source);var body=FamiliarTrainingStore.Body(doc,(string)run["partner"]!,rule);
                    body.Earn(rule.Plan.VictoryExperience,rule);FamiliarTrainingStore.Put(doc,body);
                });
                if(!result.IsSuccess)TrainingProblem(result.Error.Message);
                else Diag.For(log, "familiar.victory-credited")?.Write(
                    ("player", player), ("original", w.Encounter), ("partner", w.Partner),
                    ("operation", w.Id));
            }
        }
    }
}
