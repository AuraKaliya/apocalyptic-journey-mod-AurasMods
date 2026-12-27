using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Witch.UI;

namespace Aura.Core.Companions.Collection
{
    internal sealed partial class CompanionCaptureService
    {
        private sealed class PlayedCapture
        {
            internal readonly ScopeRef Battle;internal readonly CombatUnitRef Unit;internal readonly string Actor,Play,Card;
            internal readonly long Until=System.Diagnostics.Stopwatch.GetTimestamp()+15*System.Diagnostics.Stopwatch.Frequency;
            internal CaptureOffer? Offer;internal NetworkTicket? Ticket;internal string? Capture;
            internal PlayedCapture(ScopeRef battle,CombatUnitRef unit,string actor,string play,string card){Battle=battle;Unit=unit;Actor=actor;Play=play;Card=card;}
        }
        private readonly Dictionary<string,PlayedCapture> pendingCards=new Dictionary<string,PlayedCapture>(StringComparer.Ordinal);
        private readonly Dictionary<string,string> notices=new Dictionary<string,string>(StringComparer.Ordinal);
        private readonly HashSet<string> playedEffects=new HashSet<string>(StringComparer.Ordinal);
        internal bool RequiresCaptureOwner(string definition)=>rules.Values.Any(r=>r.Spec.RequiredCard==definition);
        internal string? IdentifyTarget(ScopeRef battle,string card,string target)
        {
            if(!enabled||!rules.Values.Any(r=>r.Spec.RequiredCard==card||r.Spec.RequiredCard==null)||!Prepare())return null;
            if(Host)ObserveTargets();else BindReplicas();
            var snapshot=effects.GetCombatSnapshot(battle);var unit=snapshot.IsSuccess?snapshot.Value.Units.FirstOrDefault(u=>u.InstanceId==target&&!u.Dead):null;
            if(unit==null)return null;
            var keys=Host?targets.Values.Where(t=>t.Battle==battle.InstanceId&&t.Instance==target).Select(t=>t.Id):
                replicaOffers.Values.Where(o=>o.Battle.Equals(battle)&&o.NativeInstance==target&&rules.TryGetValue(o.Policy,out var r)&&(r.Spec.RequiredCard==null||r.Spec.RequiredCard==card)).Select(o=>o.Target);
            return keys.Distinct(StringComparer.Ordinal).FirstOrDefault(k=>native.TryGetValue(k,out var bound)&&bound.Matches(unit.Unit)&&rules.Values.Any(r=>(r.Spec.RequiredCard==null||r.Spec.RequiredCard==card)&&Eligible(r.Spec,bound,true)));
        }
        internal void ObservePlayedCard(ScopeRef battle,OwnerRef actor,string definition,string play,string? target)
        {
            if(!enabled||!actor.Equals(owner.LocalPlayer)||(!rules.Values.Any(r=>r.Spec.RequiredCard==definition)&&!paidOffers.ContainsKey((battle,play)))||!playedEffects.Add(play))return;
            var snapshot=effects.GetCombatSnapshot(battle);
            var unit=snapshot.IsSuccess?snapshot.Value.Units.FirstOrDefault(u=>!u.Dead&&u.Team==CombatTeam.Enemies&&u.InstanceId==target):null;
            if(unit==null){Tip("该牌未选中可捕获的原生敌人，未进行捕获检定。");return;}
            pendingCards[play]=new PlayedCapture(battle,unit.Unit,actor.Id,play,definition);nextTick=0;
        }
        private void AdvanceCards()
        {
            foreach(var item in pendingCards.Values.ToArray())
            {
                if(!scopes.IsLive(item.Battle)||item.Actor!=owner.LocalPlayer.Id){pendingCards.Remove(item.Play);continue;}
                if(item.Ticket!=null)
                {
                    var status=commands.GetNetworkResult(item.Ticket);
                    if(!status.IsSuccess||status.Value.Status==OperationStatus.Accepted)
                    {
                        if(System.Diagnostics.Stopwatch.GetTimestamp()<=item.Until)continue;
                        status=commands.RefreshNetworkResult(item.Ticket);
                    }
                    if(!status.IsSuccess||status.Value.Status!=OperationStatus.Committed)
                    {
                        var error=status.IsSuccess?status.Value.Error:status.Error;
                        bool rejected=status.IsSuccess&&status.Value.Status==OperationStatus.Rejected;
                        Tip(rejected?DeclinedCapture:PendingCapture,item.Capture,error?.Message);
                    }
                    pendingCards.Remove(item.Play);continue;
                }
                if(System.Diagnostics.Stopwatch.GetTimestamp()>item.Until){pendingCards.Remove(item.Play);Tip("未取得该牌原目标的可捕声明或支付回执，未进行捕获检定。");continue;}
                var current=cards.GetPublishedPlays(item.Battle);
                var accepted=current.IsSuccess?current.Value.FirstOrDefault(p=>p.PlayId==item.Play&&p.Player.Id==item.Actor&&p.SuccessfulEffectSteps.Count>0&&p.TargetInstance==item.Unit.InstanceId):null;
                if(accepted==null)continue;
                if(accepted.TargetGeneration==null){Tip("出牌时无法确认原目标，未进行捕获检定。");pendingCards.Remove(item.Play);continue;}
                if(item.Offer==null)
                {
                    var matching=(paidOffers.TryGetValue((item.Battle,item.Play),out var admitted)?admitted:Array.Empty<CaptureOffer>())
                        .Where(o=>o.Target==accepted.TargetGeneration&&o.NativeInstance==item.Unit.InstanceId&&native.TryGetValue(o.Target,out var held)&&held.Matches(item.Unit)).ToArray();
                    if(matching.Length==0)continue;
                    if(matching.Length!=1){Tip("同一张牌的可捕规则冲突，未进行捕获检定。");pendingCards.Remove(item.Play);continue;}
                    item.Offer=matching[0];
                }
                var collection=documents.GetCollection(item.Offer.Collection);
                if(!collection.IsSuccess){Tip("暂时无法读取精灵收藏，请稍后查看精灵仓库。",item.Play,collection.Error.Message);pendingCards.Remove(item.Play);continue;}
                var sent=new Api(this,owner,commands).RequestCapture(item.Offer,collection.Value.Revision,"card/"+item.Play,item.Play);
                if(!sent.IsSuccess){if(sent.Error.Code!=CoreErrorCode.SourceUnavailable){Tip(DeclinedCapture,item.Play,sent.Error.Message);pendingCards.Remove(item.Play);}continue;}
                item.Ticket=sent.Value.Ticket;item.Capture=sent.Value.CaptureId;notices[item.Capture]="";Tip("正在结算捕获。");
            }
            foreach(var row in ForOwner(owner.LocalPlayer.Id))
            {
                if(!notices.TryGetValue(row.Id,out var before))continue;
                string state=row.Status+"/"+row.Reason;if(state==before)continue;notices[row.Id]=state;
                string? message=row.Status switch{CaptureStatus.Captured=>CaptureNotice(row),CaptureStatus.RollFailed=>"捕获检定未通过。",
                    CaptureStatus.Rejected=>DeclinedCapture,CaptureStatus.NeedsReconciliation=>PendingCapture,_=>null};
                if(message!=null)Tip(message,row.Id,row.Reason);
            }
        }
        private string CaptureNotice(CaptureOrder row)
        {
            var actual=documents.GetIndividual(row.Collection,row.Individual);
            if(row.CarryCapacity==0||!actual.IsSuccess)return "捕获成功，个体已写入收藏。";
            return actual.Value.OriginalCarrySlot is int slot?"捕获成功，精灵已进入本局携带位 "+(slot+1)+"。":"捕获成功，本局携带队已满，精灵已进入仓库。";
        }
        private const string PendingCapture="捕获结果待确认，请稍后查看精灵仓库。";
        private const string DeclinedCapture="未能捕获，请检查目标和精灵仓库容量。";
        private void Tip(string message,string? capture=null,string? reason=null)
        {
            Diag.For(log, "capture.player-feedback")?.Write(("message",message),("capture",capture),("reason",reason));
            if(enabled&&UIManager.Instance!=null)UIManager.Instance.ShowTip(message);
        }
    }
}
