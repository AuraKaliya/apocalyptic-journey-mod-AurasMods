using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json.Linq;
using Witch;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    private DateTime nextCardFlush;
    private static bool HistoricalStarter(DataConfig card,ExpeditionLegacyTags old)=>card.Vars.TryGetValue(old.StarterInstance,out var original)?
        original==card.InstanceID:card.Vars.TryGetValue(old.Markers,out var markers)&&Words(markers).Contains(old.StarterMarker,StringComparer.Ordinal);
    private static string PlayerScopeKey(string player)=>new string(player.Select(c=>char.IsLetterOrDigit(c)||c=='_'||c=='-'?c:'_').ToArray());
    private HashSet<string> HistoricalPurifications(RoleTable role,ExpeditionFloor floor,ExpeditionLegacyTags old)
    {
        var result=new HashSet<string>(StringComparer.Ordinal);
        var prefix=OriginalChoicePrefix(floor);var save=GameSaveManager.GetNowSave();
        if(prefix==null||save?.GameVars==null||!save.GameVars.TryGetValue(prefix+"Ledger",out var raw))return result;
        if(JObject.Parse(raw)["Entries"] is not JArray entries||entries.Any(x=>x.Type!=JTokenType.String))
            throw new FormatException("旧个人净化账无法解析，保留原卡状态。");
        var owner="milestone:player:"+PlayerScopeKey(role.Id)+":floor:";
        const string solo="milestone:player:solo:floor:";
        string choice=":result:"+old.CleanupOption+"_";
        foreach(var item in entries.Values<string>().OfType<string>())
        {
            var head=item.StartsWith(owner,StringComparison.Ordinal)?owner:save.roleTable?.Count==1&&item.StartsWith(solo,StringComparison.Ordinal)?solo:null;
            if(head==null)continue;
            int suffix=item.IndexOf(choice,head.Length,StringComparison.Ordinal);
            if(suffix<0||!int.TryParse(item.Substring(head.Length,suffix-head.Length),out var level)||level<1)continue;
            var id=item.Substring(suffix+choice.Length);if(Guid.TryParse(id,out _))result.Add(id);
        }
        return result;
    }
    private void NormalizeCardInventory(RoleTable role,ExpeditionCardRules rule,ExpeditionFloor floor)
    {
        var original=ExpeditionGrant.PhysicalCards(role);string identity=OwnerIdentity(role);
        var old=rule.Legacy;var receipts=old!=null?HistoricalPurifications(role,floor,old):new HashSet<string>();
        bool legacy=old!=null&&OriginalChoicePrefix(floor)!=null;
        var saved=confirmedCards.TryGetValue(role.Id,out var receipt)&&receipt.Save==floor.Save&&receipt.Mode==floor.Mode?
            receipt.Cards.ToDictionary(x=>x.Id,StringComparer.Ordinal):new Dictionary<string,CardMark>();
        bool IsStarter(DataConfig c)=>Matches(c,StarterCard,Stamp(identity,c))||old!=null&&HistoricalStarter(c,old);
        // A current-format starter stamp on the role certifies every original starter instance. In an older
        // inventory only the former explicit starter evidence is sufficient to classify previously unseen cards.
        bool starterEvidence=role.SpecialVarMap.TryGetValue(StarterSet,out var initialSet)&&
            role.SpecialVarMap.TryGetValue(Signature,out var originalSet)&&initialSet==originalSet||original.Any(IsStarter);
        foreach(var c in original)
        {
            string stamp=Stamp(identity,c);bool initial=IsStarter(c);
            if(saved.TryGetValue(c.InstanceID,out var confirmed)&&confirmed.Definition==c.data["Id"]&&confirmed.Revision>CounterVersion(c,stamp))
            {c.Vars[CounterOwner]=stamp;c.Vars[CounterRevision]=confirmed.Revision.ToString();c.Vars[CounterValue]=confirmed.Count.ToString();c.Vars[CounterPlay]=confirmed.Play;}
            bool oldInput=legacy&&old!=null&&!c.Vars.ContainsKey(CounterOwner)&&!Matches(c,OwnedCard,stamp);
            if(oldInput&&ExpeditionGrant.Tags(c).Contains(old!.TrackedTag))
            {AddTag(c,old.TrackedTag,false);AddTag(c,rule.TrackedTag,true);}
            bool oldTemporary=false;
            if(oldInput&&old!=null&&c.Vars.TryGetValue(old.Markers,out var words)&&Words(words).Contains(old.TemporaryMarker,StringComparer.Ordinal))
            {
                var tags=ExpeditionGrant.Tags(c).ToHashSet(StringComparer.Ordinal);
                // Native permanent Fragmented remains when provided by the underlying definition.
                if(!Words(c.data.TryGetValue("Tag",out var native)?native:"").Contains(rule.TemporaryTag))tags.Remove(rule.TemporaryTag);
                tags.Add(rule.TrackedTag);c.Vars["Tag"]=string.Join("|",tags);c.Vars[old.Counter]="0";oldTemporary=true;
                c.Vars[old.Markers]=string.Join(",",Words(words).Where(x=>x!=old.TemporaryMarker));affixDirty=true;
            }
            if(oldInput&&(oldTemporary||Cracked(rule,ExpeditionGrant.Tags(c))))
            {
                int n=0;if(!oldTemporary&&c.Vars.TryGetValue(old!.Counter,out var raw)&&!int.TryParse(raw,out n))
                    throw new FormatException("旧裂痕计数无法按原物理牌读取　"+c.InstanceID);
                c.Vars[CounterOwner]=stamp;c.Vars[CounterValue]=Math.Clamp(n,0,rule.Threshold-1).ToString();c.Vars[CounterRevision]="1";
                c.Vars[CounterPlay]=AtomicFileStore.Key(stamp+"\nlegacy-crack").Substring(0,32);affixDirty=true;
            }
            if(receipts.Contains(c.InstanceID)||Purified(rule,c))
            {
                if(ExpeditionGrant.Tags(c).Contains(rule.AcquiredTag)){AddTag(c,rule.AcquiredTag,false);affixDirty=true;}
                if(!Matches(c,"Aura.Expedition.Purified."+rule.AcquiredTag,c.InstanceID))
                {c.Vars["Aura.Expedition.Purified."+rule.AcquiredTag]=c.InstanceID;affixDirty=true;}
            }
            else if(initial)
            {
                if(!Matches(c,StarterCard,stamp)){c.Vars[StarterCard]=stamp;affixDirty=true;}
            }
            else if(starterEvidence&&!Matches(c,OwnedCard,stamp))WriteAcquiredTag(role,c,rule,identity);
        }
    }
    internal void TickCardRules()
    {
        if(readingAffixes||ActiveExpedition()!=this||installedPlan?.Expedition?.CardRules is not ExpeditionCardRules rule||
            !World.HostAccess.HasLocalPlayer||Singleton<GameRuntimeData>.Instance?.roleTable is not RoleTable role||
            role.Id!=World.LocalMember||FightManager.Instance?.IsFake==true)return;
        ObserveCardCollections(role);
        if(!ReferenceEquals(affixOwner,role)||DateTime.UtcNow<nextCardFlush)return;
        nextCardFlush=DateTime.UtcNow.AddSeconds(.5);readingAffixes=true;
        try
        {
            if(nativeOpening!=null||ReadFloor() is not ExpeditionFloor floor)return;
            if(!World.IsRemote)ConfirmCardFiles(floor,rule);
            else if(!HoldsRoleForOriginalOperation(role.Id))ApplyCardProjection(role,rule);
        }
        catch(Exception e){ExpeditionProblem(e);}finally{readingAffixes=false;}
    }
}
