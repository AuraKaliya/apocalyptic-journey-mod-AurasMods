using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Companions.Collection;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class OriginalGrowth
    {
        public string Id="",Capture="",Profile="";
        public int Aptitude;
    }
    private sealed class GrowthParty
    {
        public string Member="",Save="",Local="",Anchor="",Rule="",Collection="",Signature="",Selected="";
        public int Limit,First,Linear,Quadratic,Reserve;
        public int[] Rewards=Array.Empty<int>();
        public List<OriginalGrowth> Originals=new();
        internal bool Valid()=>Named(Member)&&Digest(Save)&&Named(Local,64)&&Digest(Anchor)&&Named(Rule)&&Named(Collection)&&Digest(Signature)&&
            Limit>=2&&Limit<=1000&&First>=1&&First<=100000&&Linear>=0&&Linear<=10000&&Quadratic>=1&&Reserve>=1&&Rewards is {Length:>0 and <=32}&&
            Rewards.All(x=>x>=0&&x<=100000)&&Originals.Count>0&&Originals.Count<=128&&Originals.All(x=>x!=null&&Digest(x.Id)&&Named(x.Capture)&&Named(x.Profile)&&x.Aptitude>=0&&x.Aptitude<=100)&&
            Originals.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()==Originals.Count;
    }
    private readonly Dictionary<(string Save,string Member,string Local,string Rule),GrowthParty> parties=new();
    private readonly HashSet<(string Save,string Member,string Local,string Rule)> writtenParties=new();
    private readonly HashSet<(string Save,string Member)> readParties=new();
    private readonly Dictionary<string,long> failedPartyReads=new(StringComparer.Ordinal);
    private readonly HashSet<(string Save,string Operation)> paidParties=new();
    private long nextGrowth;
    internal void GrowthIssue(Exception e)=>Diag.For(log, "companion.growth-pending")?.Write(("reason", e.GetBaseException()));

    private string PartyPath(GrowthParty p)=>Path.Combine(GrowthDirectory(p.Member,p.Save,"party"),Hash(p.Local,p.Rule).Substring(0,18)+".json");
    private static string PartySeal(GrowthParty p)=>Hash(JsonConvert.SerializeObject(p,Formatting.None));
    private void WriteParty(GrowthParty p)
    {
        if(!p.Valid())throw new InvalidDataException("原携带队的成长来源缺失。");
        var key=(p.Save,p.Member,p.Local,p.Rule);parties[key]=p;
        if(writtenParties.Contains(key))return;
        var path=PartyPath(p);
        if(File.Exists(path))
        {
            var existing=ReadGrowthFile<GrowthParty>(path);
            if(PartySeal(existing)!=PartySeal(p))throw new InvalidDataException("同一原战斗的私有携带队已存在另一份记录。");
        }
        else SaveGrowthFile(path,p);
        if(PartySeal(ReadGrowthFile<GrowthParty>(path))!=PartySeal(p))throw new IOException("本人原携带队尚未写入。");
        writtenParties.Add(key);
    }
    private void CaptureGrowthParty(ScopeRef battle,string save,OwnerRef owner,CompanionRuleRegistration rule,CompanionCollectionFile.Development doc)
    {
        var plan=rule.Rule.Growth;
        if(plan==null||authority==null||!authority.HasLocalPlayer||!authority.LocalPlayer.Equals(owner)||
            FightManager.Instance is not FightManager fight||fight.IsFake||RoleTable.Instance?.Id!=owner.Id||MapManager.Instance is not MapManager map||map.Level<0)return;
        int capacity=collections?.CarryCapacity(rule.Rule.Collection)??0;if(capacity<=0)return;
        var party=new GrowthParty{Save=save,Member=owner.Id,Local=battle.InstanceId,Anchor=Hash(save,Invariant(map.Level),fight.level),
            Rule=rule.Id,Collection=rule.Rule.Collection,Signature=Signature(rule.Rule),Selected=CompanionRosters.Selected(doc,capacity,save)??"",
            Limit=plan.MaximumLevel,First=plan.BaseExperience,Linear=plan.LinearExperience,Quadratic=plan.QuadraticDivisor,Reserve=plan.ReserveDivisor,Rewards=plan.VictoryExperienceByRarity.ToArray()};
        foreach(string? id in CompanionRosters.Roster(doc.Body,capacity,save).Values<string>())
        {
            if(string.IsNullOrEmpty(id)||party.Originals.Any(x=>x.Id==id))continue;
            var settled=doc.Settled(id!);if(!settled.IsSuccess)continue;
            var source=ReadGrowth(settled.Value,id!,rule);
            if(!source.IsSuccess){Diag.For(log, "companion.growth-unavailable")?.Write(("individual", id), ("reason", source.Error.Message));continue;}
            party.Originals.Add(new OriginalGrowth{Id=id!,Capture=(string)settled.Value["capture"]!,Profile=source.Value.Profile,Aptitude=source.Value.Aptitude});
        }
        if(party.Originals.Count==0)return;
        try{WriteParty(party);}catch(Exception e){GrowthIssue(e);}
    }
    private void ReadParties(string save,string member)
    {
        if(readParties.Contains((save,member)))return;
        string path=GrowthDirectory(member,save,"party");
        bool complete=true;long now=RuntimeClock.Elapsed.Ticks;
        if(Directory.Exists(path))foreach(var file in Directory.EnumerateFiles(path,"*.json"))
        {
            if(failedPartyReads.TryGetValue(file,out long after)&&now<after){complete=false;continue;}
            try
            {
                var p=ReadGrowthFile<GrowthParty>(file);
                if(!p.Valid()||p.Member!=member||p.Save!=save||Path.GetFileNameWithoutExtension(file)!=Hash(p.Local,p.Rule).Substring(0,18))
                    throw new InvalidDataException("本人携带队文件与原冒险、原形态或原成员不符。");
                var key=(p.Save,p.Member,p.Local,p.Rule);parties[key]=p;writtenParties.Add(key);failedPartyReads.Remove(file);
            }
            catch(Exception error){complete=false;failedPartyReads[file]=RuntimeClock.AfterSeconds(30).Ticks;GrowthIssue(error);}
        }
        if(complete)readParties.Add((save,member));
    }
    private void JoinForGrowth(ScopeRef live,string save,string member)
    {
        if(growthJoined.Contains(live))return;
        var local=parties.Values.Where(p=>p.Save==save&&p.Member==member&&p.Local==live.InstanceId).ToArray();
        if(local.Length==0&&HasFamiliarVictoryPrize?.Invoke()!=true)return;
        var fight=FightManager.Instance;var map=MapManager.Instance;
        if(fight==null||fight.IsFake||map==null)return;
        string anchor=local.Length>0?local[0].Anchor:Hash(save,Invariant(map.Level),fight.level);
        foreach(var p in local)WriteParty(p);
        if(scopes.IsAuthority)
        {
            if(liveEncounters.TryGetValue(live,out var original)&&original.Anchor==anchor)
            {RememberGrowthSeat(live,member,live.InstanceId);growthJoined.Add(live);}
            return;
        }
        if(sender==null)return;
        if(growthTickets.TryGetValue(live,out var ticket))
        {
            var receipt=sender.GetNetworkResult(ticket);
            if(!receipt.IsSuccess||receipt.Value.Status==OperationStatus.Accepted)return;
            growthTickets.Remove(live);
            if(receipt.Value.Status==OperationStatus.Committed){growthJoined.Add(live);return;}
        }
        var sent=sender.SubmitNetworkAction(new NetworkActionRequest<GrowthSeat>(commandPrefix+"GrowthSeat",1,live,"growth-seat/"+live.InstanceId+"/"+Guid.NewGuid().ToString("N"),
            new GrowthSeat{Save=save,Anchor=anchor,Local=live.InstanceId}));
        if(sent.IsSuccess)growthTickets[live]=sent.Value;
    }
    private void TickGrowth()
    {
        if(authority==null||!authority.HasLocalPlayer||network?.CurrentMembership.Connected!=true||collections==null)return;
        long now=RuntimeClock.Elapsed.Ticks;if(nextGrowth>now)return;nextGrowth=RuntimeClock.AfterMilliseconds(450).Ticks;
        var adventures=scopes.OfKind(ScopeKind.Adventure);if(adventures.Count!=1)return;
        var save=AdventureKey(adventures[0]);if(!save.IsSuccess)return;
        string member=authority.LocalPlayer.Id;
        ReadParties(save.Value,member);
        if(scopes.IsAuthority&&GameSaveManager.GetNowSave() is Data.Save.SaveInfo current)
        {
            ReadHostGrowth(save.Value,current);
            foreach(var failed in dirtyEncounters.Values.Where(v=>v.Save==save.Value).ToArray())StoreEncounter(failed,current);
        }
        if(Battle is ScopeRef live){ObserveEncounter(live);JoinForGrowth(live,save.Value,member);}
        var wins=scopes.IsAuthority?growthArchive.Values.Where(x=>x.Save==save.Value&&IsWon(x,member))
            .Select(x=>Verdict(x,member)).ToArray():ownVerdicts.Values.Where(x=>x.Save==save.Value&&x.Member==member).ToArray();
        foreach(var win in wins)
        foreach(var party in parties.Values.Where(x=>x.Save==win.Save&&x.Member==win.Member&&x.Local==win.Local&&x.Anchor==win.Anchor))
            GrantGrowth(win,party);
    }
    private void GrantGrowth(PersonalVerdict win,GrowthParty p)
    {
        string intent=Hash("companion-victory-experience",win.Save,win.Encounter,p.Member,p.Rule);
        if(paidParties.Contains((win.Save,intent))||!writtenParties.Contains((p.Save,p.Member,p.Local,p.Rule)))return;
        if(authority==null||authority.LocalPlayer.Id!=win.Member||!string.Equals(p.Member,win.Member,StringComparison.Ordinal))return;
        var opened=collections!.DevelopmentFile(authority,p.Collection,false);
        if(!opened.IsSuccess){Diag.For(log, "companion.growth-pending")?.Write(("operation", intent), ("reason", opened.Error.Message));return;}
        int reward=p.Rewards[Math.Min(p.Rewards.Length,win.Rarity)-1];
        var args=new JArray(win.Save,win.Encounter,win.Member,win.Local,win.Anchor,win.Rarity,p.Signature,PartySeal(p));
        var receipt=opened.Value.ChangeDevelopment(p.Collection,authority.Provider.Value,authority.Module.Value,intent,"victory-growth",args,doc=>
        {
            foreach(var original in p.Originals)
            {
                var settled=doc.Settled(original.Id);if(!settled.IsSuccess)return Result<(string,long,long)>.Failure(settled.Error);
                if((string?)settled.Value["capture"]!=original.Capture)return Fail<(string,long,long)>(CoreErrorCode.Conflict,"受领个体的原捕获实物不同。");
                var row=settled.Value;var archive=row["growth"] as JObject;
                if(row["growth"]!=null&&archive==null)throw new InvalidDataException("个体成长材料损坏。");
                var value=archive?[p.Rule];int level=1,xp=0;
                int Needed(int rank){int n=rank-1;return checked(p.First+p.Linear*n+n*n/p.Quadratic);}
                if(value!=null)
                {
                    if(value is not JObject v||(string?)v["profile"]!=original.Profile||v["level"]?.Type!=JTokenType.Integer||
                        v["experience"]?.Type!=JTokenType.Integer||(int?)v["aptitude"]!=original.Aptitude)throw new InvalidDataException("成长来源、资质或原字段不同。");
                    level=(int)v["level"]!;xp=(int)v["experience"]!;
                    if(level<1||level>p.Limit||xp<0||(level==p.Limit?xp!=0:xp>=Needed(level)))throw new InvalidDataException("原个体的经验不能按该笔冻结曲线解析。");
                }
                int oldLevel=level,oldXp=xp,grant=original.Id==p.Selected?reward:reward==0?0:Math.Max(1,reward/p.Reserve);
                while(grant>0&&level<p.Limit)
                {
                    int need=Needed(level),used=Math.Min(grant,need-xp);xp+=used;grant-=used;
                    if(xp==need){level++;xp=0;}
                }
                if(archive==null)row["growth"]=archive=new JObject();
                archive[p.Rule]=new JObject{["profile"]=original.Profile,["aptitude"]=original.Aptitude,["level"]=level,["experience"]=xp};
                if(level!=oldLevel||xp!=oldXp)row["revision"]=checked((long)row["revision"]!+1);
            }
            return Result<(string,long,long)>.Success((p.Selected,doc.Revision,checked(doc.Revision+1)));
        });
        if(receipt.IsSuccess){paidParties.Add((win.Save,intent));Diag.For(log, "companion.growth-applied")?.Write(
            ("operation", intent), ("player", p.Member), ("encounter", win.Encounter),
            ("original", p.Local), ("members", p.Originals.Count), ("active", p.Selected),
            ("amount", reward), ("revision", receipt.Value.FileRevision.Value));}
        else Diag.For(log, "companion.growth-pending")?.Write(("operation", intent), ("reason", receipt.Error.Message));
    }
    private void CloseGrowth(ScopeRef scope)
    {liveEncounters.Remove(scope);originalGrowthFields.Remove(scope);growthTickets.Remove(scope);growthJoined.Remove(scope);}
}
