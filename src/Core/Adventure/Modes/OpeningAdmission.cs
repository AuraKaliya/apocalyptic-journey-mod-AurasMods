using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Foundation.Storage;
using Data.Save;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class AdventureModeService
{
    // Do not expose an uncertain write to either the native applicator or a projection.
    // The exact same physical cards and source revisions stay reserved until read back.
    internal sealed class OpeningAdmission
    {
        internal readonly OpeningOrder Order;
        private readonly string field,body;
        private bool attempted,confirmed;
        private int failures;
        internal bool Conflict {get;private set;}
        internal long RetryAt {get;private set;}
        internal bool Due(long now)=>!Conflict&&now>=RetryAt;
        internal void Recheck(){Conflict=false;RetryAt=0;}
        internal void Postpone(long now)
        {
            int seconds=1<<Math.Min(3,failures);
            failures=Math.Min(failures+1,3);
            RetryAt=now+seconds*Stopwatch.Frequency;
        }
        internal OpeningAdmission(OpeningOrder order)
        {
            Order=order;field=SaveField(order.Mode,order.Player);body=OpeningOrder.Encode(order);
        }
        internal void Persist(SaveInfo save,Func<string,SaveInfo?> read,Action<SaveInfo> write)
        {
            if(confirmed)return;
            try{NativeWriteReceipt.Check(save,read);}
            catch(InvalidDataException){Conflict=true;throw;}
            if(AtomicFileStore.Key(save.Name+"\n"+save.CreatedTime)!=Order.Save||save.GameVars==null||
                save.GameVars.TryGetValue(field,out var live)&&live!=body)
            {
                Conflict=true;
                throw new InvalidDataException("整备原单与当前冒险记录不符，请重新核对原档。");
            }
            NativeModes.EnsureRunBaseline(save);
            if(attempted)
            {
                // Load checks the native format and restores its backup when necessary.
                var state=NativeWriteReceipt.Read(save.Name,save.CreatedTime,read,new[]{(field,(string?)null,body)},out var error);
                Conflict=state==NativeWriteOutcome.Conflict;
                switch(state)
                {
                    case NativeWriteOutcome.Written:
                        save.GameVars[field]=body;confirmed=true;return;
                    case NativeWriteOutcome.Conflict:
                        throw new InvalidDataException("原档或玩家整备单已改变，请房主核对原档后重新查询。");
                    case NativeWriteOutcome.Unreadable:
                        throw new IOException("等待房主读取原整备单。",error);
                }
            }
            attempted=true;
            try{NativeWriteReceipt.Commit(save,()=>{},()=>{},write,read,(field,body));confirmed=true;}
            catch(InvalidDataException){Conflict=true;throw;}
        }
    }

    private readonly Dictionary<string,OpeningAdmission> openingAdmissions=new(StringComparer.Ordinal);
    private static long OpeningNow=>Stopwatch.GetTimestamp();
    private static long OpeningAfter(int seconds)=>OpeningNow+seconds*Stopwatch.Frequency;
    private bool PendingAdmission(string player)=>openingAdmissions.TryGetValue(player,out var pending)&&pending.Order.Save==Save;
    private void PersistAdmission(OpeningAdmission pending)
    {
        try
        {
            var save=GameSaveManager.GetNowSave()??throw new InvalidOperationException("等待房主的原生存档。");
            pending.Persist(save,SaveInfo.Load,NativeAdventureSave.Write);
        }
        catch{pending.Postpone(OpeningNow);throw;}
        openingAdmissions.Remove(pending.Order.Player);
        lastOpeningError="";lastOpeningMessage="";
        if(pending.Order.Player==host.LocalPlayer.Id)nextOpeningQuery=OpeningAfter(3);
        Diag.For(Log,"mode.opening-authorized")?.Write(("mode",pending.Order.Mode),("player",pending.Order.Player),("intent",pending.Order.Intent));
        transport?.ProjectionsChanged();
    }
    private void RecoverAdmissions(ModePlan plan)
    {
        if(!host.IsAuthority||openingAdmissions.Count==0)return;
        long now=OpeningNow;
        foreach(var pending in openingAdmissions.Values.ToArray())
        {
            if(pending.Order.Mode!=plan.ModeId||pending.Order.Save!=Save||!pending.Due(now))continue;
            try{PersistAdmission(pending);}
            catch(Exception error){ReportOpening(error.GetBaseException().Message);}
        }
    }
}
