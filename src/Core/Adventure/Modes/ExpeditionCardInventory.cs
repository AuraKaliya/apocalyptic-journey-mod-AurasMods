using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Data.Save;
using Witch;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    private TimeSpan nextCardFlush;
    private void NormalizeCardInventory(RoleTable role,ExpeditionCardRules rule,ExpeditionFloor floor)
    {
        var original=ExpeditionGrant.PhysicalCards(role);string identity=OwnerIdentity(role);
        var saved=confirmedCards.TryGetValue(role.Id,out var receipt)&&receipt.Save==floor.Save&&receipt.Mode==floor.Mode?
            receipt.Cards.ToDictionary(x=>x.Id,StringComparer.Ordinal):new Dictionary<string,CardMark>();
        bool IsStarter(DataConfig c)=>Matches(c,StarterCard,Stamp(identity,c));
        bool starterEvidence=role.SpecialVarMap.TryGetValue(StarterSet,out var initialSet)&&
            role.SpecialVarMap.TryGetValue(Signature,out var originalSet)&&initialSet==originalSet||original.Any(IsStarter);
        foreach(var c in original)
        {
            string stamp=Stamp(identity,c);bool initial=IsStarter(c);
            if(saved.TryGetValue(c.InstanceID,out var confirmed)&&confirmed.Definition==c.data["Id"]&&confirmed.Revision>CounterVersion(c,stamp))
            {c.Vars[CounterOwner]=stamp;c.Vars[CounterRevision]=confirmed.Revision.ToString();c.Vars[CounterValue]=confirmed.Count.ToString();c.Vars[CounterPlay]=confirmed.Play;}
            if(Purified(rule,c))
            {
                if(ExpeditionGrant.Tags(c).Contains(rule.AcquiredTag)){AddTag(c,rule.AcquiredTag,false);affixDirty=true;}
            }
            else if(!initial&&starterEvidence&&!Matches(c,OwnedCard,stamp))WriteAcquiredTag(role,c,rule,identity);
        }
    }
    internal void TickCardRules()
    {
        if(readingAffixes||ActiveExpedition()!=this||!TracksExpeditionCards(installedPlan?.Expedition)||
            !World.HostAccess.HasLocalPlayer||Singleton<GameRuntimeData>.Instance?.roleTable is not RoleTable role||
            role.Id!=World.LocalMember||FightManager.Instance?.IsFake==true)return;
        ObserveCardCollections(role);
        if(!ReferenceEquals(affixOwner,role)||RuntimeClock.Elapsed<nextCardFlush)return;
        nextCardFlush=RuntimeClock.AfterSeconds(.5);readingAffixes=true;
        try
        {
            if(nativeOpening!=null||ReadFloor() is not ExpeditionFloor floor)return;
            var rule=installedPlan!.Expedition!.CardRules;
            if(!World.IsRemote)ConfirmCardFiles(floor,rule);
            else if(!HoldsRoleForOriginalOperation(role.Id))ApplyCardProjection(role,rule);
        }
        catch(Exception e){ExpeditionProblem(e);}finally{readingAffixes=false;}
    }
}
