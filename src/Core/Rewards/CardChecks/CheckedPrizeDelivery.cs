using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Data.Save;
using HarmonyLib;
using Mirror;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch;

namespace Aura.Core.Rewards;

internal sealed partial class CheckedCardRewardService
{
    private const string PatchName="Aura.Core.Rewards.CheckedCardAssets";
    private Harmony? hooks;
    private static CheckedCardRewardService? current;
    [ThreadStatic] private static string? uploader;
    private static readonly MethodInfo GrantRelic=AccessTools.Method(typeof(Commands),"TryAddRelicToPlayer",new[]{typeof(DataConfig)});
    internal void AttachNative()
    {
        if(hooks!=null)return;current=this;hooks=new Harmony(PatchName);
        hooks.Patch(AccessTools.Method(typeof(ScriptExecutor),nameof(ScriptExecutor.RunScript),new[]{typeof(string)}),
            prefix:new HarmonyMethod(typeof(CheckedCardRewardService),nameof(OpeningBlessScript)),postfix:new HarmonyMethod(typeof(CheckedCardRewardService),nameof(FinishedBlessScript)));
        hooks.Patch(AccessTools.Method(typeof(PlayerManager),"InvokeUserCode_CmdSyncRoleTable__RoleTable"),
            prefix:new HarmonyMethod(typeof(CheckedCardRewardService),nameof(EnterSender)),finalizer:new HarmonyMethod(typeof(CheckedCardRewardService),nameof(LeaveSender)));
        foreach(var m in new[]{AccessTools.Method(typeof(GameServer),"ReceiveRoleTable",new[]{typeof(RoleTable)}),
            AccessTools.Method(typeof(GameSaveManager),"UpdateRoles",new[]{typeof(RoleTable)})})
            hooks.Patch(m,prefix:new HarmonyMethod(typeof(CheckedCardRewardService),nameof(CheckUpload)));
    }
    private static void EnterSender(NetworkConnectionToClient __2,out string? __state)
    {__state=uploader;uploader=__2?.identity?.GetComponent<PlayerManager>()?.PlayerId??"";}
    private static void LeaveSender(string? __state)=>uploader=__state;
    private static bool CheckUpload(RoleTable __0)=>current?.AcceptUpload(__0)!=false;
    private bool AcceptUpload(RoleTable role)
    {
        if(!Authority||role?.Id==null||WalletNative.CurrentSave()==null)return true;
        if(uploader!=null&&uploader!=role.Id)return false;
        foreach(var o in For(role.Id).Where(x=>x.State=="RelicAuthorized"||x.State=="Granted"))
            try
            {
                var mark=role.SpecialVarMap.TryGetValue(o.Field,out var stamp);
                if(mark&&o.Stamp()!=stamp)return false;
                if(o.State=="Granted"||mark){if(!MatchesCustody(o,role)||!ConfirmedAsset(o,role))return false;continue;}
                if(!mark&&WalletNative.CurrentSave()!.roleTable.TryGetValue(role.Id,out var old)&&old.SpecialVarMap.ContainsKey(o.Field))return false;
            }
            catch(Exception e){Issue(o.Id,e);return false;}
        return true;
    }
    private void Tick()
    {
        if(RuntimeClock.Elapsed<next||!host.HasLocalPlayer||!network.CurrentMembership.Connected&&!Authority)return;
        next=RuntimeClock.AfterMilliseconds(450);
        FlushWinSamples();
        var scope=scopes.OfKind(ScopeKind.Adventure).LastOrDefault();if(scope.Kind!=ScopeKind.Adventure)return;
        if(Authority&&WalletNative.CurrentSave() is SaveInfo save)SealPending(save);
        var player=host.LocalPlayer.Id;
        if(RoleTable.Instance is not RoleTable role||role.Id!=player||FightManager.Instance?.IsFake==true)return;
        var rows=For(player).ToArray();
        if(rows.Length==0)return;
        Dictionary<string,string>? verified=null;
        if(Authority)verified=new Dictionary<string,string>(Project(scope,player));
        foreach(var o in rows)
        {
            if(verified!=null&&!verified.ContainsKey(o.Id)||o.Save!=saveIdentity()||o.Host!=CurrentHost)continue;
            if(o.State=="Drawn"||o.State=="Expired")continue;
            try{Deliver(scope,o,role);}
            catch(Exception e){Issue(o.Id,e);}
        }
    }
    private void Deliver(ScopeRef adventure,CheckedRewardOrder o,RoleTable role)
    {
        string profile=Singleton<GameRuntimeData>.Instance?.PlayerId??"";
        if(!Name(profile)||profile!=o.Profile&&o.Profile.Length!=0)return;
        string path=CheckedRewardJournal.PathFor(root,o.Actor,o.Save,o.Id);
        using var file=CheckedRewardJournal.Lock(path);
        var p=CheckedRewardJournal.Read(path,o.Id,o.Actor,o.Save);
        if(p==null&&o.VictoryBlessing)p=VictoryPersonal(o,profile);
        if(p==null||p.Draw==null||p.Profile!=profile||p.Host!=o.Host||p.Step!=o.Step||p.Rule!=o.Rule||p.Play!=o.Play||p.Resolved!=p.Outcome())
            throw new InvalidDataException("等待本人的原卡检查点与原骰。");
        var report=new Report{Id=o.Id,Profile=profile,Physical=p.Physical,Outcome=p.Resolved};
        if(o.State=="Admitted"){report.Stage="checked";report.Draw=p.Draw;Send(adventure,report);return;}
        if(o.Draw==null||o.Draw.Signature()!=p.Draw.Signature())throw new InvalidDataException("房主批准的原骰与本人的原件不同。");
        if(o.State=="RelicAuthorized"||o.State=="Granted")
        {
            string? location=NativePrizeAsset.Locate(role,o.AssetType,o.Draw.Asset,o.Draw.Relic);
            if(p.State=="Granted"&&p.Location!=""&&(role.SpecialVarMap.ContainsKey(o.Field)||p.Motions.Count>0))
            {Track(o,role,p);ReportCustody(adventure,o,role,p);return;}
            if(p.State=="Checked")
            {
                if(location!=null||role.SpecialVarMap.ContainsKey(o.Field))throw new InvalidDataException("原角色已存在尚未归属的同号遗物。");
                var actual=NativePrizeAsset.New(o.AssetType,o.Draw.Relic,o.Draw.Asset);
                if(RowSignature(actual.data)!=o.Draw.Source||publishedSource(o.AssetType,o.Draw.Relic)!=o.Draw.Release)throw new InvalidDataException("即将发放的原物来源已更改。");
                p.InventoryBefore=InventoryShape(role,o);p.State="GrantStarted";CheckedRewardJournal.Save(root,p);
                try{if(o.VictoryBlessing)GrantOriginalBlessing(o,p,role,actual);else GrantRelic.Invoke(null,new object[]{actual});}
                catch(Exception error)when(NativePrizeAsset.Locate(role,o.AssetType,o.Draw.Asset,o.Draw.Relic)!=null)
                {Diag.For(log, "prize.listener-failed")?.Write(("operation", o.Id), ("reason", error.GetBaseException()));}
                if(!ReferenceEquals(role,RoleTable.Instance)||role.Id!=o.Actor)throw new InvalidDataException("原持有人在入库时已离开。");
                location=NativePrizeAsset.Locate(role,o.AssetType,o.Draw.Asset,o.Draw.Relic);
            }
            if(location==null&&p.State=="Granted"&&!role.SpecialVarMap.ContainsKey(o.Field)&&p.AssetVariables!=null)
            {
                RecoverOriginal(o,p,role);
                location=NativePrizeAsset.Locate(role,o.AssetType,o.Draw.Asset,o.Draw.Relic);
            }
            if(location==null||!ConfirmedAsset(o,role)||p.State!="GrantStarted"&&p.State!="Granted")
                throw new InvalidDataException("原生入库已经进入，等待该物理遗物及真实永久栏。");
            if(role.SpecialVarMap.TryGetValue(o.Field,out var prior)&&prior!=o.Stamp())throw new InvalidDataException("原角色已有其他入库回执。");
            if(p.State!="Granted"||p.Location!=location)
            {
                var real=AssetItems(o,role).Single(r=>r.InstanceID==o.Draw.Asset);
                p.AssetVariables=new SortedDictionary<string,string>(real.Vars,StringComparer.Ordinal);
                p.VariablesProof=RowSignature(p.AssetVariables);p.OtherAfter=OtherState(role,o);p.Location=location;p.State="Granted";CheckedRewardJournal.Save(root,p);
            }
            role.SpecialVarMap[o.Field]=o.Stamp();role.SpecialVarMap[o.MotionField]=o.Stamp();Track(o,role,p);ReportCustody(adventure,o,role,p);return;
        }
        if(o.State!="DrawAuthorized")return;
        if(p.State!="Drawn"&&p.State!="Expired")HandleDraw(o,p);
        if(p.State!="Drawn"&&p.State!="Expired")return;
        report.Stage=p.State=="Drawn"?"drawn":"expired";report.Detail=p.Detail;Send(adventure,report);
    }
    private static bool OriginalObtained(RoleTable owner,CheckedRewardDraw prize)=>
        owner.relicGets.ContainsKey(prize.Relic)&&owner.relicOwnSc.TryGetValue(prize.Asset,out bool ran)&&ran;
    private static string InventoryShape(RoleTable role,CheckedRewardOrder o)=>o.VictoryBlessing?
        CheckedRewardOrder.Hash(role.blessingConfigs.Select(b=>new[]{b.InstanceID,RowSignature(b.Vars)}).ToArray()):CheckedRewardOrder.Hash(
        role.relicList.Select(r=>new[]{r.InstanceID,RowSignature(r.Vars)}).ToArray(),
        role.WithoutArmedRelicList.Select(r=>new[]{r.InstanceID,RowSignature(r.Vars)}).ToArray(),
        role.relicGets.OrderBy(x=>x.Key,StringComparer.Ordinal).ToArray(),role.relicOwnSc.OrderBy(x=>x.Key,StringComparer.Ordinal).ToArray());
    private static string OtherState(RoleTable role,CheckedRewardOrder o)
    {
        var body=JObject.FromObject(role);
        foreach(string field in o.VictoryBlessing?new[]{"blessingConfigs"}:new[]{"relicList","WithoutArmedRelicList","relicGets","relicOwnSc"})body.Remove(field);
        (body["SpecialVarMap"] as JObject)?.Remove(o.Field);
        if(o.VictoryBlessing)(body["SpecialVarMap"] as JObject)?.Remove(o.MotionField);
        return CheckedRewardOrder.Hash(body.ToString(Formatting.None));
    }
    private void RecoverOriginal(CheckedRewardOrder o,PersonalCheckedReward p,RoleTable role)
    {
        var prize=o.Draw!;
        if(p.AssetVariables==null||!p.AssetVariables.TryGetValue("InstanceID",out string id)||id!=prize.Asset||
            !p.AssetVariables.TryGetValue("Id",out string definition)||definition!=prize.Relic||p.VariablesProof!=RowSignature(p.AssetVariables)||
            !InitialArea(o,p.Location)||InventoryShape(role,o)!=p.InventoryBefore||OtherState(role,o)!=p.OtherAfter)
            throw new InvalidDataException("原生入库已有回执，当前角色不能证明是原库存及取得脚本的已存后态。");
        var original=NativePrizeAsset.New(o.AssetType,prize.Relic,prize.Asset);
        if(RowSignature(original.data)!=prize.Source||publishedSource(o.AssetType,prize.Relic)!=prize.Release)throw new InvalidDataException("原奖励表或发布实现已经更换。");
        original.Vars.Clear();foreach(var pair in p.AssetVariables)original.Vars[pair.Key]=pair.Value;
        var target=o.VictoryBlessing?role.blessingConfigs:p.Location=="relicList"?role.relicList:role.WithoutArmedRelicList;
        var backing=AccessTools.Property(typeof(System.Collections.ObjectModel.Collection<DataConfig>),"Items");
        ((IList<DataConfig>)backing.GetValue(target)!).Add(original);
        if(!o.VictoryBlessing){role.relicOwnSc[prize.Asset]=true;role.relicGets[prize.Relic]=true;}
    }
    private void HandleDraw(CheckedRewardOrder o,PersonalCheckedReward p)
    {
        if(!battleOwners.TryGetValue(o.Id,out var frame)||!cards.Current.Equals(frame.Scope)||!scopes.IsLive(frame.Scope)||
            !ReferenceEquals(FightManager.Instance,frame.Fight)||!ReferenceEquals(FightPlayer.Instance?.Status,frame.Body))
        {
            if(p.State!="Checked")throw new InvalidDataException("原战斗已经关闭，原抽牌曾进入，保留待核。");
            p.State="Expired";p.Detail="OriginalBattleEnded";CheckedRewardJournal.Save(root,p);return;
        }
        var card=cards.Bind(host);var api=operations.Bind(host);var request=new HandEntryRequest(HandEntryKind.Draw,count:1);var policy=new OverflowPolicy();
        if(p.State=="Checked")
        {
            var preview=card.PreviewHandEntry(frame.Scope,host.LocalPlayer,request,policy);if(!preview.IsSuccess)return;
            var accepted=api.BeginOperation(new OperationRequest(frame.Scope,"checked-prize/"+o.Id,host.LocalPlayer,"checked.prize.draw"));
            if(!accepted.IsSuccess)return;
            if(accepted.Value.Transaction is IWriteTransaction tx)
            {
                var staged=card.RequestHandEntry(tx,host.LocalPlayer,preview.Value.Zones.Revision,request,policy);
                if(!staged.IsSuccess){api.Cancel(tx,CancelReason.PrerequisiteLost);p.State="Expired";p.Detail=staged.Error.Code.ToString();CheckedRewardJournal.Save(root,p);return;}
                p.Hand=accepted.Value.Operation.Value;p.State="DrawStarted";CheckedRewardJournal.Save(root,p);
                api.Commit(tx);
            }
            else{p.Hand=accepted.Value.Operation.Value;p.State="DrawStarted";CheckedRewardJournal.Save(root,p);}
        }
        if(p.State!="DrawStarted"||p.Hand.Length==0)throw new InvalidDataException("原抽牌操作身份丢失。");
        var op=new OperationId(p.Hand);var result=api.GetOperationResult(op);
        if(!result.IsSuccess)throw new InvalidDataException("等待原抽牌的操作结果。");
        if(result.Value.Status==OperationStatus.Accepted)return;
        var receipt=card.GetHandEntry(frame.Scope,host.LocalPlayer,op);
        if(!receipt.IsSuccess||receipt.Value.Lines.Count!=1)
        {
            if((result.Value.Status==OperationStatus.Cancelled||result.Value.Status==OperationStatus.Rejected)&&!result.Value.Steps.Any(s=>s.Applied))
            {p.State="Expired";p.Detail=result.Value.Status.ToString();CheckedRewardJournal.Save(root,p);return;}
            throw new InvalidDataException("原抽牌动作已进入，等待本张牌的真实去向。");
        }
        var row=receipt.Value.Lines[0];if(row.Outcome==HandOutcome.Waiting)return;
        p.State="Drawn";p.Detail=row.Outcome+"/"+(row.InstanceId??"");CheckedRewardJournal.Save(root,p);
    }
}
