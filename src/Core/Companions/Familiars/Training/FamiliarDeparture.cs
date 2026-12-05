using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class DepartureSample
    {
        internal string Player="",Profile="",Plan="",Key="",Error="";
        internal JObject? Snapshot;
    }
    private readonly Dictionary<(string,string,string),DepartureSample> pendingDepartures=new();
    private string? CandidateFamiliar(string member)
    {
        var save=GameSaveManager.GetNowSave();
        if(save?.roleTable==null||!save.roleTable.TryGetValue(member,out var role)||role?.Id!=member)return null;
        var confirmed=Stored(save,member);
        if(confirmed!=null)return confirmed.Training?.Count>0?confirmed.Operation:null;
        if(trainingPlans.Count==0||role.SpecialVarMap==null)return null;
        string run=RunId(save);
        if(role.SpecialVarMap.TryGetValue(ModeChoice,out var mode)&&mode==ConfirmedModeChoice?.Invoke(member)&&FromTable(mode,out var replaced))
            return Hash("familiar",run,member,mode,replaced);
        if(!role.SpecialVarMap.TryGetValue(Pending,out var raw))return null;
        var choice=JsonConvert.DeserializeObject<Selection>(raw);
        return choice?.Schema==1&&choice.Player==member&&Guid.TryParseExact(choice.Token,"N",out _)&&
            FromTable(choice.Partner,out var bless)&&bless==choice.Bless&&HasNativeBless(role,bless)?
            Hash("familiar",run,member,choice.Partner,bless):null;
    }
    private void TrainingScopeChanged(ScopeChange change)
    {
        if(change.Scope.Kind!=ScopeKind.Adventure)return;
        if(change.Kind==ScopeChangeKind.Closed){pendingDepartures.Clear();return;}
        if(change.Source=="RoleTable.Listen"&&GameSaveManager.GetNowSave() is SaveInfo original&&RoleTable.Instance is RoleTable role)
            ObserveTrainingDeparture("adventure",RunId(original),role.Id);
    }
    private static string DepartureKey(string kind,string source,string player,string profile,string plan)=>
        FamiliarTrainingStore.Key("FamiliarDeparture.v1",kind,source,player,profile,plan);
    private void ObserveTrainingDeparture(string kind,string source,string player)
    {
        if(trainingStore==null||!host.HasLocalPlayer||host.LocalPlayer.Id!=player||OwnProfile is not string profile||FightManager.Instance?.IsFake==true)return;
        foreach(string plan in trainingPlans.Keys.ToArray())
        {
            string key=DepartureKey(kind,source,player,profile,plan);var id=(profile,plan,key);
            if(!pendingDepartures.TryGetValue(id,out var sample))
            {
                sample=new DepartureSample{Player=player,Profile=profile,Plan=plan,Key=key};pendingDepartures.Add(id,sample);
                var original=trainingStore.Read(host.LocalPlayer,profile,plan,(doc,rev)=>doc["departures"]?[key] is JObject prior?prior:
                    new JObject{["source"]=kind,["identity"]=source,["player"]=player,["profile"]=profile,["plan"]=plan,
                        ["revision"]=rev,["bodies"]=doc["bodies"]!.DeepClone()});
                if(original.IsSuccess)sample.Snapshot=(JObject)original.Value.DeepClone();else sample.Error=original.Error.Message;
            }
            PersistDeparture(sample);
        }
    }
    private void PersistDeparture(DepartureSample sample)
    {
        if(host.LocalPlayer.Id!=sample.Player||OwnProfile!=sample.Profile)return;
        if(sample.Snapshot==null){TrainingProblem(sample.Error);return;}
        string signature=FamiliarTrainingStore.Key(sample.Snapshot);
        var saved=trainingStore!.Write(host.LocalPlayer,sample.Profile,sample.Plan,"departure/"+sample.Key,signature,null,doc=>
        {
            var all=(JObject)(doc["departures"]??(doc["departures"]=new JObject()));
            if(all[sample.Key]!=null&&!JToken.DeepEquals(all[sample.Key],sample.Snapshot))throw new InvalidDataException("本人出发时的原修订冲突。");
            all[sample.Key]=sample.Snapshot.DeepClone();
        });
        if(saved.IsSuccess)pendingDepartures.Remove((sample.Profile,sample.Plan,sample.Key));
        else TrainingProblem(saved.Error.Message);
    }
    private JObject? Departure(JObject doc,string plan,string profile,Selection? choice)
    {
        var sources=new List<(string Kind,string Id)>();
        if(choice!=null&&Guid.TryParseExact(choice.Token,"N",out _))sources.Add(("preparation",choice.Token));
        if(GameSaveManager.GetNowSave() is SaveInfo save)sources.Add(("adventure",RunId(save)));
        foreach(var source in sources)
        {
            var key=DepartureKey(source.Kind,source.Id,host.LocalPlayer.Id,profile,plan);
            if(doc["departures"]?[key] is not JObject original)continue;
            if((string?)original["source"]!=source.Kind||(string?)original["identity"]!=source.Id||
                (string?)original["player"]!=host.LocalPlayer.Id||(string?)original["profile"]!=profile||(string?)original["plan"]!=plan||
                original["bodies"] is not JObject||original["revision"]?.Type!=JTokenType.Integer||(long)original["revision"]!<0)
                throw new InvalidDataException("本人出发时的原身份、修订或内容不符。");
            return original;
        }
        return null;
    }
    private Result<Unit> ProtectDeparture(ScopeRef adventure,string plan,string profile)
    {
        var selected=TrainingSelection(adventure);
        if(selected?.Training!=null)
            return selected.Training.TryGetValue(plan,out string signature)?EnsureRun(plan,signature,selected,profile):Trained();
        var ready=trainingStore!.Read(host.LocalPlayer,profile,plan,(doc,_)=>Departure(doc,plan,profile,null)!=null);
        if(!ready.IsSuccess)return Result<Unit>.Failure(ready.Error);
        return ready.Value?Trained():TrainingFail<Unit>(CoreErrorCode.SourceUnavailable,"等待原准备或本局出发时的培养修订。");
    }
}
