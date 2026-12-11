using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private const string GrowthHead="Aura.Core.CompanionGrowth.Head", GrowthPrefix="Aura.Core.CompanionGrowth.Encounter/";
    private sealed class GrowthEncounter
    {
        public string Save="",Host="",Id="",Anchor="",State="Open";
        public long Ordinal;
        public int Rarity;
        public string[] Participants=Array.Empty<string>(),Winners=Array.Empty<string>();
        public Dictionary<string,string> Entries=new(StringComparer.Ordinal);
        // Each original member's immutable familiar admission is independent of carrying a captured spirit.
        public Dictionary<string,string> FamiliarSeats=new(StringComparer.Ordinal);
        public Dictionary<string,string> FamiliarCandidates=new(StringComparer.Ordinal);
        [JsonProperty(NullValueHandling=NullValueHandling.Ignore)]
        public SortedDictionary<string,string>? FamiliarGoldSources;
        [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public SortedDictionary<string,string>? FamiliarPrizeEntries;
        internal bool Valid()=>Digest(Save)&&Named(Host)&&Digest(Id)&&Digest(Anchor)&&Ordinal>0&&
            (State=="Open"||State=="Win"||State=="Escape"||State=="Loss"||State=="Superseded")&&Rarity>=0&&
            Participants.Length<=128&&Winners.Length<=128&&Participants.All(x=>Named(x))&&Winners.All(x=>Participants.Contains(x))&&
            Entries!=null&&Entries.Count<=128&&Entries.All(x=>Participants.Contains(x.Key)&&Named(x.Value,64))&&
            FamiliarSeats!=null&&FamiliarSeats.Count<=128&&FamiliarSeats.All(x=>Participants.Contains(x.Key)&&Digest(x.Value))&&
            FamiliarCandidates!=null&&FamiliarCandidates.Count<=128&&FamiliarCandidates.All(x=>Named(x.Key)&&Digest(x.Value))&&
            (FamiliarGoldSources==null||FamiliarGoldSources.Count<=128&&FamiliarGoldSources.All(p=>FamiliarCandidates.ContainsKey(p.Key)&&!string.IsNullOrEmpty(p.Value)))&&
            (FamiliarPrizeEntries==null||FamiliarPrizeEntries.Count<=128&&FamiliarPrizeEntries.All(p=>FamiliarCandidates.ContainsKey(p.Key)&&Named(p.Value,64)));
    }
    private sealed class GrowthSeat {public string Save="",Anchor="",Local="";}
    private sealed class PersonalVerdict
    {public string Save="",Encounter="",Anchor="",Member="",Local="",State="";public int Rarity;}
    private readonly Dictionary<(string Save,string Id),GrowthEncounter> growthArchive=new();
    private readonly Dictionary<(string,string),GrowthEncounter> dirtyEncounters=new();
    private readonly Dictionary<ScopeRef,GrowthEncounter> liveEncounters=new();
    private readonly HashSet<string> scannedGrowth=new(StringComparer.Ordinal);
    private readonly HashSet<(string Save,string Id)> verifiedEncounters=new();
    private readonly HashSet<(string Save,string Id)> damagedGrowth=new();
    private readonly HashSet<(string Save,string Prefix)> damagedGrowthFiles=new();
    private readonly Dictionary<ScopeRef,(FightManager Fight,FightUI? Screen,SaveInfo Save)> originalGrowthFields=new();
    private readonly Dictionary<(string Save,string Entry),PersonalVerdict> ownVerdicts=new();
    private readonly Dictionary<ScopeRef,NetworkTicket> growthTickets=new();
    private readonly HashSet<ScopeRef> growthJoined=new();

    private string GrowthDirectory(string member,string save,string kind)=>AtomicFileStore.Resolve(cards!.RecordDataRoot,
        "Companions/Growth/"+Hash(member,save).Substring(0,12)+"/"+kind);
    private static void SaveGrowthFile(string path,object value)
    {
        var body=JObject.FromObject(value);string text=body.ToString(Formatting.None);
        var file=new JObject{["schema"]=1,["body"]=body,["sha256"]=AtomicFileStore.Digest(AtomicFileStore.Utf8(text))};
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFileStore.Write(path,AtomicFileStore.Utf8(file.ToString(Formatting.None)));
    }
    private static T ReadGrowthFile<T>(string path)
    {
        var file=JObject.Parse(AtomicFileStore.ReadUtf8(File.ReadAllBytes(path)));
        if((int?)file["schema"]!=1||file["body"] is not JObject obj||(string?)file["sha256"]!=
            AtomicFileStore.Digest(AtomicFileStore.Utf8(obj.ToString(Formatting.None))))throw new InvalidDataException("成长原件损坏 "+Path.GetFileName(path));
        return obj.ToObject<T>()??throw new InvalidDataException("成长原件缺少实体 "+Path.GetFileName(path));
    }
    private void ReadHostGrowth(string saveKey,SaveInfo native)
    {
        string owner=authority!.LocalPlayer.Id,key=Hash(owner,saveKey);
        if(scannedGrowth.Contains(key))return;
        string dir=GrowthDirectory(owner,saveKey,"host");
        void Add(GrowthEncounter e)
        {
            if(e==null||!e.Valid()||e.Host!=owner||e.Save!=saveKey)throw new InvalidDataException("原房主或冒险与胜利记录不一致。");
            var at=(e.Save,e.Id);
            if(growthArchive.TryGetValue(at,out var old))
            {
                if(old.FamiliarCandidates.Count!=e.FamiliarCandidates.Count||old.FamiliarCandidates.Any(x=>!e.FamiliarCandidates.TryGetValue(x.Key,out var original)||original!=x.Value)||
                    old.FamiliarSeats.Any(x=>e.FamiliarSeats.TryGetValue(x.Key,out var admitted)&&admitted!=x.Value)||
                    !string.Equals(JsonConvert.SerializeObject(old.FamiliarGoldSources),JsonConvert.SerializeObject(e.FamiliarGoldSources),StringComparison.Ordinal))
                    throw new InvalidDataException("同一原战斗的入口玩家或使魔已经变更。");
                if(old.State=="Win"&&e.State=="Win"&&JsonConvert.SerializeObject(old.FamiliarPrizeEntries)!=JsonConvert.SerializeObject(e.FamiliarPrizeEntries))
                    throw new InvalidDataException("同场胜利出现互斥的本人祝福席位。");
                if(old.Anchor!=e.Anchor||old.Ordinal!=e.Ordinal||old.State!="Open"&&e.State!="Open"&&old.State!=e.State)
                    throw new InvalidDataException("同一场原生战斗出现互斥的终局。");
                if(old.State!="Open"&&e.State=="Open")return;
                foreach(var prior in old.FamiliarSeats)if(!e.FamiliarSeats.ContainsKey(prior.Key))
                {e.FamiliarSeats.Add(prior.Key,prior.Value);e.Participants=e.Participants.Concat(new[]{prior.Key}).Distinct(StringComparer.Ordinal).ToArray();}
                foreach(var entry in old.Entries)
                {
                    if(e.Entries.TryGetValue(entry.Key,out var other)&&other!=entry.Value)throw new InvalidDataException("成员签出的原战斗记录冲突。");
                    if(!e.Entries.ContainsKey(entry.Key))e.Entries.Add(entry.Key,entry.Value);
                }
                e.Rarity=Math.Max(e.Rarity,old.Rarity);
            }
            growthArchive[at]=e;verifiedEncounters.Add(at);
        }
        void Broken(string id,string source,Exception error,bool shortKey)
        {
            if(shortKey&&id.Length==18)damagedGrowthFiles.Add((saveKey,id));
            else if(Digest(id))damagedGrowth.Add((saveKey,id));
            Diag.For(log, "companion.growth-record-unavailable")?.Write(
                ("save", saveKey), ("encounter", id), ("source", source),
                ("reason", error.GetBaseException()));
        }
        foreach(var row in native.GameVars.Where(v=>v.Key.StartsWith(GrowthPrefix,StringComparison.Ordinal)))
        {
            string id=row.Key.Substring(GrowthPrefix.Length);
            try
            {
                var e=JsonConvert.DeserializeObject<GrowthEncounter>(row.Value);
                if(e==null||id!=e.Id)throw new InvalidDataException("未知的原生战斗记录。");
                Add(e);
            }
            catch(Exception error){Broken(id,"native-save",error,false);}
        }
        if(Directory.Exists(dir))foreach(var file in Directory.EnumerateFiles(dir,"*.json"))
        {
            string name=Path.GetFileNameWithoutExtension(file);
            try
            {
                var item=ReadGrowthFile<GrowthEncounter>(file);
                if(!Digest(item.Id)||name!=item.Id.Substring(0,18))throw new InvalidDataException("战斗记录文件名与签章不一致。");
                if(item.Host!=owner||item.Save!=saveKey)continue;
                try{Add(item);dirtyEncounters[(saveKey,item.Id)]=growthArchive[(saveKey,item.Id)];}
                catch(Exception error){Broken(item.Id,"host",error,false);}
            }
            catch(Exception error){Broken(name,"host-file",error,true);}
        }
        foreach(var x in growthArchive.Keys.Where(k=>k.Save==saveKey&&IsGrowthDamaged(k.Save,k.Id)).ToArray())
        {verifiedEncounters.Remove(x);dirtyEncounters.Remove(x);}
        scannedGrowth.Add(key);
    }
    private bool IsGrowthDamaged(string save,string id)=>damagedGrowth.Contains((save,id))||id.Length>=18&&damagedGrowthFiles.Contains((save,id.Substring(0,18)));
    private void StoreEncounter(GrowthEncounter e,SaveInfo save)
    {
        if(IsGrowthDamaged(e.Save,e.Id))throw new InvalidDataException("该原战斗的独立证据待核。");
        var key=(e.Save,e.Id);growthArchive[key]=e;dirtyEncounters[key]=e;verifiedEncounters.Remove(key);
        string path=Path.Combine(GrowthDirectory(e.Host,e.Save,"host"),e.Id.Substring(0,18)+".json");
        string json=JsonConvert.SerializeObject(e,Formatting.None);
        bool side=false;
        try
        {
            if(File.Exists(path))
            {
                var previous=ReadGrowthFile<GrowthEncounter>(path);
                if(previous.Id!=e.Id||previous.Save!=e.Save||previous.Host!=e.Host||previous.Ordinal!=e.Ordinal||previous.Anchor!=e.Anchor)
                    throw new IOException("原战斗短文件名已由另一完整身份持有。");
            }
            SaveGrowthFile(path,e);side=JsonConvert.SerializeObject(ReadGrowthFile<GrowthEncounter>(path),Formatting.None)==json;
        }
        catch(Exception ex){GrowthIssue(ex);}
        string slot=GrowthPrefix+e.Id;long latest=growthArchive.Values.Where(x=>x.Save==e.Save).Max(x=>x.Ordinal);
        if(e.Ordinal==latest)save.GameVars[GrowthHead]=e.Id;
        save.GameVars[slot]=json;
        try
        {
            var disk=WalletNative.ReadAdventure(save).Data["GameVars"] as JObject;
            if((string?)disk?[slot]!=json||e.Ordinal==latest&&(string?)disk?[GrowthHead]!=e.Id)
            {NativeAdventureSave.Write(save);disk=WalletNative.ReadAdventure(save).Data["GameVars"] as JObject;}
            if((string?)disk?[slot]!=json)throw new IOException("原冒险的战斗代次尚未写入。");
            dirtyEncounters.Remove(key);
        }
        catch{if(!side)throw;}
        verifiedEncounters.Add(key);
        network?.ProjectionsChanged();
    }
    private void OpenGrowthEncounter(ScopeRef battle,string saveKey)
    {
        if(!scopes.IsAuthority||!developmentRules.Values.Any(x=>x.Registration.Rule.Growth!=null)&&HasFamiliarProgression?.Invoke()!=true||authority==null||!authority.HasLocalPlayer||
            FightManager.Instance is not FightManager fight||fight.IsFake||MapManager.Instance is not MapManager map||
            GameSaveManager.GetNowSave() is not SaveInfo save||save.GameVars==null)return;
        ReadHostGrowth(saveKey,save);
        string anchor=Hash(saveKey,Invariant(map.Level),fight.level);
        var previous=growthArchive.Values.Where(x=>x.Save==saveKey&&!IsGrowthDamaged(saveKey,x.Id)).OrderByDescending(x=>x.Ordinal).FirstOrDefault();
        if(previous!=null&&previous.State=="Open"&&previous.Anchor!=anchor)
        {previous.State="Superseded";StoreEncounter(previous,save);}
        var current=previous!=null&&previous.State=="Open"&&previous.Anchor==anchor?previous:
            new GrowthEncounter{Id=Hash(saveKey,Guid.NewGuid().ToString("N")),Save=saveKey,Host=authority.LocalPlayer.Id,Anchor=anchor,Ordinal=checked((previous?.Ordinal??0)+1)};
        current.Participants=current.Participants.Concat(NativeGrowthMembers(fight)).Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        if(!ReferenceEquals(current,previous)&&save.modeType=="Normal"&&CandidateFamiliarSelection!=null&&GameServer.Instance?.LobbyInfo is {} lobby&&fight.TempRoleList!=null)
            foreach(var player in lobby.AddedPlayers)
            {
                string member=player.Id;
                if(!fight.TempRoleList.ContainsKey(member)||!save.roleTable.ContainsKey(member))continue;
                var choice=CandidateFamiliarSelection(member);if(choice==null||!Digest(choice))continue;
                current.FamiliarCandidates[member]=choice;
                try
                {
                    if(FreezeFamiliarGold?.Invoke(save,member,choice) is string terms)
                        (current.FamiliarGoldSources??=new SortedDictionary<string,string>(StringComparer.Ordinal))[member]=terms;
                }
                catch(Exception e){GrowthIssue(e);}
            }
        liveEncounters[battle]=current;originalGrowthFields[battle]=(fight,Witch.UI.UIManager.Instance?.GetUI<FightUI>("FightUI"),save);
        ObserveEncounter(battle);StoreEncounter(current,save);
    }
    private string[] NativeGrowthMembers(FightManager fight)=>network!.CurrentMembership.Members.Where(member=>
        fight.TempRoleList?.ContainsKey(member)==true||fight.statuses?.TryGetValue(member,out var original)==true&&original?.InstanceId==member).ToArray();
    internal Func<bool>? HasFamiliarProgression;
    internal Func<string,string?>? CandidateFamiliarSelection;
    internal Func<string,string?>? FamiliarRunSelection;
    internal Action<string,string,string>? FamiliarVictory;
    internal Func<SaveInfo,string,string,string?>? FreezeFamiliarGold;
    internal Func<bool>? HasFamiliarVictoryPrize;
    internal Action<ScopeRef,string,string,string>? PersonalFamiliarWin;
    internal void ObserveOriginalWin()
    {
        if(Battle is not ScopeRef b||Adventure(b) is not ScopeRef adventure||authority?.HasLocalPlayer!=true||
            RoleTable.Instance?.Id!=authority.LocalPlayer.Id||FightPlayer.Instance?.Status is not IStatusManager body||
            FightManager.Instance?.statuses?.TryGetValue(body.InstanceId,out var actual)!=true||!ReferenceEquals(actual,body))return;
        var save=AdventureKey(adventure);if(!save.IsSuccess)return;
        var originalHost=scopes.IsAuthority?authority.LocalPlayer.Id:network!.CurrentMembership.HostMember;
        PersonalFamiliarWin?.Invoke(b,save.Value,originalHost,authority.LocalPlayer.Id);
    }
    internal (string Encounter,string Player,string Choice)[] PendingFamiliarGold(ScopeRef adventure,string hostMember)
    {
        var key=AdventureKey(adventure);
        if(!key.IsSuccess||!scopes.IsAuthority||authority?.LocalPlayer.Id!=hostMember||GameSaveManager.GetNowSave() is not SaveInfo save)return Array.Empty<(string,string,string)>();
        ReadHostGrowth(key.Value,save);
        return growthArchive.Values.Where(e=>e.Host==hostMember&&e.Save==key.Value&&verifiedEncounters.Contains((e.Save,e.Id))&&!IsGrowthDamaged(e.Save,e.Id)&&
            e.State=="Win"&&e.FamiliarGoldSources!=null).OrderBy(e=>e.Ordinal)
            .SelectMany(e=>e.Winners.Where(w=>e.FamiliarGoldSources!.ContainsKey(w)&&e.FamiliarSeats.ContainsKey(w)).Select(w=>(e.Id,w,e.FamiliarSeats[w]))).ToArray();
    }
    internal IReadOnlyList<string> ConfirmedFamiliarWins(ScopeRef adventure,string member,string selection)
    {
        var key=AdventureKey(adventure);if(!key.IsSuccess||!scopes.IsAuthority||GameSaveManager.GetNowSave() is not SaveInfo save)return Array.Empty<string>();
        ReadHostGrowth(key.Value,save);
        return growthArchive.Values.Where(e=>e.Save==key.Value&&verifiedEncounters.Contains((e.Save,e.Id))&&!IsGrowthDamaged(e.Save,e.Id)&&e.State=="Win"&&
            e.Winners.Contains(member)&&e.FamiliarSeats.TryGetValue(member,out var original)&&original==selection).OrderBy(e=>e.Ordinal).Select(e=>e.Id).ToArray();
    }
    private bool IsWon(GrowthEncounter e,string member)=>verifiedEncounters.Contains((e.Save,e.Id))&&e.State=="Win"&&e.Rarity>0&&
        e.Winners.Contains(member)&&e.Entries.ContainsKey(member);
    private void ObserveEncounter(ScopeRef scope)
    {
        if(!liveEncounters.TryGetValue(scope,out var e)||e.State!="Open"||Battle is not ScopeRef active||!active.Equals(scope)||
            FightManager.Instance==null||FightManager.Instance.IsFake)return;
        if(originalGrowthFields.TryGetValue(scope,out var field)&&ReferenceEquals(field.Fight,FightManager.Instance)&&ReferenceEquals(field.Save,GameSaveManager.GetNowSave())&&
            FamiliarRunSelection!=null&&e.FamiliarCandidates.Count>e.FamiliarSeats.Count)
        {
            bool added=false;
            foreach(var member in e.FamiliarCandidates)
            {
                if(e.FamiliarSeats.ContainsKey(member.Key)||!network!.CurrentMembership.Members.Contains(member.Key)||field.Fight.TempRoleList?.ContainsKey(member.Key)!=true||
                    field.Fight.statuses==null||!field.Fight.statuses.TryGetValue(member.Key,out var original)||original?.InstanceId!=member.Key||
                    FamiliarRunSelection(member.Key)!=member.Value)continue;
                e.FamiliarSeats.Add(member.Key,member.Value);added=true;
            }
            if(added){e.Participants=e.Participants.Concat(e.FamiliarSeats.Keys).Distinct(StringComparer.Ordinal).ToArray();StoreEncounter(e,field.Save);}
        }
        if(EnemyManager.Instance?.enemyList==null)return;
        foreach(var enemy in EnemyManager.Instance.enemyList)
            if(enemy?.dataConfig?.data.TryGetValue("Rarity",out string raw)==true&&int.TryParse(raw,out int rarity))
                e.Rarity=Math.Max(e.Rarity,Math.Max(1,rarity));
    }
    internal void GrowthEnemyAdded(){if(Battle is ScopeRef b)ObserveEncounter(b);}
    private Result<Unit> CheckGrowthSeat(NetworkActionContext<GrowthSeat> message)
    {
        var s=message.Payload;var member=message.Player.Id;
        if(s==null||!Named(s.Local,64)||!liveEncounters.TryGetValue(message.Scope,out var e)||e.Save!=s.Save||e.Anchor!=s.Anchor||
            !e.Participants.Contains(member)||e.State!="Open"&&!(e.State=="Win"&&e.Winners.Contains(member))||!network!.CurrentMembership.Members.Contains(member)||
            (FightManager.Instance?.TempRoleList?.ContainsKey(member)!=true&&FightManager.Instance?.statuses?.ContainsKey(member)!=true))
            return Fail<Unit>(CoreErrorCode.NotAuthorized,"原生战斗、原成员或本人携带队原件不可核实。");
        return Ok();
    }
    private Result<string> StageGrowthSeat(IStagingContext stage,NetworkActionContext<GrowthSeat> c)
    {
        var op=operations.StageNativeStep(authority!,stage,"companion/growth-seat/"+c.Player.Id,()=>CheckGrowthSeat(c),
            ()=>RememberGrowthSeat(c.Scope,c.Player.Id,c.Payload.Local));
        return op.IsSuccess?Result<string>.Success("{}"):Result<string>.Failure(op.Error);
    }
    private void RememberGrowthSeat(ScopeRef scope,string member,string local)
    {
        var e=liveEncounters[scope];var save=GameSaveManager.GetNowSave()??throw new InvalidOperationException("原冒险已关闭。");
        if(!e.Participants.Contains(member)||e.State!="Open"&&!(e.State=="Win"&&e.Winners.Contains(member)))throw new InvalidOperationException("该成员不是原战斗的合法参战者。");
        if(HasFamiliarVictoryPrize?.Invoke()==true&&e.FamiliarCandidates.ContainsKey(member)&&e.State=="Open")
            (e.FamiliarPrizeEntries??=new SortedDictionary<string,string>(StringComparer.Ordinal))[member]=local;
        if(!e.Entries.ContainsKey(member))e.Entries.Add(member,local);
        StoreEncounter(e,save);
    }
    internal void EndGrowthEncounter(string state)
    {
        if(Battle is not ScopeRef scope||!liveEncounters.TryGetValue(scope,out var e)||e.State!="Open"||!scopes.IsAuthority||
            GameSaveManager.GetNowSave() is not SaveInfo save||!originalGrowthFields.TryGetValue(scope,out var field)||!ReferenceEquals(field.Save,save)||
            !ReferenceEquals(field.Fight,FightManager.Instance)||field.Fight.IsFake||field.Screen==null||!ReferenceEquals(field.Screen,Witch.UI.UIManager.Instance?.GetUI<FightUI>("FightUI")))return;
        if(authority!=null&&authority.HasLocalPlayer)
            try{JoinForGrowth(scope,e.Save,authority.LocalPlayer.Id);}catch(Exception issue){GrowthIssue(issue);}
        ObserveEncounter(scope);e.State=state;
        if(state=="Win")e.Winners=NativeGrowthMembers(field.Fight).Where(e.Participants.Contains).ToArray();
        StoreEncounter(e,save);
        if(state=="Win"&&verifiedEncounters.Contains((e.Save,e.Id))&&!IsGrowthDamaged(e.Save,e.Id))
            foreach(var member in e.Winners)if(e.FamiliarSeats.TryGetValue(member,out var admitted))
                try{FamiliarVictory?.Invoke(member,admitted,e.Id);}catch(Exception issue){GrowthIssue(issue);}
        nextGrowth=0;TickGrowth();
    }
    private void WriteGrowthProjection(IDictionary<string,string> output,string member,string saveId)
    {
        if(authority==null||!authority.HasLocalPlayer||GameSaveManager.GetNowSave() is not SaveInfo save)return;
        ReadHostGrowth(saveId,save);
        foreach(var e in growthArchive.Values.Where(x=>x.Save==saveId&&IsWon(x,member)))
        {
            var proof=Verdict(e,member);output["growth.win/"+e.Id]=JsonConvert.SerializeObject(proof,Formatting.None);
        }
    }
    private static PersonalVerdict Verdict(GrowthEncounter e,string member)=>new PersonalVerdict{Save=e.Save,Encounter=e.Id,Anchor=e.Anchor,
        Member=member,Local=e.Entries[member],State=e.State,Rarity=e.Rarity};
    private void ReadGrowthProjection(ScopeRef adventure,IReadOnlyDictionary<string,string?> delta)
    {
        if(authority==null||!authority.HasLocalPlayer)return;
        foreach(var field in delta.Where(x=>x.Key.StartsWith("growth.win/",StringComparison.Ordinal)&&x.Value!=null))
        {
            var p=JsonConvert.DeserializeObject<PersonalVerdict>(field.Value!);
            if(p==null||!Digest(p.Save)||!Digest(p.Encounter)||!Digest(p.Anchor)||field.Key!="growth.win/"+p.Encounter||p.State!="Win"||
                p.Rarity<1||p.Member!=authority.LocalPlayer.Id||!Named(p.Local,64)||!saves.TryGetValue(adventure,out var expected)||p.Save!=expected)continue;
            ownVerdicts[(p.Save,p.Local)]=p;
        }
    }
}
