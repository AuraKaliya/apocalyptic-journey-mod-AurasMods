using System;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using HarmonyLib;
using Mirror;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class OriginalLossWrite
    {
        internal RoleTable Role=null!;
        internal StatusManager Body=null!;
        internal LossReport Report=null!;
        internal string Path="";
        internal bool Observed;
    }
    [ThreadStatic] private static OriginalLossWrite? originalLossWrite;

    private static int LossFor(int original,int[] percentages)
    {
        int amount=0;
        foreach(int percent in percentages)
        {
            int left=original-amount;
            if(left<=1)break;
            if(percent>0)amount+=Math.Min(left-1,(int)Math.Max(1,(long)left*percent/100));
        }
        return amount;
    }
    private static void SaveLoss(string path,LossReport report)
    {
        var body=JObject.FromObject(report);
        AtomicFileStore.Write(path,AtomicFileStore.Utf8(new JObject{["body"]=body,["hash"]=RecordHash(body)}.ToString(Formatting.None)));
    }
    private static LossReport? ReadLoss(string path,OpeningLossOrder order,string player)
    {
        byte[] bytes;
        try{bytes=File.ReadAllBytes(path);}catch(FileNotFoundException){return null;}catch(DirectoryNotFoundException){return null;}
        var doc=JObject.Parse(AtomicFileStore.ReadUtf8(bytes));
        if(doc["body"] is not JObject body||(string?)doc["hash"]!=RecordHash(body))throw new IOException("本人开战扣血原件校验失败。");
        var r=body.ToObject<LossReport>();
        if(r==null||r.Save!=order.Save||r.Order!=order.Id||r.Player!=player||r.Opening<1||r.Before<1||r.Request<1||
            r.Request!=Math.Max(1,r.Before-LossFor(r.Opening,order.Percent))||r.Proof!=r.Seal())throw new IOException("本人开战回执与原人、原单或应扣额不同。");
        return r;
    }
    private static void ObserveOriginalLoss(RoleTable __instance,string __0)
    {
        var call=originalLossWrite;
        if(call==null||call.Observed||__0!="San"||!ReferenceEquals(call.Role,__instance)||!ReferenceEquals(call.Body,FightPlayer.Instance?.Status)||
            call.Body.CurHp!=call.Report.Request||__instance.San!=call.Report.Request)return;
        call.Observed=true;
        call.Report.Outcome="NativeObserved";call.Report.After=call.Report.Request;call.Report.Proof=call.Report.Seal();
        SaveLoss(call.Path,call.Report);
    }
    private LossReport? ApplyOpeningLoss(OpeningSeat seat,OpeningLossOrder order)
    {
        var role=seat.Role!;var body=seat.Body!;string actor=role.Id;
        string path=AtomicFileStore.Resolve(cards.RecordDataRoot,"hard/h/"+RankHash(order.Save,actor).Substring(0,14)+"/"+order.Id.Substring(0,27)+".json");
        var r=ReadLoss(path,order,actor);string mark=LossMark+order.Id;
        if(r==null)
        {
            if(role.SpecialVarMap.ContainsKey(mark))throw new IOException("角色已有扣血章，等待本人的原作业。");
            if(body.CurHp!=role.San||seat.Health<1)throw new IOException("等待本人实际战斗生命与冒险角色一致。");
            int current=body.CurHp,desired=Math.Max(1,current-LossFor(seat.Health,order.Percent));
            r=new LossReport{Save=order.Save,Order=order.Id,Player=actor,Opening=seat.Health,Before=current,Request=desired,After=current,
                Outcome=current==desired?"Observed":"Entered"};
            r.Proof=r.Seal();Directory.CreateDirectory(Path.GetDirectoryName(path)!);SaveLoss(path,r);
            if(desired!=current)
            {
                var prior=originalLossWrite;var call=new OriginalLossWrite{Role=role,Body=body,Path=path,Report=r};originalLossWrite=call;
                try{body.CurHp=desired;}
                catch(Exception e){Diag.For(log, "difficulty.opening-loss-listener")?.Write(("order", order.Id), ("type", e.GetType().Name));}
                finally{originalLossWrite=prior;}
                if(!call.Observed||!ReferenceEquals(role,RoleTable.Instance)||!ReferenceEquals(body,FightPlayer.Instance?.Status)||body.CurHp!=role.San)
                    throw new IOException("开战扣血已进入，但原玩家的生命通知尚未证实。");
                r.Outcome="Observed";r.After=body.CurHp;r.Proof=r.Seal();SaveLoss(path,r);
            }
        }
        if(r.Outcome=="NativeObserved")
        {
            if(r.Request!=body.CurHp||body.CurHp!=role.San)throw new IOException("已记录原扣血通知，等待原玩家的可核终值。");
            r.Outcome="Observed";r.After=body.CurHp;r.Proof=r.Seal();SaveLoss(path,r);
        }
        if(r.Outcome!="Observed")throw new IOException("已进入的原扣血等待原通知，禁止重复调用。");
        if(role.SpecialVarMap.TryGetValue(mark,out var existing)&&existing!=r.Proof)throw new IOException("实际角色已有不同的开战回执。");
        if(existing==null&&role.San!=r.After)throw new IOException("原角色生命尚未恢复至已观察到的开战回执。");
        role.SpecialVarMap[mark]=r.Proof;
        if(NetworkClient.active&&!NetworkServer.active)PlayerManager.Instance?.CmdSyncRoleTable(role);
        return r;
    }
    private Result<Unit> AcceptOpeningLoss(ScopeRef scope,string actor,LossReport report,bool apply)
    {
        Result<Unit> Fail(CoreErrorCode code,string message)=>Result<Unit>.Failure(code,message);
        if(report==null||report.Player!=actor||report.Outcome!="Observed"||report.Proof!=report.Seal()||report.Opening<=0||report.Before<=0||
            report.After<0||!IsFieldAuthority||scope.Kind!=ScopeKind.Adventure||!scopes.IsLive(scope))
            return Fail(CoreErrorCode.StaleRevision,"原战斗、开战单或生命观测不相符。");
        try
        {
            var save=WalletNative.CurrentSave();if(save==null)return Fail(CoreErrorCode.ScopeClosed,"原冒险不可用。");
            var book=ReadLossBook(save);var issued=book.Current?.Id==report.Order?book.Current:book.History.TryGetValue(report.Order,out var old)?old:null;
            if(issued==null||issued.Host!=scopes.LocalPlayer.Id||issued.Save!=report.Save||report.Request!=Math.Max(1,report.Before-LossFor(report.Opening,issued.Percent)))
                return Fail(CoreErrorCode.StaleRevision,"原受理单与玩家的开战回执不同。");
            if(issued.Results.TryGetValue(actor,out var prior))return prior==report.Proof?Result<Unit>.Success(Unit.Value):Fail(CoreErrorCode.Conflict,"原作业已有不同回执。");
            var role=WalletNative.HostRole(actor);string key=LossMark+issued.Id;
            if(!issued.Players.Contains(actor,StringComparer.Ordinal)||role==null||!role.SpecialVarMap.TryGetValue(key,out var mark)||mark!=report.Proof||!save.roleTable.ContainsKey(actor))
                return Fail(CoreErrorCode.NeedsReconciliation,"等待原角色及本人签记。");
            if(apply)
            {
                issued.Results.Add(actor,report.Proof);issued.Facts.Add(actor,report);save.roleTable[actor]=role;WriteLossBook(save,book);
                if((string?)WalletNative.ReadAdventure(save).Data["roleTable"]?[actor]?["SpecialVarMap"]?[key]!=report.Proof)throw new IOException("原角色扣血章仍未入档。");
                foreach(var seat in openingSeats.Values.Where(s=>s.Order?.Id==issued.Id))seat.Order=issued;
                network.ProjectionsChanged();Diag.For(log, "difficulty.opening-loss-settled")?.Write(
                    ("player", actor), ("order", issued.Id), ("opening", report.Opening),
                    ("before", report.Before), ("requested", report.Request), ("after", report.After),
                    ("current", role.San));
            }
            return Result<Unit>.Success(Unit.Value);
        }
        catch(Exception e){Diag.For(log, "difficulty.opening-loss-unavailable")?.Write(("order", report.Order), ("reason", e.GetType().Name));return Fail(CoreErrorCode.NeedsReconciliation,"房主原冒险的扣血单等待核实。");}
    }
}
