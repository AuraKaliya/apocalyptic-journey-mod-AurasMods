using System;
using System.Linq;
using System.Reflection;
using Aura.Core.Adventure.SharedInventory;
using Aura.Core.Api.Adventure.SharedInventory;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Content.Tests;

internal static class AdventurePanelChecks
{
    internal static void Run(ICoreModule module,OwnerRef player)
    {
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var panel=module.GetType().GetField("adventure",flags)!.GetValue(module)!;
        var remember=panel.GetType().GetMethod("RememberMeal",flags)!;
        var summary=panel.GetType().GetMethod("MealSummary",flags)!;
        var reset=panel.GetType().GetMethod("ResetClaim",flags)!;
        SharedClaim Claim(string id,long order,string recipient,params SharedClaimState[] states)=>
            new ClaimRecord
            {
                Id=id,Actor=player.Id,Recipient=recipient,Sequence=order,Operation="operation-"+id,
                Stock=ISharedInventoryApi.NativeFood,Kind=SharedItemKind.NativeFood,
                Entries=states.Select(state=>new MealEntry {State=state}).ToList()
            }.Snapshot(false);
        var old=Claim("old",97,"old-beneficiary",SharedClaimState.Delivered,SharedClaimState.Delivered);
        var current=Claim("current",1,player.Id,SharedClaimState.Delivered,SharedClaimState.AwaitingBeneficiary,
            SharedClaimState.Rejected,SharedClaimState.NeedsReconciliation);
        string Render(params SharedClaim[] claims)=>(string)summary.Invoke(panel,new object[]{claims})!;
        void Check(bool success,string name)
        {
            if(!success)throw new InvalidOperationException("Shared meal summary: "+name);
        }
        string all=Render(old,current);
        Check(all.StartsWith("本档累计",StringComparison.Ordinal)&&all.Contains("已领取 3")&&all.Contains("处理中 1")&&
            all.Contains("未执行 1")&&all.Contains("待核对 1"),"no receipt uses all ledger rows without inferring order");
        remember.Invoke(panel,new object[]{"{\"claimId\":\"current\"}",old.Operation});
        Check(Render(old).Contains("等待同步"),"a delayed projection must not fall back to an old room or the transport operation");
        string exact=Render(old,current);
        Check(exact.StartsWith("本次申请 · 自己",StringComparison.Ordinal)&&exact.Contains("已领取 1")&&
            exact.Contains("未执行 1")&&exact==Render(current,old),"claim ID selects the right beneficiary after room order resets");
        remember.Invoke(panel,new object[]{"{}",current.Operation});
        Check(Render(old,current)==exact,"operation is the fallback for a receipt without claim ID");
        reset.Invoke(panel,null);
        Check(Render(old,current)==all&&Render()=="","changing adventures clears the previous receipt");
    }
}
