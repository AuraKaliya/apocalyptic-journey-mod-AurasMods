using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Data.Save;
using HarmonyLib;
using Witch;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class AdventureModeService
{
    private static Result<Unit> ValidateCardRules(ModeExpedition mode)
    {
        var rule=mode.CardRules;if(rule==null)return Ok();
        bool Token(string s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=160&&!s.Any(c=>char.IsControl(c)||char.IsWhiteSpace(c)||"|,，;；".Contains(c));
        var names=new[]{rule.AcquiredTag,rule.TrackedTag,rule.TemporaryTag};
        if(names.Any(n=>!Token(n))||names.Distinct(StringComparer.Ordinal).Count()!=3||rule.Threshold<1||rule.Threshold>1000)
            return No(CoreErrorCode.InvalidInput,"永久收牌、裂痕或临时标签声明无效。");
        return Ok();
    }
}

internal sealed partial class NativeModes
{
    private const string StarterCard="Aura.Expedition.StartingCard", OwnedCard="Aura.Expedition.OwnedCard", StarterSet="Aura.Expedition.StartingSet";
    private RoleTable? affixOwner;
    private ObservableCollection<DataConfig>? ownedDeck,ownedReserve;
    private readonly HashSet<string> observedOwned=new(StringComparer.Ordinal);
    private readonly Dictionary<string,DataConfig> previousPhysical=new(StringComparer.Ordinal);
    private bool readingAffixes,affixDirty;
    private string observedSave="";
    // Native inventory identity is independent from the optional affix rules.
    // With no affixes we record only cards already marked by a deferred delivery.
    internal static bool TracksExpeditionCards(ModeExpedition? expedition)=>
        expedition?.CardRules!=null||expedition?.Choices!=null;

    private void AttachCardRules()
    {
        patches.Patch(AccessTools.PropertyGetter(typeof(RoleTable),"Instance"),postfix:new HarmonyMethod(typeof(NativeModes),nameof(ObserveOwnedRole)));
        patches.Patch(AccessTools.Method(typeof(GameSaveManager),nameof(GameSaveManager.UpdateRoles)),prefix:new HarmonyMethod(typeof(NativeModes),nameof(ObserveOwnedRoleSave)));
        patches.Patch(AccessTools.Method(typeof(PlayerManager),nameof(PlayerManager.CmdSyncRoleTable)),prefix:new HarmonyMethod(typeof(NativeModes),nameof(ObserveOwnedRoleSave)));
        foreach(var site in new[]{AccessTools.Method(typeof(GameServer),nameof(GameServer.ReceiveRoleTable)),AccessTools.Method(typeof(GameSaveManager),nameof(GameSaveManager.UpdateRoles))})
            patches.Patch(site,prefix:new HarmonyMethod(typeof(NativeModes),nameof(GuardPermanentUpload)));
        AttachCrackRules();
    }
    private static void ObserveOwnedRole(RoleTable __result)
    {
        var h=current;if(h==null||h.readingAffixes||__result==null||!h.World.HostAccess.HasLocalPlayer||__result.Id!=h.World.LocalMember)return;
        h.ObserveCardCollections(__result);
    }
    private static void ObserveOwnedRoleSave(RoleTable __0)
    {
        if(__0!=null&&ReferenceEquals(Singleton<GameRuntimeData>.Instance?.roleTable,__0))ObserveOwnedRole(__0);
    }
    private string OwnerIdentity(RoleTable role)=>AtomicFileStore.Key(World.CurrentSave+"\n"+installedPlan!.ModeId+"\n"+role.Id);
    private static string Stamp(string identity,DataConfig c)=>identity+"/"+c.InstanceID;
    internal static void MarkPreparedCard(RoleTable role,OpeningOrder order,DataConfig card)
    {
        var h=ActiveExpedition();
        if(h?.installedPlan?.Expedition?.CardRules==null||h.installedPlan.ModeId!=order.Mode||
            order.Save!=h.World.CurrentSave||order.Player!=role.Id)return;
        // Stamp before ObservableCollection reports the insertion, including resumed partial replacements.
        card.Vars[StarterCard]=Stamp(h.OwnerIdentity(role),card);
        role.SpecialVarMap[StarterSet]=role.SpecialVarMap.TryGetValue(Signature,out var start)?start:order.Signature;
    }
    private void MarkStarterCards(RoleTable role,PreparedStart p)
    {
        if(p.Plan.Expedition?.MinimumOriginCap is >0 and var limit)
        {
            role.MainVarUpperBound=Math.Max(role.MainVarUpperBound,limit);
            role.SecondaryVarUpperBound=Math.Max(role.SecondaryVarUpperBound,limit);
            role.OtherVarUpperBound=Math.Max(role.OtherVarUpperBound,limit);
        }
        if(p.Plan.Expedition?.CardRules==null||role.SpecialVarMap.TryGetValue(StarterSet,out var done)&&done==p.Identity)return;
        var identity=AtomicFileStore.Key(World.CurrentSave+"\n"+p.Plan.ModeId+"\n"+role.Id);
        foreach(var card in ExpeditionGrant.PhysicalCards(role))card.Vars[StarterCard]=Stamp(identity,card);
        role.SpecialVarMap[StarterSet]=p.Identity;
    }
    private static bool Matches(DataConfig card,string key,string value)=>card.Vars.TryGetValue(key,out var seen)&&seen==value;
    private static string[] Words(string? text)=>(text??"").Split(new[]{'|',',','，',';','；',' ','\r','\n','\t'},StringSplitOptions.RemoveEmptyEntries);
    private void UnbindCardCollections()
    {
        if(ownedDeck!=null)ownedDeck.CollectionChanged-=OwnedCardChanged;
        if(ownedReserve!=null)ownedReserve.CollectionChanged-=OwnedCardChanged;
        affixOwner=null;ownedDeck=ownedReserve=null;observedSave="";affixDirty=false;observedOwned.Clear();previousPhysical.Clear();
    }
    private void ObserveCardCollections(RoleTable role)
    {
        if(readingAffixes||ActiveExpedition()!=this||!TracksExpeditionCards(installedPlan?.Expedition)||!role.IsStarted||
            !ReferenceEquals(Singleton<GameRuntimeData>.Instance?.roleTable,role))return;
        readingAffixes=true;
        try
        {
            var save=World.CurrentSave;
            if(string.IsNullOrEmpty(save)||ReferenceEquals(affixOwner,role)&&observedSave==save&&ReferenceEquals(ownedDeck,role.cardList)&&
                ReferenceEquals(ownedReserve,role.UnCardList))return;
            UnbindCardCollections();affixOwner=role;observedSave=save;ownedDeck=role.cardList;ownedReserve=role.UnCardList;
            foreach(var c in ownedDeck.Concat(ownedReserve))if(c!=null&&!string.IsNullOrEmpty(c.InstanceID))observedOwned.Add(c.InstanceID);
            foreach(var c in ExpeditionGrant.PhysicalCards(role))previousPhysical[c.InstanceID]=c;
            ownedDeck.CollectionChanged+=OwnedCardChanged;ownedReserve.CollectionChanged+=OwnedCardChanged;
        }
        finally{readingAffixes=false;}
    }
    private void OwnedCardChanged(object? sender,NotifyCollectionChangedEventArgs change)
    {
        var role=affixOwner;var rule=installedPlan?.Expedition?.CardRules;
        if(readingAffixes||role==null||ActiveExpedition()!=this||!ReferenceEquals(role,Singleton<GameRuntimeData>.Instance?.roleTable)||
            !ReferenceEquals(ownedDeck,role.cardList)||!ReferenceEquals(ownedReserve,role.UnCardList)||World.CurrentSave!=observedSave||
            nativeOpening!=null||change.Action==NotifyCollectionChangedAction.Move)return;
        var live=ExpeditionGrant.PhysicalCards(role).ToDictionary(c=>c.InstanceID,StringComparer.Ordinal);
        foreach(var old in previousPhysical.Where(p=>!live.ContainsKey(p.Key)).ToArray())
        {
            if(!role.cardList.Concat(role.UnCardList).Any(c=>c!=null&&c.InstanceID==old.Key)&&(rule!=null||Life(role,old.Key)!=null))
                ObserveCardLife(role,old.Value,rule,true);
            previousPhysical.Remove(old.Key);
        }
        foreach(var card in live.Values)
        {
            if(previousPhysical.TryGetValue(card.InstanceID,out var same)&&ReferenceEquals(same,card))continue;
            previousPhysical[card.InstanceID]=card;
            if(rule==null)
            {
                if(Life(role,card.InstanceID)!=null)ObserveCardLife(role,card,null,false);
                continue;
            }
            bool fresh=observedOwned.Add(card.InstanceID);var identity=OwnerIdentity(role);
            if(fresh&&!Matches(card,StarterCard,Stamp(identity,card))&&!Matches(card,OwnedCard,Stamp(identity,card))&&!Purified(rule,card))WriteAcquiredTag(role,card,rule,identity);
            ObserveCardLife(role,card,rule,false);
        }
    }
    private static bool Purified(ExpeditionCardRules r,DataConfig card)=>Matches(card,"Aura.Expedition.Purified."+r.AcquiredTag,card.InstanceID);
    private void WriteAcquiredTag(RoleTable owner,DataConfig card,ExpeditionCardRules rule,string identity)
    {
        if(!ExpeditionGrant.Tags(card).Contains(rule.AcquiredTag))
        {
            AddTag(card,rule.AcquiredTag,true);
            if(FightManager.Instance!=null&&FightCardManager.Instance.CardTags.TryGetValue(card,out var battleTags))battleTags.Add(rule.AcquiredTag);
        }
        if(!Matches(card,OwnedCard,Stamp(identity,card)))card.Vars[OwnedCard]=Stamp(identity,card);
        affixDirty=true;Diag.For(World.Log, "mode.expedition-card-acquired")?.Write(("player", owner.Id), ("card", card.InstanceID), ("tag", rule.AcquiredTag));
    }
}
