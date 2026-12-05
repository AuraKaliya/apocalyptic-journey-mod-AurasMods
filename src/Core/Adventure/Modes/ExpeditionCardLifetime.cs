using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    private const string LifePrefix="Aura.Expedition.CardLife/1/",BookPrefix="Aura.Expedition.CardBook/1/";
    private static string LifeKey(string owner,string id)=>LifePrefix+AtomicFileStore.Key(owner+"\n"+id);
    private CardMark? Life(RoleTable role,string id)
    {
        var key=LifeKey(OwnerIdentity(role),id);
        if(!role.SpecialVarMap.TryGetValue(key,out var raw))return null;
        var mark=JsonConvert.DeserializeObject<CardMark>(raw);
        if(mark==null||mark.Id!=id||mark.Life<1||!Guid.TryParseExact(mark.Move,"N",out _))
            throw new FormatException("原卡的出入收据无法识别　"+id);
        return mark;
    }
    private void ObserveCardLife(RoleTable role,DataConfig data,ExpeditionCardRules rule,bool removed)
    {
        var old=Life(role,data.InstanceID);
        if(old!=null&&old.Definition!=data.data["Id"])throw new InvalidOperationException("原卡身份正在指向另一种定义。");
        if(old!=null&&old.Absent==removed)return;
        var observed=PhysicalMark(role,data,rule);
        observed.Absent=removed;observed.Life=checked((old?.Life??0)+1);observed.Move=Guid.NewGuid().ToString("N");
        role.SpecialVarMap[LifeKey(OwnerIdentity(role),data.InstanceID)]=JsonConvert.SerializeObject(observed);
        affixDirty=true;
    }
    private CardMark PhysicalMark(RoleTable role,DataConfig card,ExpeditionCardRules rule)
    {
        string stamp=Stamp(OwnerIdentity(role),card);long revision=CounterVersion(card,stamp);
        var tags=ExpeditionGrant.Tags(card);
        return new CardMark{Id=card.InstanceID,Definition=card.data["Id"],
            Kind=Purified(rule,card)?"Purified":Matches(card,StarterCard,stamp)?"Starter":Matches(card,OwnedCard,stamp)?"Acquired":revision>0?"Tracked":"Observed",
            Tagged=tags.Contains(rule.AcquiredTag),Tracked=tags.Contains(rule.TrackedTag),Temporary=tags.Contains(rule.TemporaryTag),
            Count=revision>0?OriginalCount(card,rule,stamp):0,Revision=revision,Play=revision>0&&card.Vars.TryGetValue(CounterPlay,out var play)?play:""};
    }
    private CardReceipt? ReadOriginalCardBook(RoleTable role,ExpeditionFloor floor,JObject disk)
    {
        var key=BookPrefix+OwnerIdentity(role);
        var raw=(string?)disk["GameVars"]?[key];
        if(raw==null)return null;
        var b=JsonConvert.DeserializeObject<CardReceipt>(raw);
        if(b==null||b.Owner!=role.Id||b.Save!=floor.Save||b.Mode!=floor.Mode||b.Cards==null||
            b.Token!=CardToken(b.Owner,b.Save,b.Mode,b.Cards)||b.Cards.Any(m=>m==null||string.IsNullOrEmpty(m.Id)||string.IsNullOrEmpty(m.Definition)||
                m.Life<0||m.Revision<0||m.Absent&&m.Life<1||m.Life>0&&!Guid.TryParseExact(m.Move,"N",out _))||
            b.Cards.Select(m=>m.Id).Distinct(StringComparer.Ordinal).Count()!=b.Cards.Length)
            throw new FormatException("原存档个人卡历史无法核对　"+role.Id);
        return b;
    }
    private void PreserveCardBook(RoleTable role,CardReceipt original)
    {
        var live=role.cardList.Concat(role.UnCardList).Where(c=>c!=null).ToLookup(c=>c.InstanceID,StringComparer.Ordinal);
        foreach(var old in original.Cards)
        {
            var physical=live[old.Id].ToArray();
            if(physical.Length>1||physical.Length==1&&physical[0].data["Id"]!=old.Definition)
                throw new InvalidOperationException("原件已重复或定义改变，等待原角色重新对账　"+old.Id);
            var life=Life(role,old.Id);
            if(life?.Life==old.Life&&old.Life>0&&(life.Move!=old.Move||life.Absent!=old.Absent)||
                old.Absent!=(physical.Length==0)&&(life==null||life.Life<=old.Life||life.Absent!=(physical.Length==0)))
                throw new InvalidOperationException("原受益人缺少这次实际移出或重新取得的凭据　"+old.Id);
            if(life!=null&&life.Absent!=(physical.Length==0))
                throw new InvalidOperationException("原卡的存取凭据与当前位置不同　"+old.Id);
            if(old.Life>0&&(life==null||life.Life<old.Life))
                role.SpecialVarMap[LifeKey(OwnerIdentity(role),old.Id)]=JsonConvert.SerializeObject(old);
            if(physical.Length==0)continue;
            var card=physical[0];string stamp=Stamp(OwnerIdentity(role),card);var version=CounterVersion(card,stamp);
            if(old.Revision>0&&version==old.Revision&&(!Matches(card,CounterPlay,old.Play)||!Matches(card,CounterValue,old.Count.ToString())))
                throw new InvalidOperationException("同一裂痕修订携带不同的原支付或计数，等待核对　"+old.Id);
            if(version<old.Revision)
            {
                card.Vars[CounterOwner]=stamp;card.Vars[CounterRevision]=old.Revision.ToString();
                card.Vars[CounterValue]=old.Count.ToString();card.Vars[CounterPlay]=old.Play;
            }
            var rule=installedPlan!.Expedition!.CardRules!;
            if(old.Kind=="Purified")
            {card.Vars["Aura.Expedition.Purified."+rule.AcquiredTag]=old.Id;AddTag(card,rule.AcquiredTag,false);}
            else if(old.Kind=="Starter"&&!Matches(card,StarterCard,stamp))card.Vars[StarterCard]=stamp;
            else if(old.Kind=="Acquired"&&!Matches(card,OwnedCard,stamp)&&!Purified(rule,card))
            {card.Vars[OwnedCard]=stamp;AddTag(card,rule.AcquiredTag,old.Tagged);}
        }
    }
    private CardReceipt? AuthoritativeCardBook(RoleTable role,ExpeditionFloor floor,JObject? disk=null)
    {
        var key=BookPrefix+OwnerIdentity(role);var save=GameSaveManager.GetNowSave();
        if(save==null||save.GameVars==null)return null;
        if(!save.GameVars.ContainsKey(key)&&!confirmedCards.ContainsKey(role.Id))return null;
        if(confirmedCards.TryGetValue(role.Id,out var cached)&&cached.Save==floor.Save&&cached.Mode==floor.Mode&&
            save.GameVars.TryGetValue(key,out var current)&&cacheEvidence.TryGetValue(key,out var confirmed)&&current==confirmed)return cached;
        return ReadOriginalCardBook(role,floor,disk??WalletNative.ReadAdventure(save).Data);
    }
    private readonly Dictionary<string,string> cacheEvidence=new(StringComparer.Ordinal);
    private static bool GuardPermanentUpload(RoleTable __0)
    {
        var h=ActiveExpedition();
        if(h==null||h.World.IsRemote||h.readingAffixes||__0==null||h.installedPlan?.Expedition?.CardRules==null||
            !Mirror.NetworkServer.active||__0.Id==null)return true;
        if(OriginalUploadOwner!=null&&OriginalUploadOwner!=__0.Id)return false;
        h.readingAffixes=true;
        try
        {
            if(h.ReadFloor() is not ExpeditionFloor f||HoldsRoleForOriginalOperation(__0.Id))return true;
            if(h.AuthoritativeCardBook(__0,f) is CardReceipt prior)h.PreserveCardBook(__0,prior);
            return true;
        }
        catch(Exception e){h.ExpeditionProblem(e);return false;}
        finally{h.readingAffixes=false;}
    }
}
