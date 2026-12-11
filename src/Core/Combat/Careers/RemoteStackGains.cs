using System;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Combat.Effects;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    internal bool RemoteStackTarget(StatusManager? body,string buff,int amount,BuffBarUI? bar)=>
        amount>0&&body!=null&&body.fatherObject is OtherPlayer&&!body.IsApplyingAuthoritativeStatus&&
        (bar==null||ReferenceEquals(NativeBuffBar.GetValue(body),bar))&&!NativeCareerStatusImage.Restoring(body,buff)&&
        network.CurrentMembership.Connected&&cyclingBuffs.TryGetValue(buff,out var rule)&&
        rule.Handlers.Keys.Any(source=>source.IsActive);

    internal bool HasIssuedStackAmount(StatusManager? target,string buff)=>
        trackingGrant is {OwnerStack:true} grant&&grant.Status==buff&&ReferenceEquals(grant.Body,target)&&grant.Frame!=null&&
        ReferenceEquals(grant.Frame,NativeCombatEffects.CurrentBuffFrame);

    internal Func<OwnerStackReceipt?> OrderRemoteStack(StatusManager body,string buff,int amount,CombatSettlement original)
    {
        var scope=original.Target.Battle;
        var room=network.CurrentMembership;
        string member=body.InstanceId;
        if(!room.IsHost||member==room.LocalMember||!room.Members.Contains(member)||original.Target.InstanceId!=member||
            !cyclingBuffs.TryGetValue(buff,out var definition)||definition.Handlers.Keys.All(s=>!s.IsActive))
            return ()=>new OwnerStackReceipt("Registered owner grant lacks an authoritative original member.");
        var target=CaptureBenefitBody(scope,member,definition.Spec.Career);
        if(target==null||!ReferenceEquals(body,target.Body)||!Living(FightManager.Instance,body))
            return ()=>new OwnerStackReceipt("The original receiver body or seat is unavailable.");
        var key=RankHash("owner-stack",target.Seat,member,target.Birth.ToString(System.Globalization.CultureInfo.InvariantCulture),
            original.Operation.Value,original.Step.Value,buff);
        var order=new RankOrder{Id=key,Action=original.Operation.Value,EventStep=original.Step.Value,Kind=RankBenefit.Buff,
            Amount=amount,Buff=buff,StackPeriod=definition.Spec.StackPeriod};
        PlaceRank(target,order);
        if(!rankOrders.ContainsKey((scope,key)))return ()=>new OwnerStackReceipt("The original receiver order was not admitted.");
        return ()=>
        {
            if(!RankSeat(scope,target.Seat,target.Room,target.Members)||!fieldBodies.TryGetValue((scope,member),out var holder)||
                !ReferenceEquals(holder.Status,body)||holder.Birth!=target.Birth||FightManager.Instance is not FightManager fight||
                !Living(fight,body)||fight.fightType is FightType.Win or FightType.Loss or FightType.Escape)
                return new OwnerStackReceipt("The original receiver seat or body retired.");
            if(!rankResults.TryGetValue((scope,key),out var receipt))return null;
            return receipt.Outcome=="Applied"&&ValidStackReply(order,receipt)?new OwnerStackReceipt(receipt.Before,receipt.After,amount):
                new OwnerStackReceipt(receipt.Outcome);
        };
    }

    internal static bool ValidStackReply(RankOrder order,RankOrderResult reply)
    {
        if(order.StackPeriod==0)return true;
        if(reply.Id!=order.Id||reply.Player!=order.Player||reply.Room!=order.Room||reply.Seat!=order.Seat||reply.Members!=order.Members||
            reply.Birth!=order.Birth||reply.EventStep!=order.EventStep||reply.Action!=order.Action)return false;
        if(reply.Outcome!="Applied")return true;
        return order.Amount>0&&order.StackPeriod>0&&reply.Before>=0&&reply.After>=0&&reply.StackAmount==order.Amount&&
            reply.Primary==((long)reply.Before+order.Amount)%order.StackPeriod;
    }

    internal static bool ConfirmOwnerStack(RankOrder order,RankOrderResult result,CareerStackGain? gain)
    {
        if(gain==null||gain.Period!=order.StackPeriod||gain.Before!=result.Before%order.StackPeriod||gain.Amount!=order.Amount)return false;
        result.Primary=gain.Remainder;
        result.StackAmount=gain.Amount;
        return true;
    }
}
