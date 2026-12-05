using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Newtonsoft.Json;

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        private enum Relation { Self, Ally, Opponent }
        private sealed class TargetPoint
        {
            public string Id="",Token="";
            public Relation Relation;
        }
        private sealed class IntentRow
        {
            public string Card="";
            public int DeckIndex;
            public bool Skipped;
            public TargetPoint[] Original=Array.Empty<TargetPoint>(),Selected=Array.Empty<TargetPoint>();
            public TargetPoint? Primary;
        }
        private sealed class PlannedTargets
        {
            internal readonly IStatusManager? Primary;
            internal readonly List<IStatusManager> Objects;
            internal readonly OtherObj Basis;
            internal TargetPoint[]? Sources;
            internal PlannedTargets(ObjectCard card,OtherObj basis)
            {Primary=card.dataConfig.scriptExecutor.Target;Objects=card.dataConfig.scriptExecutor.Object.Where(s=>s!=null).ToList();Basis=basis;}
            internal void Restore(ObjectCard card)
            {
                var executor=card.dataConfig.scriptExecutor;
                if(Executing(card))return;
                executor.Object=Objects.OfType<StatusManager>().Where(Alive).Cast<IStatusManager>().ToList();
                executor.Target=Primary is StatusManager target&&Alive(target)?target:null;
            }
        }
        private readonly Dictionary<ObjectCard,PlannedTargets> originalTargets=new Dictionary<ObjectCard,PlannedTargets>();
        private static bool Redirected(WireUnit d)=>d.ControlSlots>0||d.FormSlots>0&&(d.Traits&BorrowedTraits.Actions)!=0;
        private string TargetToken(ScopeRef battle,StatusManager status)
        {
            if(status.fatherObject is not OtherObj other)return "";
            var state=snapshot(battle);
            var unit=state.IsSuccess?state.Value.Units.FirstOrDefault(u=>!u.Dead&&u.InstanceId==status.InstanceId):null;
            return unit==null?"":BindCardTarget(battle,unit,other)?.Token??"";
        }
        private TargetPoint Point(ScopeRef battle,StatusManager target,Relation relation)=>
            new TargetPoint{Id=target.InstanceId,Token=TargetToken(battle,target),Relation=relation};
        private StatusManager? ResolvePoint(ScopeRef battle,TargetPoint point)
        {
            if(!FightManager.Instance.statuses.TryGetValue(point.Id,out var target)||!Alive(target))return null;
            return point.Token.Length==0||TargetToken(battle,target)==point.Token?target:null;
        }
        private static StatusManager? NativeFallback(OtherObj obj)
            =>obj is Enemy?FightPlayer.Instance?.Status as StatusManager:EnemyManager.Instance?.enemyList.FirstOrDefault(e=>e!=null)?.Status as StatusManager;
        private TargetPoint[] SourcePoints(Actor actor,PlannedTargets draft,StatusManager? fallback)
        {
            if(draft.Sources!=null)return draft.Sources;
            var statuses=draft.Objects.OfType<StatusManager>().ToList();
            if(statuses.Count==0&&(draft.Primary as StatusManager??fallback) is StatusManager first)statuses.Add(first);
            var side=draft.Basis==null?actor.Data.Team:NaturalSide((StatusManager)draft.Basis.Status);
            return draft.Sources=statuses.Where(s=>s!=null).Select(s=>Point(actor.Unit.Battle,s,ReferenceEquals(s,draft.Basis?.Status)?Relation.Self:
                NaturalSide(s)==side?Relation.Ally:Relation.Opponent)).ToArray();
        }
        private List<IStatusManager>? Choose(Actor actor,TargetPoint[] points,CombatTeam side,CompanionTargetPolicy policy)
        {
            if(points.Length==0)return null;
            var selected=new List<IStatusManager>(points.Length);
            foreach(var point in points)
            {
                var wanted=point.Relation==Relation.Opponent?Opposite(side):side;
                var target=point.Relation==Relation.Self?actor.Model?.Status as StatusManager:ResolvePoint(actor.Unit.Battle,point);
                if(!Alive(target)||point.Relation!=Relation.Self&&EffectiveSide(target!)!=wanted)target=null;
                if(target==null&&policy==CompanionTargetPolicy.Reselect&&point.Relation!=Relation.Self)
                    target=FightManager.Instance.statuses.Values.Where(s=>Alive(s)&&!ReferenceEquals(s,actor.Model?.Status)&&EffectiveSide(s)==wanted&&!selected.Contains(s))
                        .OrderBy(s=>s.InstanceId,StringComparer.Ordinal).FirstOrDefault();
                if(target==null)return null;
                selected.Add(target);
            }
            return selected;
        }
        private static int DeckIndex(OtherObj model,ObjectCard card)=>NativeCompanions.Deck(model.FightAction).IndexOf(card);
        private static void ShowTargets(ObjectCard card,List<IStatusManager>? selected)
        {
            if(Executing(card))return;
            var executor=card.dataConfig.scriptExecutor;
            executor.Object=selected??new List<IStatusManager>();executor.Target=selected?.FirstOrDefault();
        }
        private static bool Executing(ObjectCard card)
        {
            for(var call=activeCall;call!=null;call=call.Previous)if(ReferenceEquals(call.Card,card))return true;
            return false;
        }
        internal void BeforeNativeSelection(OtherObj model)
        {
            if(!scopes.IsAuthority||model==null||model.Status?.state==IStatusManager.State.NoAction)return;
            foreach(var pair in originalTargets.Where(p=>ReferenceEquals(p.Key.status,model.Status)).ToArray())
            {
                if(Executing(pair.Key))continue;
                pair.Value.Restore(pair.Key);originalTargets.Remove(pair.Key);
            }
        }
        internal void ReviewIntent(OtherObj model,bool freshNative=false,OtherObj? borrowedFrom=null)
        {
            if(model==null||model.FightAction==null||Battle is not ScopeRef b||!actors.TryGetValue((b,model.InstanceId),out var actor)||
                actor.Data.Retired||!ReferenceEquals(actor.Model,model))return;
            var data=actor.Data;
            var cards=model.ActionCards.Where(c=>c?.dataConfig?.scriptExecutor!=null).Distinct().ToArray();
            if(freshNative&&scopes.IsAuthority)foreach(var card in cards.Where(c=>!Executing(c)))originalTargets.Remove(card);
            if(!Redirected(data))
            {
                var restored=new List<IntentRow>();
                foreach(var card in cards)
                    if(originalTargets.TryGetValue(card,out var prior))
                    {
                        prior.Restore(card);originalTargets.Remove(card);
                        restored.Add(new IntentRow{Card=card.dataConfig.data["Id"],DeckIndex=DeckIndex(model,card),
                            Selected=prior.Objects.OfType<StatusManager>().Where(Alive).Select(s=>Point(b,s,Relation.Ally)).ToArray(),
                            Primary=prior.Primary is StatusManager primary&&Alive(primary)?Point(b,primary,Relation.Ally):null});
                    }
                if(scopes.IsAuthority)
                {
                    if(restored.Count!=0){data.Intent=restored.ToArray();dirty=true;NativeCompanions.RefreshArrows(model);}
                    else if(freshNative&&data.Intent.Length!=0){data.Intent=Array.Empty<IntentRow>();dirty=true;}
                }
                else if(data.Intent.Length!=0)
                {
                    foreach(var card in cards)
                    {
                        var restoredRow=data.Intent.FirstOrDefault(i=>i.Card==card.dataConfig.data["Id"]&&i.DeckIndex==DeckIndex(model,card));
                        if(restoredRow==null||Executing(card))continue;
                        card.dataConfig.scriptExecutor.Object=ReceivedTargets(b,restoredRow)??new List<IStatusManager>();
                        card.dataConfig.scriptExecutor.Target=restoredRow.Primary==null?null:ResolvePoint(b,restoredRow.Primary);
                    }
                    NativeCompanions.RefreshArrows(model);
                }
                return;
            }
            if(!scopes.IsAuthority)
            {
                foreach(var card in cards)
                {
                    var row=data.Intent.FirstOrDefault(i=>i.Card==card.dataConfig.data["Id"]&&i.DeckIndex==DeckIndex(model,card));
                    if(row==null)continue;
                    ShowTargets(card,ReceivedTargets(b,row));
                }
                NativeCompanions.RefreshArrows(model);return;
            }
            var queued=new HashSet<int>(model.FightAction.CaptureIntent().CardIndexes);
            var next=new List<IntentRow>();
            foreach(var card in cards.Where(c=>queued.Contains(DeckIndex(model,c))))
            {
                if(borrowedFrom!=null&&originalTargets.ContainsKey(card))originalTargets.Remove(card);
                if(!originalTargets.TryGetValue(card,out var draft)){draft=new PlannedTargets(card,borrowedFrom??model);originalTargets[card]=draft;}
                var source=SourcePoints(actor,draft,NativeFallback(draft.Basis));
                var policy=data.ControlSlots>0?data.TargetPolicy:CompanionTargetPolicy.Reselect;
                var legal=Choose(actor,source,data.Side,policy);
                var row=new IntentRow{Card=card.dataConfig.data["Id"],DeckIndex=DeckIndex(model,card),Original=source,Skipped=legal==null};
                if(legal!=null)row.Selected=legal.Cast<StatusManager>().Select((s,i)=>Point(b,s,source[i].Relation)).ToArray();
                next.Add(row);ShowTargets(card,legal);
            }
            var rows=next.ToArray();
            if(JsonConvert.SerializeObject(data.Intent)!=JsonConvert.SerializeObject(rows)){data.Intent=rows;dirty=true;}
            NativeCompanions.RefreshArrows(model);
        }
        private List<IStatusManager>? ReceivedTargets(ScopeRef battle,IntentRow row)
        {
            if(row.Skipped)return null;var exact=new List<IStatusManager>();
            foreach(var point in row.Selected){var target=ResolvePoint(battle,point);if(target==null)return null;exact.Add(target);}
            return exact;
        }
        private List<IStatusManager>? ActionTargets(Actor actor,ObjectCard card,StatusManager? fallback,CombatTeam side,CompanionTargetPolicy policy)
        {
            var model=actor.Model;if(model==null)return null;
            var row=actor.Data.Intent.FirstOrDefault(r=>r.DeckIndex==DeckIndex(model,card)&&r.Card==card.dataConfig.data["Id"]);
            if(row!=null)
            {
                if(actor.Data.ControlSlots==0)policy=CompanionTargetPolicy.Reselect;
                var chosen=ReceivedTargets(actor.Unit.Battle,row);
                if(chosen!=null&&row.Selected.Select((p,i)=>p.Relation==Relation.Self||
                    EffectiveSide((StatusManager)chosen[i])==(p.Relation==Relation.Opponent?Opposite(side):side)).All(v=>v))return chosen;
                return Choose(actor,row.Original,side,policy);
            }
            if(!scopes.IsAuthority)return null;
            if(!originalTargets.TryGetValue(card,out var draft)){draft=new PlannedTargets(card,model);originalTargets[card]=draft;}
            return Choose(actor,SourcePoints(actor,draft,fallback),side,policy);
        }
        // Original UseScript can call SetStatus again after ObjectCard.TargetScript, including enemy-specific
        // branches that ordinarily overwrite the target with the local player. Bind only this active executor.
        internal bool SelectDuringAction(ScriptExecutor executor,string filter,out List<IStatusManager> selected)
        {
            selected=null!;var call=activeCall;
            if(call?.Sides==null||call.Targets==null||!ReferenceEquals(call.Card.dataConfig.scriptExecutor,executor)||string.IsNullOrEmpty(filter))return false;
            bool exclude=filter.Contains("ExSelf");string query=filter.Replace("ExSelf","");
            bool random=query.StartsWith("AllRandom",StringComparison.Ordinal);
            if(random)query=query.Substring(9);
            string digits=new string(query.Where(char.IsDigit).ToArray());int count=1;
            if(digits.Length>0){if(!int.TryParse(digits,out count))return false;query=query.Replace(digits,"");}
            IEnumerable<IStatusManager> targets;
            if(query=="Self"&&!random)targets=new[]{executor.Self};
            else if(query=="Target"&&!random)targets=call.Targets;
            else
            {
                bool friends=query.Contains("Friends")||executor.Vars.GetValueOrDefault("IsAllFriend","False")=="True";
                bool opponents=query.Contains("Target")&&!friends;
                if(!friends&&!opponents&&query!="All"&&!(random&&query.Length==0))return false;
                targets=call.Sides.Where(k=>Alive(k.Key)&&(!friends&&!opponents||k.Value==(friends?call.Fact.ActingTeam:Opposite(call.Fact.ActingTeam))))
                    .OrderBy(k=>k.Key.InstanceId,StringComparer.Ordinal).Select(k=>(IStatusManager)k.Key);
            }
            if(exclude)targets=targets.Where(s=>!ReferenceEquals(s,executor.Self));
            if(random)targets=targets.OrderBy(_=>executor.DefaultDice.Roll().Value).Take(Math.Max(0,count));
            selected=targets.OfType<StatusManager>().Where(Alive).Cast<IStatusManager>().ToList();
            executor.Object=selected;if(query=="Target"&&!random)executor.Target=selected.FirstOrDefault();
            return true;
        }
    }
}
