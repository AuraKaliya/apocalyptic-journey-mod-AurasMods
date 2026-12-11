using System;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private static string HealingBonusSource(string id, StatusManager? recipient=null)
    {
        var game=GameConfigManager.Instance;
        var row=game?.GetOne(DataType.Buff,id);
        if(game==null||row==null||!row.TryGetValue("Id",out var nativeId)||nativeId!=id||
            !game.DataConfigCache.TryGetValue(id,out var original)||original==null||original.Type!=DataType.Buff||original.isCompiling)return "";
        string raw=HardRowSignature(row);
        if(HardRowSignature(original.data)!=raw)return "";
        var present=recipient?.GetBuff(id)?.buffConfig;
        if(present!=null&&(present.BuffId!=id||!ReferenceEquals(present.status,recipient)||present.dataConfig?.Type!=DataType.Buff||
            present.dataConfig.isCompiling||HardRowSignature(present.dataConfig.data)!=raw||
            !row.TryGetValue("UpperBound",out var bound)||!int.TryParse(bound,out int maximum)||present.UpperBound!=maximum))return "";
        return raw;
    }

    private static int FieldHealAmount(int maximum,int percent,int stacks)=>
        (int)Math.Min(int.MaxValue,Math.Max(1,(long)Math.Max(1,maximum)*percent*stacks/100L));
    private void ApplyFieldHealing(ScopeRef scope,FieldPermit permit,StatusManager body,OwnerReceipt receipt)
    {
        var fight=FightManager.Instance;
        if(fight==null||fight.IsFake||body.MaxHp<1){receipt.Outcome="OriginalTargetUnavailable";CompleteOwnerWrite(scope,receipt);return;}
        try
        {
            receipt.MaximumHealth=body.MaxHp;receipt.HealthBefore=body.CurHp;
            receipt.HealRequested=FieldHealAmount(receipt.MaximumHealth,permit.HealPercent,permit.Stacks);
            try{body.Heal(receipt.HealRequested,"Heal");receipt.HealStatus="Returned";}
            catch(Exception e){receipt.HealStatus="Interrupted";Diag.For(log, "field.heal-interrupted")?.Write(("original", receipt.Id), ("reason", e.GetType().Name));}
            receipt.HealthAfter=body.CurHp;
            if(receipt.HealStatus!="Returned"){receipt.BonusStatus="Skipped";return;}
            if(permit.CapBuff==""){receipt.BonusStatus="NotSelected";return;}
            if(!ReferenceEquals(FightManager.Instance,fight)||!CurrentSeat(scope,permit)||!Living(fight,body)||!IsLocalBuffOwner(body)||!MatchesFieldBody(scope,permit,body))
            {receipt.BonusStatus="OriginalTargetUnavailable";return;}
            if(permit.CapSource.Length==0||HealingBonusSource(permit.CapBuff,body)!=permit.CapSource)
            {receipt.BonusStatus="OriginalSourceUnavailable";return;}
            receipt.BonusBefore=body.GetBuff(permit.CapBuff)?.buffConfig.Level??0;
            try{body.AddBuff(permit.CapBuff,permit.CapAmount);receipt.BonusStatus="Returned";}
            catch(Exception e){receipt.BonusStatus="Interrupted";Diag.For(log, "field.bonus-interrupted")?.Write(("original", receipt.Id), ("reason", e.GetType().Name));}
            receipt.BonusAfter=body.GetBuff(permit.CapBuff)?.buffConfig.Level??0;
        }
        catch(Exception e){Diag.For(log, "field.heal-observation-incomplete")?.Write(("original", receipt.Id), ("reason", e.GetType().Name));}
        finally
        {
            receipt.Outcome="HealingObserved";
            Diag.For(log, "field.heal")?.Write(
                ("original", receipt.Id), ("unit", permit.Target), ("requested", receipt.HealRequested),
                ("hp", receipt.HealthBefore + ">" + receipt.HealthAfter), ("result", receipt.HealStatus), ("bonus", receipt.BonusStatus),
                ("stacks", receipt.BonusBefore + ">" + receipt.BonusAfter));
            CompleteOwnerWrite(scope,receipt);
        }
    }
    private static Result<Unit> ValidateFieldHealing(FieldPermit permit,OwnerReceipt receipt)
    {
        if(receipt.Outcome=="OriginalTargetUnavailable")return Result<Unit>.Success(Unit.Value);
        if(receipt.Outcome!="HealingObserved"||receipt.MaximumHealth<1||receipt.HealthBefore<0||receipt.HealthAfter<0||
            receipt.HealRequested!=FieldHealAmount(receipt.MaximumHealth,permit.HealPercent,permit.Stacks)||
            receipt.HealStatus!="Returned"&&receipt.HealStatus!="Interrupted")
            return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"The original native healing amounts or outcome are missing.");
        bool valid=receipt.HealStatus=="Interrupted"?receipt.BonusStatus=="Skipped":permit.CapBuff==""?receipt.BonusStatus=="NotSelected":
            receipt.BonusStatus=="OriginalTargetUnavailable"||receipt.BonusStatus=="OriginalSourceUnavailable"||
            (receipt.BonusStatus=="Returned"||receipt.BonusStatus=="Interrupted")&&receipt.BonusBefore>=0&&receipt.BonusAfter>=0;
        return valid?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.InvalidInput,"The original bonus buff outcome is missing.");
    }
}
