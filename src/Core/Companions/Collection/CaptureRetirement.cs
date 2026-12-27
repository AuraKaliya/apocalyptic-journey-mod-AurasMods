using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Data.Save;

namespace Aura.Core.Companions.Collection
{
    internal sealed partial class CompanionCaptureService
    {
        private sealed class RetirementProof
        {public string Capture="",Save="",Host="",Player="",Target="",Individual="",Instance="",Species="",Variant="";public bool Wave,Victory;}
        private readonly Dictionary<string,RetirementProof> observedRemoval=new Dictionary<string,RetirementProof>(StringComparer.Ordinal);
        private void AdvanceWorld()
        {
            foreach(var original in book!.Orders.Values.ToArray())
            {
                if(original.Retired&&!original.FileSettled)
                {
                    string inspect="checkpoint/"+original.Id;
                    if(!sends.TryGetValue(inspect,out var next)||RuntimeClock.Elapsed.Ticks>=next)
                    {
                        sends[inspect]=RuntimeClock.AfterSeconds(2).Ticks;var confirmed=RecheckPending(original);
                        if(confirmed.Work!=original.Work||confirmed.Status!=original.Status||confirmed.Reason!=original.Reason)Store(confirmed);
                    }
                    continue;
                }
                if(original.Work=="reserve"&&(Battle?.InstanceId!=original.Battle||DateTime.UtcNow.Ticks>original.Deadline))
                {var expired=original.Copy();expired.Status=CaptureStatus.ReleasingSlot;expired.Work="release";expired.Reason="原敌代次或预检时限已经结束，未掷骰。";Store(expired);continue;}
                if(original.Work=="individual"&&(Battle?.InstanceId!=original.Battle||!targets.ContainsKey(original.Target)))
                {var stopped=original.Copy();stopped.Status=CaptureStatus.ReleasingSlot;stopped.Work="release";stopped.Reason="原敌已离场，正在核对所属玩家是否已取得该个体。";Store(stopped);continue;}
                if(original.Work!=""||original.Retired||!original.Passed||original.Status!=CaptureStatus.AwaitingRetirement&&original.Status!=CaptureStatus.NeedsReconciliation)continue;
                if(original.FileRevision<1)continue;
                string retryKey="world/"+original.Id;
                if(sends.TryGetValue(retryKey,out var after)&&RuntimeClock.Elapsed.Ticks<after)continue;
                sends[retryKey]=RuntimeClock.AfterSeconds(3).Ticks;
                Retire(original);
            }
        }
        private void Retire(CaptureOrder original)
        {
            var order=original.Copy();var active=GameSaveManager.GetNowSave();
            if(!Host||active==null||CaptureLedger.Key(network.CurrentMembership.HostMember,active.Name,active.CreatedTime)!=order.Save)return;
            string key="Aura.Core.Capture."+order.Id;
            try
            {
                // A different transaction on the same save can block the checkpoint.
                // Reconcile it before removing an enemy, which cannot be undone.
                Adventure.Modes.NativeWriteReceipt.Check(active);
                RetirementProof? nativeProof=null;
                if(order.StartedRemoval)nativeProof=ReadCheckpoint(active,key,order);
                if(nativeProof==null)
                {
                    if(book!.Orders.Values.Any(other=>other.Id!=order.Id&&other.Target==order.Target&&(other.HoldsTarget||other.Retired)))
                    {Uncertain(order,"原目标代次已有其他占有或退场凭据，等待核对。");return;}
                    if(!observedRemoval.TryGetValue(order.Id,out var observed))
                    {
                        if(Battle?.InstanceId!=order.Battle||!native.TryGetValue(order.Target,out var unit)||!unit.CompletedFor(order.Id)&&
                            (!targets.TryGetValue(order.Target,out var current)||current.Variant!=order.Variant||current.Enemy!=order.Species||current.Instance!=order.Native||!unit.CanRetire(order.RetirementMode)))
                        {Uncertain(order,"原战斗或敌人代次已结束，尚无该笔退场的原生存档凭据。");return;}
                        if(!order.StartedRemoval){order.StartedRemoval=true;Store(order.Copy());}
                        var removed=unit.RemoveForCapture(true,order.Id,order.RetirementMode,order.SuppressSuccessors);
                        if(!removed.IsSuccess){Uncertain(order,removed.Error.Message);return;}
                        if(removed.Value.Target!=order.Native||removed.Value.Definition!=order.Species)throw new InvalidOperationException("Retirement result names a different enemy.");
                        observed=new RetirementProof{Capture=order.Id,Save=order.Save,Host=order.Host,Player=order.Player,Target=order.Target,Individual=order.Individual,
                            Instance=removed.Value.Target,Species=removed.Value.Definition,Variant=unit.Variant,Wave=removed.Value.NextWave,Victory=removed.Value.VictoryRequested};
                        observedRemoval[order.Id]=observed;
                    }
                    if(!ReferenceEquals(GameSaveManager.GetNowSave(),active)||!Host)return;
                    string body=CaptureLedger.Json(observed);
                    if(active.GameVars.TryGetValue(key,out var previous)&&previous!=body)throw new InvalidOperationException("The original native capture checkpoint is in conflict.");
                    Adventure.Modes.NativeWriteReceipt.StoreField(active,key,body);
                    nativeProof=ReadCheckpoint(active,key,order);
                    if(nativeProof==null)throw new InvalidOperationException("The native save did not retain the retirement receipt.");
                }
                order.Retired=true;order.RetiredAt=DateTime.UtcNow.Ticks;order.Wave=nativeProof.Wave;order.Victory=nativeProof.Victory;
                order.Status=CaptureStatus.AwaitingRetirement;order.Work="settle";order.WorldEpoch=1;order.Reason="主机退场已确认，等待个体解除结算中标记。";
                Store(order);observedRemoval.Remove(order.Id);sends.Remove("world/"+order.Id);
            }
            catch(Exception ex){if(book!=null&&Host)Uncertain(order,ex.GetBaseException().Message);}
        }
        private static RetirementProof? ReadCheckpoint(SaveInfo active,string key,CaptureOrder order)
        {
            Adventure.Modes.NativeWriteReceipt.Check(active);
            var saved=SaveInfo.Load(active.Name);
            if(saved?.GameVars==null||saved.Name!=active.Name||saved.CreatedTime!=active.CreatedTime)
                throw new InvalidOperationException("原冒险存档暂时无法核对，保留原捕获记录。");
            if(!saved.GameVars.TryGetValue(key,out var json))return null;
            var p=CaptureLedger.Parse<RetirementProof>(json);
            if(p.Capture!=order.Id||p.Host!=order.Host||p.Player!=order.Player||p.Save!=order.Save||p.Target!=order.Target||p.Individual!=order.Individual||p.Instance!=order.Native||p.Species!=order.Species||p.Variant!=order.Variant||p.Victory&&p.Wave)
                throw new InvalidOperationException("The persisted retirement proof differs from the original capture.");
            if(active.GameVars.TryGetValue(key,out var held)&&held!=json)
                throw new InvalidOperationException("原捕获退场凭据与当前记录不一致。");
            active.GameVars[key]=json;
            return p;
        }
        private CaptureOrder RecheckPending(CaptureOrder row)
        {
            if(!row.Retired||row.FileSettled)return row;
            const string missing="当前原生存档缺少原捕获退场凭据，个体保留在结算中。";
            try
            {
                var active=GameSaveManager.GetNowSave();bool proved=active!=null&&CaptureLedger.Key(row.Host,active.Name,active.CreatedTime)==row.Save&&
                    ReadCheckpoint(active,"Aura.Core.Capture."+row.Id,row)!=null;
                if(proved&&row.Work!="hold"||!proved&&row.Work=="hold"&&row.Reason==missing)return row;
                var copy=row.Copy();copy.Work=proved?"settle":"hold";if(copy.Work!=row.Work)copy.WorldEpoch=checked(row.WorldEpoch+1);copy.Status=proved?CaptureStatus.AwaitingRetirement:CaptureStatus.NeedsReconciliation;
                copy.Reason=proved?"原生存档已恢复退场凭据，等待所属文件确认。":missing;return copy;
            }
            catch(Exception ex){var copy=row.Copy();copy.Work="hold";if(row.Work!="hold")copy.WorldEpoch=checked(row.WorldEpoch+1);copy.Status=CaptureStatus.NeedsReconciliation;copy.Reason=ex.GetBaseException().Message;return copy;}
        }
        private void Uncertain(CaptureOrder row,string why)
        {
            if(row.Status==CaptureStatus.NeedsReconciliation&&row.Reason==why)return;
            row.Status=CaptureStatus.NeedsReconciliation;row.Reason=why;Store(row);
        }
    }
}
