using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Witch.Core;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private void TickRanks()
        {
            if(cards.Current is ScopeRef combat&&IsFieldAuthority&&openingEnemies.Count!=0)AdvanceOpeningEnemies(combat);
            if(cards.Current is ScopeRef opening&&openingWindows.TryGetValue(opening,out var local))ObserveOpeningWindow(local);
            if(cards.Current is not ScopeRef scope||!scopes.IsLive(scope)||FightManager.Instance is not FightManager fight||fight.IsFake||
                fight.fightType==FightType.Win||fight.fightType==FightType.Escape||fight.fightType==FightType.Loss)return;
            if(IsFieldAuthority)
            {
                ObserveGearInventory(scope);
                bool changed=false;
                foreach(var declaration in rankTracks.Values.ToArray())
                foreach(string member in RankParty())
                {
                    var original=GetRankMember(scope,declaration,member);if(original==null)continue;
                    rankPublic[(scope,original.Track,member)]=original;
                    if(!rankPrepared.Add((scope,original.Track,member,original.Signature,original.Level,original.Seat+"/"+original.Birth)))continue;
                    try{if(originalRankBattles.Contains(scope))RestoreRankTiers(original);changed=true;}
                    catch(Exception error){RankWarn(scope,member+"/"+original.Track+" "+error.GetBaseException().Message);}
                }
                if(changed)network.ProjectionsChanged();
            }
            foreach(var row in rankPublic.Where(p=>p.Key.Scope.Equals(scope)).ToArray())PresentRank(row.Key,row.Value);
            SettleRankInbox(scope);PumpRankResults(scope);PumpRankProofs(scope);
        }
        private void PresentRank((ScopeRef Scope,string Key,string Player) key,RankView state)
        {
            if(!RankSeat(key.Scope,state.Seat,state.Room,state.Members)||!rankTracks.TryGetValue(key.Key,out var track)||track.Signature!=state.Signature||
                FightManager.Instance?.statuses==null||!FightManager.Instance.statuses.TryGetValue(state.Player,out var raw)||raw==null||
                !Living(FightManager.Instance,raw)||!fieldBodies.TryGetValue((key.Scope,state.Player),out var original)||original.Birth!=state.Birth||
                !ReferenceEquals(original.Status,raw))return;
            try
            {
                var existing=raw.GetBuff(track.Spec.DisplayBuff);
                int previous=existing?.buffConfig?.Level??0;
                if(IsLocalBuffOwner(raw)&&previous!=state.Level)
                {
                    if(state.Level==0){if(existing!=null&&rankMarkers.TryGetValue(key,out var marked)&&ReferenceEquals(marked,existing))raw.RemoveBuff(track.Spec.DisplayBuff);}
                    else if(NativeBuffExists(track.Spec.DisplayBuff))raw.AddBuff(track.Spec.DisplayBuff,state.Level-previous);
                    existing=raw.GetBuff(track.Spec.DisplayBuff);
                }
                if(existing==null)return;
                rankMarkers[key]=existing;
                var branch=track.Spec.Branches.FirstOrDefault(b=>b.Id==state.Branch);if(branch==null||branch.Display.Count==0||existing.buffConfig?.dataConfig is not DataConfig data)return;
                if(GameConfigManager.Instance?.DataConfigCache?.TryGetValue(track.Spec.DisplayBuff,out var prototype)==true&&ReferenceEquals(prototype,data))return;
                if(branch.Display.All(p=>data.data.TryGetValue(p.Key,out var a)&&a==p.Value&&data.Vars.TryGetValue(p.Key,out var b)&&b==p.Value))return;
                var labels=new Dictionary<string,string>(data.data,StringComparer.Ordinal);
                foreach(var line in branch.Display){labels[line.Key]=line.Value;data.Vars[line.Key]=line.Value;}
                data.data=labels;existing.UpdateMsg();
            }
            catch(Exception error){RankWarn(key.Scope,key.Player+"/"+track.Key+" "+error.GetBaseException().Message);}
        }
        private void ClearRankMarker((ScopeRef Scope,string Key,string Player) key)
        {
            if(!rankMarkers.TryGetValue(key,out var marker))return;rankMarkers.Remove(key);
            var unit=marker?.buffConfig?.status;string? id=marker?.buffConfig?.BuffId;
            if(unit==null||id==null||!IsLocalBuffOwner(unit)||!ReferenceEquals(unit.GetBuff(id),marker))return;
            try{unit.RemoveBuff(id);}catch(Exception e){RankWarn(key.Scope,e.GetBaseException().Message);}
        }
        private void ReleaseRanks(ScopeRef scope)
        {
            foreach(var key in openingHands.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())openingHands.Remove(key);
            foreach(var key in openingHandOperations.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())openingHandOperations.Remove(key);
            foreach(var key in openingEnemies.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())EndOpeningEnemy(key,"BattleClosed");
            openingClosedAtHost.RemoveWhere(k=>k.Scope.Equals(scope));
            originalRankBattles.Remove(scope);
            foreach(var k in pastRankRules.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())pastRankRules.Remove(k);
            foreach(var k in rankHistory.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())rankHistory.Remove(k);
            foreach(var k in seatRanks.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())seatRanks.Remove(k);
            foreach(var k in rankRoster.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())rankRoster.Remove(k);
            foreach(var k in rankViews.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())rankViews.Remove(k);
            foreach(var k in rankPublic.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())rankPublic.Remove(k);
            foreach(var k in rankMarkers.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())ClearRankMarker(k);
            foreach(var k in rankOpeningHealth.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())rankOpeningHealth.Remove(k);
            foreach(var k in rankPlays.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())rankPlays.Remove(k);
            foreach(var k in rankProofs.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())rankProofs.Remove(k);
            foreach(var k in rankPayments.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())rankPayments.Remove(k);
            foreach(var k in rankPendingProofs.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())rankPendingProofs.Remove(k);
            foreach(var k in rankOrders.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())rankOrders.Remove(k);
            foreach(var k in rankInbox.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())rankInbox.Remove(k);
            foreach(var k in rankOutbox.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())rankOutbox.Remove(k);
            foreach(var k in rankResults.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())rankResults.Remove(k);
            foreach(var k in rankHead.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())rankHead.Remove(k);
            foreach(var k in rankRead.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())rankRead.Remove(k);
            rankEvents.RemoveWhere(k=>k.Scope.Equals(scope));rankWarnings.RemoveWhere(k=>k.Scope.Equals(scope));rankPrepared.RemoveWhere(k=>k.Scope.Equals(scope));
        }
    }
}
