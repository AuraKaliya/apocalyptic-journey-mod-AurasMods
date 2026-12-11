using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        private sealed class SeenRound
        {
            internal ScopeRef Battle;
            internal FightManager Fight=null!;
            internal IStatusManager Actor=null!;
            internal int Sequence;
            internal string[] Physical=Array.Empty<string>();
            internal readonly Dictionary<string,CardZone> Zones=new Dictionary<string,CardZone>(StringComparer.Ordinal);
            internal bool Applied;
        }
        private sealed class LossOrder
        {
            public string Level="",Actor="",Operation="",Recipient="";
            public int Round,Amount;
        }
        private readonly Dictionary<(string actor,int round),SeenRound> localRounds=new Dictionary<(string,int),SeenRound>();
        private readonly Dictionary<string,(IStatusManager actor,int round)> actionNumbers=new Dictionary<string,(IStatusManager,int)>(StringComparer.Ordinal);
        private readonly Dictionary<(string player,string actor,int round),LossOrder> cardLoss=new Dictionary<(string,string,int),LossOrder>();
        private readonly Dictionary<(string actor,int round),LossOrder> pendingLoss=new Dictionary<(string,int),LossOrder>();
        private ScopeRef? lossBattle;
        private static bool Eligible(CardZone zone)=>zone==CardZone.Hand||zone==CardZone.DrawPile||zone==CardZone.Discard;
        private static void CaptureActorRound(string __0)
        {
            if(__0==null||!__0.StartsWith("StartRound",StringComparison.Ordinal)||__0.StartsWith("StartRoundEnd",StringComparison.Ordinal))return;
            var route=CurrentRoute(out var h);
            if(route?.Finale==null||h!.World.EncounterBattle is not ScopeRef battle||FightManager.Instance is not FightManager fight||fight.IsFake||
                h.World.EncounterCards?.Source is not Aura.Core.Combat.Cards.ICombatCardHost cards)return;
            string actor=__0.Substring("StartRound".Length);
            if(!fight.statuses.TryGetValue(actor,out var unit)||unit?.fatherObject is not Enemy foe||foe.dataConfig?.data==null||
                !foe.dataConfig.data.TryGetValue("Id",out string id)||!route.Encounters.Any(e=>e.Enemy==id))return;
            try
            {
                if(!h.lossBattle.Equals(battle)){h.ResetPrivateCards();h.lossBattle=battle;}
                h.actionNumbers.TryGetValue(actor,out var old);
                int sequence=checked(old.round+1);
                var seen=new SeenRound{Battle=battle,Fight=fight,Actor=unit,Sequence=sequence};
                foreach(var c in cards.Read(h.World.HostAccess.LocalPlayer).Cards.Where(c=>Eligible(c.Zone)))seen.Zones.Add(c.Id,c.Zone);
                seen.Physical=seen.Zones.Keys.ToArray();
                h.actionNumbers[actor]=(unit,sequence);h.localRounds[(actor,sequence)]=seen;
                if(h.pendingLoss.TryGetValue((actor,sequence),out var order))h.ApplyPrivateLoss(order);
            }
            catch(Exception ex){Diag.For(h.World.Log, "mode.encounter-card-unverified")?.Write(("actor", actor), ("reason", ex.GetBaseException()));}
        }
        private void SchedulePrivateRemoval(ScriptExecutor executor,int amount)
        {
            string actor=executor.Self.InstanceId;
            if(World.IsRemote||World.EncounterBattle is not ScopeRef battle||!lossBattle.Equals(battle)||!actionNumbers.TryGetValue(actor,out var at)||
                !localRounds.TryGetValue((actor,at.round),out var round)||
                !ReferenceEquals(round.Actor,executor.Self)||!ReferenceEquals(round.Fight,FightManager.Instance))throw new InvalidOperationException("The actor's original private-card round was not observed.");
            var originalMembers=World.NativeFinaleMembers();
            if(originalMembers.Length==0)throw new InvalidOperationException("The original native encounter roster could not be verified.");
            foreach(var player in originalMembers)
            {
                string operation=AtomicFileStore.Key(World.CurrentSave+"\n"+battle.InstanceId+"\n"+battle.Generation+"\n"+actor+"\n"+round.Sequence+"\n"+player);
                var order=new LossOrder{Actor=actor,Level=round.Fight.level,Operation=operation,Recipient=player,Round=round.Sequence,Amount=amount};
                cardLoss[(player,actor,round.Sequence)]=order;if(player==World.LocalMember)ApplyPrivateLoss(order);
            }
            World.PublishFinale();
        }
        internal void SnapshotCardLoss(ScopeRef battle,string recipient,Dictionary<string,string> rows)
        {
            if(!battle.Equals(lossBattle))return;
            foreach(var row in cardLoss.Where(x=>x.Key.player==recipient))rows["encounter.cards."+row.Key.actor+"."+row.Key.round]=JsonConvert.SerializeObject(row.Value,Formatting.None);
        }
        internal void ReceiveCardLoss(ScopeRef battle,IReadOnlyDictionary<string,string?> delta)
        {
            if(!World.IsRemote||!battle.Equals(World.EncounterBattle))return;
            if(!lossBattle.Equals(battle)){ResetPrivateCards();lossBattle=battle;}
            foreach(var item in delta.Where(p=>p.Key.StartsWith("encounter.cards.",StringComparison.Ordinal)&&p.Value!=null))
            {
                var order=JsonConvert.DeserializeObject<LossOrder>(item.Value!);
                if(order==null||order.Recipient!=World.LocalMember||order.Amount<0||order.Amount>64||order.Round<1||order.Operation.Length!=64||
                    item.Key!="encounter.cards."+order.Actor+"."+order.Round||FightManager.Instance?.level!=order.Level)continue;
                pendingLoss[(order.Actor,order.Round)]=order;ApplyPrivateLoss(order);
            }
        }
        private void ApplyPrivateLoss(LossOrder order)
        {
            if(!localRounds.TryGetValue((order.Actor,order.Round),out var round)||!round.Battle.Equals(World.EncounterBattle)||
                round.Applied||!ReferenceEquals(round.Fight,FightManager.Instance)||round.Fight.level!=order.Level||
                !round.Fight.statuses.TryGetValue(order.Actor,out var actor)||!ReferenceEquals(round.Actor,actor)||World.EncounterCards?.Source is not Aura.Core.Combat.Cards.ICombatCardHost cards)return;
            round.Applied=true;pendingLoss.Remove((order.Actor,order.Round));
            int applied=0;
            try
            {
                var targets=round.Physical.OrderBy(id=>AtomicFileStore.Key(order.Operation+"\n"+id),StringComparer.Ordinal).Take(order.Amount).ToArray();
                foreach(var id in targets)
                {
                    var slot=cards.Read(World.HostAccess.LocalPlayer).Find(id);
                    if(slot==null||slot.Zone!=round.Zones[id]||cards is not Aura.Core.Combat.Cards.NativeCombatCards native)continue;
                    if(native.BurnEncounterCard(id,slot.Zone))applied++;
                }
                cards.RefreshCosts();
                Diag.For(World.Log, "mode.encounter-cards")?.Write(
                    ("owner", World.LocalMember), ("operation", order.Operation), ("selected", targets.Length),
                    ("removed", applied));
            }
            catch(Exception ex){Diag.For(World.Log, "mode.encounter-card-unverified")?.Write(
                ("owner", World.LocalMember), ("operation", order.Operation), ("removed", applied),
                ("reason", ex.GetBaseException()));}
        }
        internal void ReleasePrivateCards(ScopeRef battle)
        {if(lossBattle.Equals(battle)){lossBattle=null;ResetPrivateCards();}}
        private void ResetPrivateCards(){cardLoss.Clear();pendingLoss.Clear();localRounds.Clear();actionNumbers.Clear();}
    }
}
