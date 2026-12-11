using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch.Core;
using HandDisposition=Aura.Core.Api.Combat.Cards.HandOutcome;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class OpeningHandAttempt
    {
        internal int Number;
        internal OperationId? Operation;
        internal CoreErrorCode? BeforeNative;
    }
    private readonly Dictionary<(ScopeRef Scope,string Id),OpeningHandAttempt> openingHands=new();
    private readonly Dictionary<(ScopeRef Scope,OperationId Id),RankOrder> openingHandOperations=new();
    private sealed class OpeningEnemy
    {
        internal OriginalBody Owner=null!;
        internal StatusManager Target=null!;
        internal string Status="",Source="";
        internal int Amount,Birth;
        internal bool WitnessIssued;
        internal Func<bool> IsOriginalOpponent=null!;
    }
    private readonly Dictionary<(ScopeRef Scope,string Id),OpeningEnemy> openingEnemies=new();
    private readonly HashSet<(ScopeRef Scope,string Player)> openingClosedAtHost=new();
    private void ConfirmOpeningPaid(ScopeRef scope,PublicCardPlay play)
    {if(IsFieldAuthority&&play.NativeAdventure)openingClosedAtHost.Add((scope,play.Player.Id));}
    internal string OpeningCardVersion(string id)
    {
        var game=GameConfigManager.Instance;var row=game?.GetTable(DataType.Card)?.GetOneById(id);
        if(row==null||!game!.DataConfigCache.TryGetValue(id,out var cache)||cache.Type!=DataType.Card||cache.isCompiling||!SameBuffData(row,cache.data))
            throw new InvalidOperationException("原牌表与当前编译缓存不一致："+id);
        return OriginalBenefitSource(DataType.Card,id);
    }
    internal bool OrderOpeningHand(OriginalBody target,string id,string card,string version,int count,string[] tags)
    {
        if(!SameBenefitBody(target)||count is <1 or >128||card.Length>0&&OpeningCardVersion(card)!=version)return false;
        var order=new RankOrder{Id=id,Action=id,OpeningMode="Hand",OpeningAdjust=true,Amount=count,Buff=card,BuffSource=version,PhysicalTags=tags};
        PlaceRank(target,order);return rankOrders.ContainsKey((target.Scope,id));
    }
    internal bool OrderOpeningModifier(OriginalBody target,string id,FamiliarPersonalBenefit benefit,int amount)
    {
        if(!SameBenefitBody(target)||amount<1||benefit is not (FamiliarPersonalBenefit.Energy or FamiliarPersonalBenefit.PercentHealing))return false;
        var o=new RankOrder{Id=id,Action=id,OpeningAdjust=true,Amount=amount,OpeningMode=benefit.ToString(),Kind=Aura.Core.Api.Combat.Careers.RankBenefit.Power};
        PlaceRank(target,o);return rankOrders.ContainsKey((target.Scope,id));
    }
    internal void OrderOpeningEnemyStatus(OriginalBody who,string id,StatusManager target,string status,string source,int amount,Func<bool> isOriginalOpponent)
    {
        // Holding the exact physical roll precedes all access to the local field's birth ledger.
        openingEnemies.TryAdd((who.Scope,id),new OpeningEnemy{Owner=who,Target=target,Status=status,Source=source,Amount=amount,IsOriginalOpponent=isOriginalOpponent});
    }
    private void EndOpeningEnemy((ScopeRef Scope,string Id) key,string result)
    {
        if(!openingEnemies.TryGetValue(key,out var original))return;
        openingEnemies.Remove(key);
        Diag.For(log, "familiar.opening-enemy")?.Write(
            ("original", key.Id), ("holder", original.Owner.Player), ("target", original.Target?.InstanceId),
            ("result", result));
    }
    private void AdvanceOpeningEnemies(ScopeRef scope)
    {
        foreach(var item in openingEnemies.Where(x=>x.Key.Scope.Equals(scope)).ToArray())
        {
            var original=item.Value;var who=original.Owner;var target=original.Target;
            var fight=FightManager.Instance;var member=network.CurrentMembership;
            if(fight==null||fight.IsFake||!scopes.IsLive(scope)||member.RoomId!=who.Room||member.Generation!=who.Members||
                !ReferenceEquals(Data.Save.GameSaveManager.GetNowSave(),who.Save)||openingClosedAtHost.Contains((scope,who.Player))||
                fight.fightType is FightType.Enemy or FightType.Partner or FightType.OtherTurn or FightType.Win or FightType.Escape or FightType.Loss)
            {EndOpeningEnemy(item.Key,"OpeningExpired");continue;}
            if(target==null||target.CurHp<=0||target.state==IStatusManager.State.Dead||
                fight.statuses?.TryGetValue(target.InstanceId,out var current)==true&&!ReferenceEquals(current,target)||
                fight.statuses?.TryGetValue(who.Player,out var actor)==true&&!ReferenceEquals(actor,who.Body)||!original.IsOriginalOpponent())
            {EndOpeningEnemy(item.Key,"OriginalUnavailable");continue;}
            if(original.WitnessIssued||!SameBenefitBody(who))continue;
            int birth=OriginalBodyBirth(scope,target);if(birth<=0)continue;
            if(original.Birth!=0&&original.Birth!=birth){EndOpeningEnemy(item.Key,"OriginalUnavailable");continue;}
            original.Birth=birth;
            PlaceRank(who,new RankOrder{Id=item.Key.Id,Action=item.Key.Id,OpeningMode="EnemyWitness",OpeningAdjust=true,Target=target.InstanceId});
            original.WitnessIssued=rankOrders.ContainsKey(item.Key);
        }
    }
    private void ConfirmOpeningEnemy(ScopeRef scope,RankOrderResult witness)
    {
        if(!openingEnemies.TryGetValue((scope,witness.Id),out var original))return;
        openingEnemies.Remove((scope,witness.Id));
        var who=original.Owner;var target=original.Target;string status=original.Status;string id=witness.Id;
        if(witness.Outcome!="Applied"||openingClosedAtHost.Contains((scope,who.Player))||
            FightManager.Instance?.fightType is FightType.Enemy or FightType.Partner or FightType.OtherTurn or FightType.Win or FightType.Escape or FightType.Loss)
        {Diag.For(log, "familiar.opening-enemy")?.Write(("original", id), ("holder", who.Player), ("result", "OpeningExpired"));return;}
        ApplyOriginalEnemy(who,id,target,status,original);
    }
    private void ApplyOriginalEnemy(OriginalBody who,string id,StatusManager target,string status,OpeningEnemy original)
    {
        int prior=0;string outcome="OriginalUnavailable";
        try
        {
            int birth=OriginalBodyBirth(who.Scope,target);
            if(!SameBenefitBody(who)||!original.IsOriginalOpponent()||target.fatherObject is not Enemy||birth!=original.Birth||!Living(FightManager.Instance,target)||
                !IsLocalBuffOwner(target)||!OpeningBuffMatches(target,status,original.Source))return;
            prior=target.GetBuff(status)?.buffConfig.Level??0;
            outcome="NeedsReconciliation";
            var applied=target.AddBuff(status,original.Amount);
            if(applied!=null&&OriginalBodyBirth(who.Scope,target)==birth)outcome="Applied";
        }
        finally
        {
            int actual=target!=null?target.GetBuff(status)?.buffConfig.Level??0:0;
            Diag.For(log, "familiar.opening-enemy")?.Write(
                ("original", id), ("holder", who.Player), ("target", target?.InstanceId),
                ("before", prior), ("after", actual), ("result", outcome));
        }
    }
    private bool CheckOpeningCardSource(ScopeRef scope,OperationId op,string definition)=>
        !openingHandOperations.TryGetValue((scope,op),out var order)||order.Buff==definition&&OpeningCardVersion(definition)==order.BuffSource;
    private void MarkOpeningCard(ScopeRef scope,OperationId op,string definition,string physical)
    {
        if(!openingHandOperations.TryGetValue((scope,op),out var order)||order.Buff!=definition||order.PhysicalTags.Length==0)return;
        if(!physicalTags.TryGetValue((scope,physical),out var value))physicalTags[(scope,physical)]=value=new PhysicalTags();
        value.Sources.TryAdd(order.Id,new TagSource(new Marked{Tags=order.PhysicalTags}));
        if (order.MarkerField != null && order.Marker != null && order.GeneratedCost.HasValue)
        {
            if (cards.Source is not Aura.Core.Combat.Cards.NativeCombatCards original || original.OriginalPhysicalCard(physical) is not DataConfig card)
                throw new InvalidOperationException("已生成的物理牌不存在。");
            int.TryParse(card.data.GetValueOrDefault("Expend", ""), out int cost);
            card.Vars["TotalExCost"] = (order.GeneratedCost.Value - Math.Max(0, cost)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string tags = card.Vars.GetValueOrDefault("Tag", card.data.GetValueOrDefault("Tag", ""));
            card.Vars["Tag"] = string.Join("|", tags.Split(new[] { '|', ',', '，', ';', '；', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Concat(order.PhysicalTags).Distinct(StringComparer.Ordinal));
            var marks = (card.Vars.GetValueOrDefault(order.MarkerField, "") ?? "").Split(new[] { ',', '|' }, StringSplitOptions.RemoveEmptyEntries);
            card.Vars[order.MarkerField] = string.Join(",", marks.Append(order.Marker).Distinct(StringComparer.Ordinal));
        }
    }
    internal string? SettlePaidGeneratedCard(ScopeRef scope, string id, string definition, string version, string provider,
        FamiliarPaidHandRule rule, bool live)
    {
        if (!live && !openingHands.ContainsKey((scope, id))) return "OriginalTurnEnded";
        var order = new RankOrder { Id = id, Action = id, OpeningMode = "Hand", Amount = 1, Buff = definition,
            BuffSource = version, PhysicalTags = new[] { rule.GrantedTag }, MarkerField = provider + "RuntimeMarkers",
            Marker = rule.Marker, GeneratedCost = rule.GrantedCost };
        var result = new RankOrderResult { Outcome = "OriginalUnavailable" };
        return SettleOpeningHand(scope, order, result, live) ? result.Outcome : null;
    }

    private static bool ValidOpeningHandReport(RankOrder order,RankOrderResult answer)
    {
        if(order.OpeningMode!="Hand")return answer.HandOperation==null&&answer.Entries==null;
        if(answer.HandOperation!=null&&(answer.HandOperation.Length==0||answer.HandOperation.Length>200))return false;
        if(answer.Entries==null)return answer.Outcome!="Applied";
        if(answer.HandOperation==null||answer.Entries.Length!=order.Amount||answer.After<0||answer.After>order.Amount)return false;
        int delivered=0;
        try
        {
            foreach(string entry in answer.Entries)
            {
                if(entry==null||entry.Length>200)return false;
                var fields=JArray.Parse(entry);
                if(fields.Count!=3||fields.Any(v=>v.Type!=JTokenType.String))return false;
                string token=(string)fields[0]!;
                if(token!=""&&(token.Length!=64||!token.All(Uri.IsHexDigit)))return false;
                if(!Enum.TryParse((string)fields[1]!,out HandDisposition disposition)||!Enum.IsDefined(typeof(HandDisposition),disposition)||
                    !Enum.TryParse((string)fields[2]!,out CardZone zone)||!Enum.IsDefined(typeof(CardZone),zone)||
                    disposition is HandDisposition.Queued or HandDisposition.Waiting)return false;
                if(HandPlaced(disposition)){if(token=="")return false;delivered++;}
            }
        }catch(JsonException){return false;}
        return delivered==answer.After;
    }
    private static bool HandPlaced(HandDisposition d)=>d is HandDisposition.Entered or HandDisposition.Routed or HandDisposition.Replaced or HandDisposition.Removed;
    private bool SettleOpeningHand(ScopeRef scope,RankOrder order,RankOrderResult answer,bool? ready)
    {
        var slot=(scope,order.Id);
        if(!openingHands.TryGetValue(slot,out var attempt))openingHands[slot]=attempt=new OpeningHandAttempt();
        var api=cards.Bind(system);var ops=transactions.Bind(system);
        if(!attempt.Operation.HasValue)
        {
            if(ready!=true){answer.Outcome="OpeningExpired";return ready.HasValue;}
            if(order.Buff.Length>0&&OpeningCardVersion(order.Buff)!=order.BuffSource)return true;
            var kind=order.Buff.Length==0?HandEntryKind.Draw:HandEntryKind.Generate;
            var request=new HandEntryRequest(kind,nativeId:order.Buff.Length==0?null:order.Buff,count:order.Amount);
            var policy=new OverflowPolicy();var preview=api.PreviewHandEntry(scope,system.LocalPlayer,request,policy);
            if(!preview.IsSuccess)return preview.Error.Code!=CoreErrorCode.SourceUnavailable&&!Retryable(preview.Error.Code);
            var intent="familiar-opening/"+order.Id+"/"+attempt.Number;
            var begin=ops.BeginOperation(new OperationRequest(scope,intent,system.LocalPlayer,"familiar.opening.hand"));
            if(!begin.IsSuccess)return !Retryable(begin.Error.Code);
            attempt.Operation=begin.Value.Operation;openingHandOperations[(scope,begin.Value.Operation)]=order;
            if(begin.Value.Transaction is IWriteTransaction tx)
            {
                var staged=api.RequestHandEntry(tx,system.LocalPlayer,preview.Value.Zones.Revision,request,policy);
                if(!staged.IsSuccess){attempt.BeforeNative=staged.Error.Code;ops.Cancel(tx,CancelReason.PrerequisiteLost);}
                else {var commit=ops.Commit(tx);if(!commit.IsSuccess)attempt.BeforeNative=commit.Error.Code;}
            }
        }
        var op=attempt.Operation!.Value;answer.HandOperation=op.Value;
        var receipt=ops.GetOperationResult(op);if(!receipt.IsSuccess){answer.Outcome="NeedsReconciliation";return true;}
        if(receipt.Value.Status==OperationStatus.Accepted)return false;
        if(receipt.Value.Status is OperationStatus.Cancelled or OperationStatus.Rejected)
        {
            if(receipt.Value.Steps.Any(s=>s.Applied)){answer.Outcome="NeedsReconciliation";return true;}
            if(ready==true&&attempt.BeforeNative.HasValue&&Retryable(attempt.BeforeNative.Value)&&attempt.Number<3)
            {openingHandOperations.Remove((scope,op));attempt.Operation=null;attempt.BeforeNative=null;attempt.Number++;return false;}
            return true;
        }
        var hand=api.GetHandEntry(scope,system.LocalPlayer,op);
        if(!hand.IsSuccess||hand.Value.Lines.Count!=order.Amount){answer.Outcome="NeedsReconciliation";return true;}
        if(hand.Value.Lines.Any(l=>l.Outcome is HandDisposition.Queued or HandDisposition.Waiting))return false;
        var lines=hand.Value.Lines;
        answer.Entries=lines.Select(l=>JsonConvert.SerializeObject(new[]{l.InstanceId==null?"":RankHash(order.Id,op.Value,l.InstanceId),l.Outcome.ToString(),l.Destination.ToString()})).ToArray();
        answer.After=lines.Count(l=>HandPlaced(l.Outcome));
        answer.Outcome=lines.Any(l=>l.Outcome==HandDisposition.NeedsReconciliation)?"NeedsReconciliation":"Applied";
        Diag.For(log, "familiar.opening-hand")?.Write(
            ("original", order.Id), ("owner", order.Player), ("operation", op.Value),
            ("actual", JsonConvert.SerializeObject(lines.Select(l=>new{l.InstanceId,l.Outcome,l.Destination}))));
        return true;
    }
}
