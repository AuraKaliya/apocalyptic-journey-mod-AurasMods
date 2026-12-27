using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    internal sealed class CardMark
    {
        public string Id="",Definition="",Kind="";
        public bool Tagged,Tracked,Temporary;
        public int Count;
        public long Revision;
        public string Play="",Move="";
        public long Life;
        public bool Absent;
        internal static CardMark Observed(DataConfig card)=>new(){Id=card.InstanceID,Definition=card.data["Id"],Kind="Observed"};
        internal bool RecordMove(CardMark? prior,bool removed)
        {
            if(prior!=null&&(prior.Id!=Id||prior.Definition!=Definition))
                throw new InvalidOperationException("原卡身份正在指向另一种定义。");
            if(prior!=null&&prior.Absent==removed)return false;
            Absent=removed;Life=checked((prior?.Life??0)+1);Move=Guid.NewGuid().ToString("N");
            return true;
        }
    }
    private sealed class CardReceipt
    {
        public string Owner="",Mode="",Save="",Token="",Room="";
        public CardMark[] Cards=Array.Empty<CardMark>();
    }
    private readonly Dictionary<string,CardReceipt> confirmedCards=new(StringComparer.Ordinal);
    private CardReceipt? receivedCardReceipt;
    private readonly CardReceiptRetry cardRetry=new();
    private CardMark[] CurrentMarks(RoleTable role,ExpeditionCardRules? rule)
    {
        var result=new Dictionary<string,CardMark>(StringComparer.Ordinal);
        var identity=OwnerIdentity(role);
        foreach(var c in ExpeditionGrant.PhysicalCards(role))
        {
            var mark=PhysicalMark(role,c,rule);var life=Life(role,c.InstanceID);
            if(life?.Absent==true)throw new InvalidOperationException("本人的已移出物件再次出现，等待真实重新取得凭据　"+c.InstanceID);
            if(mark.Kind=="Observed"&&life==null)continue;
            mark.Life=life?.Life??0;mark.Move=life?.Move??"";result.Add(mark.Id,mark);
        }
        foreach(var item in role.SpecialVarMap.Where(x=>x.Key.StartsWith(LifePrefix,StringComparison.Ordinal)))
        {
            var mark=JsonConvert.DeserializeObject<CardMark>(item.Value);
            if(mark==null||item.Key!=LifeKey(identity,mark.Id))continue;
            if(!mark.Absent&&!result.ContainsKey(mark.Id))throw new InvalidOperationException("缺少原持有人的已入库实物或移出凭据　"+mark.Id);
            if(mark.Absent)result.Add(mark.Id,mark);
        }
        return result.Values.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray();
    }
    private static string CardToken(string owner,string save,string mode,CardMark[] cards)=>OpeningOrder.Hash(new object[]{owner,save,mode,cards});
    private bool OnDisk(JObject file,RoleTable role,ExpeditionCardRules? rule,CardMark[] marks)=>
        CardMarksOnDisk(file,role,rule,marks,OwnerIdentity(role));
    internal static bool CardMarksOnDisk(JObject file,RoleTable role,ExpeditionCardRules? rule,CardMark[] marks,string identity)
    {
        if(file["roleTable"]?[role.Id] is not JObject native||(string?)native["Id"]!=role.Id||
            native["cardList"] is not JArray deck||native["UnCardList"] is not JArray reserve)return false;
        var physical=deck.Concat(reserve).Select(c=>c["Vars"]).OfType<JObject>().ToLookup(v=>(string?)v["InstanceID"],StringComparer.Ordinal);
        foreach(var mark in marks)
        {
            if(mark.Life>0)
            {
                var raw=(string?)native["SpecialVarMap"]?[LifeKey(identity,mark.Id)];var life=raw==null?null:JsonConvert.DeserializeObject<CardMark>(raw);
                if(life==null||life.Id!=mark.Id||life.Definition!=mark.Definition||life.Life!=mark.Life||life.Absent!=mark.Absent||life.Move!=mark.Move)return false;
            }
            var matches=physical[mark.Id].ToArray();
            if(mark.Absent){if(matches.Length!=0)return false;continue;}
            if(matches.Length!=1)return false;
            var vars=matches[0];
            if((string?)vars["Id"]!=mark.Definition)return false;
            if(rule==null)continue;
            var key=mark.Kind=="Purified"?"Aura.Expedition.Purified."+rule.AcquiredTag:mark.Kind=="Starter"?StarterCard:mark.Kind=="Tracked"?CounterOwner:OwnedCard;
            if(mark.Kind!="Observed"&&(string?)vars[key]!=(mark.Kind=="Purified"?mark.Id:identity+"/"+mark.Id)||
                Words((string?)vars["Tag"]).Contains(rule.AcquiredTag)!=mark.Tagged||
                Words((string?)vars["Tag"]).Contains(rule.TrackedTag)!=mark.Tracked||Words((string?)vars["Tag"]).Contains(rule.TemporaryTag)!=mark.Temporary)return false;
            if(mark.Revision>0&&((string?)vars[CounterOwner]!=identity+"/"+mark.Id||(string?)vars[CounterValue]!=mark.Count.ToString()||
                (string?)vars[CounterRevision]!=mark.Revision.ToString()||(string?)vars[CounterPlay]!=mark.Play))return false;
        }
        if(rule==null)return true;
        var modeled=marks.Select(m=>m.Id).ToHashSet(StringComparer.Ordinal);
        return !physical.Any(group=>group.Key!=null&&!modeled.Contains(group.Key)&&group.Any(v=>(string?)v[StarterCard]==identity+"/"+group.Key||
            (string?)v[OwnedCard]==identity+"/"+group.Key||(string?)v[CounterOwner]==identity+"/"+group.Key||(string?)v["Aura.Expedition.Purified."+rule.AcquiredTag]==group.Key));
    }
    private void ConfirmCardFiles(ExpeditionFloor floor,ExpeditionCardRules? rule)
    {
        var save=GameSaveManager.GetNowSave();
        if(save?.roleTable==null||floor.Save!=World.CurrentSave)return;
        NativeWriteReceipt.Check(save);
        JObject? disk=null;bool changed=false;
        foreach(var pair in save.roleTable.ToArray())
        {
            var role=pair.Value;
            if(role==null||!role.IsStarted||role.Id!=pair.Key||HoldsRoleForOriginalOperation(role.Id))continue;
            string key=BookPrefix+OwnerIdentity(role);
            var archive=AuthoritativeCardBook(role,floor,disk);
            if(archive!=null)PreserveCardBook(role,archive);
            if(rule!=null)NormalizeCardInventory(role,rule,floor);
            else if(archive==null&&!role.SpecialVarMap.Keys.Any(k=>k.StartsWith(LifePrefix,StringComparison.Ordinal)))continue;
            var marks=CurrentMarks(role,rule);string token=CardToken(role.Id,floor.Save,floor.Mode,marks);
            if(confirmedCards.TryGetValue(role.Id,out var prior)&&prior.Token==token&&prior.Room==World.ExpeditionMembership&&
                archive?.Token==token&&cacheEvidence.TryGetValue(key,out var seen)&&save.GameVars.TryGetValue(key,out var live)&&seen==live)continue;
            disk??=WalletNative.ReadAdventure(save).Data;
            var next=new CardReceipt{Owner=role.Id,Save=floor.Save,Mode=floor.Mode,Cards=marks,Token=token};
            var raw=JsonConvert.SerializeObject(next);
            if((string?)disk["GameVars"]?[key]!=raw||!OnDisk(disk,role,rule,marks))
            {
                NativeWriteReceipt.StoreField(save,key,raw);
                disk=WalletNative.ReadAdventure(save).Data;
                if((string?)disk["GameVars"]?[key]!=raw||!OnDisk(disk,role,rule,marks))throw new InvalidOperationException("原档尚未确认该玩家的永久卡标签　"+role.Id);
            }
            save.GameVars[key]=raw;cacheEvidence[key]=raw;next.Room=World.ExpeditionMembership;confirmedCards[role.Id]=next;
            changed=true;
        }
        if(changed)World.PublishFinale();
    }
    internal void ProjectCardReceipt(string member,IDictionary<string,string> result)
    {
        if(!World.IsRemote&&confirmedCards.TryGetValue(member,out var proof)&&proof.Save==World.CurrentSave&&proof.Room==World.ExpeditionMembership)
            ExpeditionProjection.Write(ExpeditionProjection.Cards,proof,result);
    }
    internal void ReceiveCardReceipt(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
    {
        if(!World.IsRemote||!scope.Equals(World.ActiveScope)||!delta.TryGetValue(ExpeditionProjection.Cards,out string? raw))return;
        if(raw==null){receivedCardReceipt=null;return;}
        var p=ExpeditionProjection.Read<CardReceipt>(ExpeditionProjection.Cards,raw,delta);
        if(p!=null&&p.Save==World.CurrentSave&&p.Owner==World.LocalMember&&p.Room==World.ExpeditionMembership&&p.Cards!=null&&
            p.Cards.All(x=>x!=null&&!string.IsNullOrEmpty(x.Id)&&!string.IsNullOrEmpty(x.Definition)&&(x.Kind=="Starter"||x.Kind=="Acquired"||x.Kind=="Purified"||x.Kind=="Tracked"||x.Kind=="Observed")&&
                x.Life>=0&&(!x.Absent||x.Life>0)&&(x.Life==0||Guid.TryParseExact(x.Move,"N",out _))&&
                x.Revision>=0&&x.Count>=0&&(x.Revision==0||Guid.TryParseExact(x.Play,"N",out _)))&&
            p.Cards.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()==p.Cards.Length&&p.Token==CardToken(p.Owner,p.Save,p.Mode,p.Cards))
            receivedCardReceipt=p;
    }
    private void ApplyCardProjection(RoleTable role,ExpeditionCardRules? rule)
    {
        var p=receivedCardReceipt;
        string? local=null;
        if(p!=null&&p.Room==World.ExpeditionMembership&&p.Save==World.CurrentSave&&p.Mode==installedPlan!.ModeId&&p.Owner==role.Id)
        {
            var own=ExpeditionGrant.PhysicalCards(role).ToDictionary(c=>c.InstanceID,StringComparer.Ordinal);var identity=OwnerIdentity(role);
            foreach(var mark in p.Cards)
            {
                var life=Life(role,mark.Id);
                if(life?.Life==mark.Life&&mark.Life>0&&(life.Move!=mark.Move||life.Absent!=mark.Absent))
                    throw new InvalidOperationException("原角色的存取修订存在其他操作　"+mark.Id);
                if(mark.Life>(life?.Life??0)&&mark.Absent==!own.ContainsKey(mark.Id))
                    role.SpecialVarMap[LifeKey(identity,mark.Id)]=JsonConvert.SerializeObject(mark);
                if(mark.Absent||mark.Kind=="Observed"||rule==null)continue;
                if(!own.TryGetValue(mark.Id,out var c)||c.data["Id"]!=mark.Definition)continue;
                string stamp=Stamp(identity,c);
                if(mark.Revision>0&&mark.Revision==CounterVersion(c,stamp)&&(!Matches(c,CounterPlay,mark.Play)||!Matches(c,CounterValue,mark.Count.ToString())))
                    throw new InvalidOperationException("原角色的裂痕修订存在其他操作　"+mark.Id);
                if(mark.Revision>CounterVersion(c,stamp))
                {
                    c.Vars[CounterOwner]=stamp;c.Vars[CounterValue]=mark.Count.ToString();c.Vars[CounterPlay]=mark.Play;c.Vars[CounterRevision]=mark.Revision.ToString();
                }
                if(mark.Kind=="Tracked")continue;
                string key=mark.Kind=="Purified"?"Aura.Expedition.Purified."+rule.AcquiredTag:mark.Kind=="Starter"?StarterCard:OwnedCard;
                // Subsequent authenticated removal/changes carrying the original mark belong to that native card.
                if(Matches(c,key,mark.Kind=="Purified"?mark.Id:Stamp(identity,c)))
                {if(mark.Kind=="Purified"&&ExpeditionGrant.Tags(c).Contains(rule.AcquiredTag))AddTag(c,rule.AcquiredTag,false);continue;}
                if(Purified(rule,c)&&mark.Kind!="Purified")continue;
                c.Vars[key]=mark.Kind=="Purified"?mark.Id:Stamp(identity,c);AddTag(c,rule.AcquiredTag,mark.Tagged);
            }
            local=CardToken(role.Id,p.Save,p.Mode,CurrentMarks(role,rule));
            if(local==p.Token){affixDirty=false;cardRetry.Reset();return;}
        }
        if(!affixDirty||PlayerManager.Instance==null)return;
        local??=CardToken(role.Id,World.CurrentSave,installedPlan!.ModeId,CurrentMarks(role,rule));
        if(!cardRetry.Due(World.ExpeditionMembership,local,RuntimeClock.Elapsed,out bool refresh))return;
        PlayerManager.Instance.CmdSyncRoleTable(role);
        if(refresh)World.RefreshCardReceipt();
    }
}

// A new local change is sent immediately. Repeating the same role table cannot restore
// a lost delta when the host already has it, so also request the current member snapshot.
internal sealed class CardReceiptRetry
{
    private string? previousRoom,previousToken;
    private TimeSpan next;
    private int delay;
    internal void Reset(){previousRoom=previousToken=null;next=default;delay=0;}
    internal bool Due(string room,string token,TimeSpan now,out bool refresh)
    {
        refresh=room==previousRoom&&token==previousToken;
        if(refresh&&now<next)return false;
        delay=refresh?Math.Min(8,delay*2):1;
        previousRoom=room;previousToken=token;
        next=now.Add(TimeSpan.FromSeconds(delay));
        return true;
    }
}
