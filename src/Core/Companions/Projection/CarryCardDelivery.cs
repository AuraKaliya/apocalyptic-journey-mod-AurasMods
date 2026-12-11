using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using Newtonsoft.Json;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed partial class BattleApi : ICompanionEntryCardApi
    {
        public Result<IReadOnlyList<CompanionEntryCard>> GetEntryCards(ScopeRef battle)
        {
            var ok=actor.CheckRead(battle);if(!ok.IsSuccess)return Result<IReadOnlyList<CompanionEntryCard>>.Failure(ok.Error);
            if(battle.Kind!=ScopeKind.Battle||!actor.HasLocalPlayer)return Fail<IReadOnlyList<CompanionEntryCard>>(CoreErrorCode.NotAuthorized,"需要原战斗及本机玩家。");
            var list=new List<CompanionEntryCard>();
            var zones=w.cards?.Bind(actor).GetCardZones(battle,actor.LocalPlayer);
            foreach(var row in w.localCarries.Where(p=>p.Key.Battle.Equals(battle)&&p.Value.Offer.Owner==actor.LocalPlayer.Id).OrderBy(p=>p.Key.Rule,StringComparer.Ordinal))
            {
                var l=row.Value;var n=l.Notice;
                var physical=n?.Physical.Length>0?n.Physical:null;
                CardZone? where=physical!=null&&zones?.IsSuccess==true?zones.Value.Cards.FirstOrDefault(x=>x.InstanceId==physical)?.Zone:null;
                list.Add(new CompanionEntryCard(row.Key.Rule,l.Offer.Load.Individual,n?.Token??"",l.Closed?"Closed":l.Paying.Length>0?"WaitingForHost":n?.Phase.ToString()??"AwaitingEntry",
                    physical,where,n?.Exchanges??0,n?.Cost??0,l.LastIssue.Length>0?l.LastIssue:n?.Receipt,n?.Reason??""));
            }
            return Result<IReadOnlyList<CompanionEntryCard>>.Success(list.AsReadOnly());
        }
    }
    private void TickCarryCards(ScopeRef battle)
    {
        if(sender==null||authority==null||cards?.Source is not NativeCombatCards n)return;
        foreach(var entry in localCarries.Where(x=>x.Key.Battle.Equals(battle)).ToArray())
        {
            var local=entry.Value;
            if(local.Closed||!ActualCarryOwner(battle,local))continue;
            try
            {
            if(local.Opening==null)
            {
                if(local.NextOpen>DateTime.UtcNow)continue;
                var sent=sender.SubmitNetworkAction(new NetworkActionRequest<CarryOffer>(commandPrefix+"CarryEntry",1,battle,
                    "entry/"+local.Offer.Load.Rule+"/"+local.Offer.Load.Fingerprint+"/"+local.OpenAttempts,local.Offer));
                if(sent.IsSuccess)local.Opening=sent.Value;
                continue;
            }
            if(local.Notice==null)
            {
                var reply=sender.GetNetworkResult(local.Opening);
                if(reply.IsSuccess&&reply.Value.Status!=OperationStatus.Committed&&reply.Value.Status!=OperationStatus.Accepted)
                {
                    if(reply.Value.Status==OperationStatus.Rejected&&reply.Value.Error?.Code==CoreErrorCode.SourceUnavailable&&local.OpenAttempts<12)
                    {local.OpenAttempts++;local.Opening=null;local.NextOpen=DateTime.UtcNow.AddMilliseconds(500);continue;}
                    local.Closed=true;RoleIssue("entry/"+entry.Key.Rule,reply.Value.Error?.Message??reply.Value.Status.ToString());continue;
                }
            }
            if(scopes.IsAuthority&&carrySeats.TryGetValue((battle,local.Offer.Owner,local.Offer.Load.Rule),out var seat))local.Notice=seat.Notice;
            var notice=local.Notice;if(notice==null)continue;
            if(local.Paying!=""&&local.PaymentDeadline<=DateTime.UtcNow&&!cardEffects.ContainsKey((battle,local.Paying)))
            {
                var publicPlays=cards.Bind(authority).GetPublishedPlays(battle);
                var paid=publicPlays.IsSuccess?publicPlays.Value.FirstOrDefault(x=>x.Player.Id==notice.Owner&&x.PlayId==local.Paying):null;
                if(paid!=null&&paid.SuccessfulEffectSteps.Count==0&&local.Issued==notice.Physical)
                {local.Refund=notice.Physical;local.Paying="";}
                else{local.Closed=true;RoleIssue(notice.Token,"原付款缺少可确证的成功步骤或拒绝，原卡暂待核实。");continue;}
            }
            if(notice.Phase is CarryPhase.Closed or CarryPhase.Reconcile)
            {
                if(notice.Phase==CarryPhase.Reconcile)RoleIssue(notice.Token,notice.Reason);
                local.Closed=true;continue;
            }
            if(notice.Phase==CarryPhase.Restore)
            {
                if(local.Applying!=notice.Unit)
                {
                    var found=ForToken(battle,notice.Unit);
                    if(!found.IsSuccess||found.Value.Model?.Status is not StatusManager body||!ReferenceEquals(RoleBody(body.InstanceId),body)||
                        CarryBuffBar.GetValue(body) is not BuffBarUI bar||bar==null||bar.isDisplay||notice.Body==null)continue;
                    local.Applying=notice.Unit;local.Applied=null;local.ConfirmAttempts=0;
                    try{RestoreCarryBody(found.Value,notice.Body);local.RestoreResult=RememberCarryBody(found.Value,true).Digest();}
                    catch(Exception e){local.RestoreResult=e.GetBaseException().Message;RoleIssue(notice.Token,local.RestoreResult);}
                }
                if(local.Applied!=null)
                {
                    var reply=sender.GetNetworkResult(local.Applied);
                    if(reply.IsSuccess&&reply.Value.Status!=OperationStatus.Accepted&&reply.Value.Status!=OperationStatus.Committed)
                    {
                        if(reply.Value.Error?.Code==CoreErrorCode.StaleRevision&&local.ConfirmAttempts<32)
                        {local.ConfirmAttempts++;local.Applied=null;local.ConfirmAfter=DateTime.UtcNow.AddMilliseconds(350);}
                        else{local.Closed=true;RoleIssue(notice.Token,reply.Value.Error?.Message??"原精灵恢复回执未确认。");}
                    }
                }
                if(local.Applied==null&&local.ConfirmAfter<=DateTime.UtcNow)
                {
                    string evidence=local.RestoreResult.Length<=250?local.RestoreResult:local.RestoreResult.Substring(0,250);
                    var ack=sender.SubmitNetworkAction(new NetworkActionRequest<CarryApplied>(commandPrefix+"CarryApplied",1,battle,"restore/"+notice.Token+"/"+notice.Serial+"/"+local.ConfirmAttempts,
                        new CarryApplied{Token=notice.Token,Unit=notice.Unit,Serial=notice.Serial,Result=evidence}));
                    if(ack.IsSuccess)local.Applied=ack.Value;
                }
                continue;
            }
            var ui=Witch.UI.UIManager.Instance?.GetUI<FightUI>("FightUI");
            if(ui==null||local.Fight.fightType is FightType.Win or FightType.Loss or FightType.Escape or FightType.None)continue;
            if(local.Refund.Length!=0&&local.Paying==""&&notice.Physical==local.Refund)
            {
                RefundCarryCard(battle,local,notice,n);continue;
            }
            if(local.Issued==notice.Physical)continue;
            if(notice.Phase==CarryPhase.Recall&&(!ForToken(battle,notice.Unit).IsSuccess||ForToken(battle,notice.Unit).Value.Model==null))continue;
            bool deploy=notice.Phase==CarryPhase.Deploy;
            if(deploy&&notice.Exchanges>0&&FightUI.cardItemList.Count>=ui.CardTopCount)continue;
            string source=deploy?local.Offer.Template:local.Offer.Recall;
            string hash=deploy?local.Offer.TemplateDigest:local.Offer.RecallDigest;
            if(notice.Physical!=CarryPhysical(notice)||CarrySource(DataType.Card,source)!=hash)
            {local.Closed=true;RoleIssue(notice.Token,"原生出战卡或收回卡已经换版。");continue;}
            // An emitted native card can enter a queue or another native zone. Never call CreateCardItem a second time.
            local.Issued=notice.Physical;local.Refund="";local.Paying="";var raw=new DataConfig(source,DataType.Card);
            try
            {
                var fields=new Dictionary<string,string>(raw.data,StringComparer.Ordinal);
                var formats=IssuedEffect(battle,local.Offer.Template,local.Offer.DeploySignature)?.EntryPresentation;
                var species=GameConfigManager.Instance?.GetOne(DataType.Enemy,local.Offer.Load.Species);
                if(deploy&&species!=null)foreach(string language in new[]{"","_en","_zh-Hant","_ja"})
                {
                    string label=species.GetValueOrDefault("Name"+language,"")??"";
                    if(string.IsNullOrWhiteSpace(label))label=species.GetValueOrDefault("Name",local.Offer.Load.Species);
                    foreach(string prop in new[]{"Name"+language,"Description"+language})
                        if(formats!=null&&formats.TryGetValue(prop,out var text))fields[prop]=text.Replace("{name}",label);
                }
                raw.data=fields;raw.Vars["Aura.Companion.Carry"]=notice.Token;raw.Vars["TotalExCost"]=deploy?Invariant(notice.Cost):"0";
                local.Physical=raw;n.RegisterIssuedOriginal(raw,notice.Physical);ui.CreateCardItem(raw);
                var actual=n.Read(authority.LocalPlayer).Find(notice.Physical);
                Diag.For(log, "companion.entry-card-delivered")?.Write(
                    ("owner", notice.Owner), ("rule", notice.Source), ("individual", local.Offer.Load.Individual),
                    ("receipt", notice.Receipt), ("phase", notice.Phase), ("original", notice.Physical),
                    ("exchanges", notice.Exchanges), ("extra", notice.Cost), ("zone", (actual?.Zone.ToString()??"pending-native-entry")));
            }
            catch(Exception e){RoleIssue(notice.Token,"原发牌回调结果待核："+e.GetBaseException().Message);}
            }
            catch(Exception e){local.Closed=true;RoleIssue(entry.Key.Rule,"本人的原出战卡受理中断："+e.GetBaseException().Message);}
        }
    }
    private void FinishCarryPlay(ScopeRef battle,PendingEffect attempted,NetworkActionReceipt receipt)
    {
        if(!carryPayments.TryGetValue((battle,attempted.Play),out var proof))return;
        var local=localCarries.Where(p=>p.Key.Battle.Equals(battle)&&p.Value.Paying==attempted.Play).Select(p=>p.Value).FirstOrDefault();
        if(local==null)return;
        local.Paying="";
        if(receipt.Status==OperationStatus.Rejected||receipt.Status==OperationStatus.Cancelled)
        {local.Refund=proof.Physical;Diag.For(log, "companion.entry-card-refund-pending")?.Write(("original", proof.Physical), ("source", attempted.Play));}
        if(receipt.Status==OperationStatus.NeedsReconciliation){local.Closed=true;RoleIssue(proof.Token,"原行动已发生部分效果，等待对账。");}
    }
    private void RefundCarryCard(ScopeRef battle,LocalCarry local,CarryNotice n,NativeCombatCards native)
    {
        if(authority==null||cards==null||local.Physical==null)return;
        var zones=cards.Bind(authority).GetCardZones(battle,authority.LocalPlayer);
        var line=zones.IsSuccess?zones.Value.Cards.FirstOrDefault(c=>c.InstanceId==n.Physical):null;
        if(line==null||line.Zone==CardZone.Resolving||line.Zone==CardZone.QueuedHand)return;
        if(line.Zone==CardZone.Hand){local.Refund="";return;}
        if(line.Zone!=CardZone.Removed&&line.Zone!=CardZone.Discard)return;
        var ui=Witch.UI.UIManager.Instance?.GetUI<FightUI>("FightUI");
        if(ui==null||FightUI.cardItemList.Count>=ui.CardTopCount)return;
        var action=operations.Bind(authority);var api=cards.Bind(authority);
        string child="entry-refund/"+n.Physical+"/"+local.LastIssue;
        var begin=action.BeginOperation(new OperationRequest(battle,child,authority.LocalPlayer,"Companions.EntryRefund"));
        if(!begin.IsSuccess)return;
        if(begin.Value.IsNew)
        {
            var tx=begin.Value.Transaction!;
            var staged=api.RequestHandEntry(tx,authority.LocalPlayer,zones.Value.Revision,new HandEntryRequest(HandEntryKind.Take,n.Physical,source:line.Zone),new OverflowPolicy(OverflowKind.KeepSource));
            if(!staged.IsSuccess){action.Cancel(tx,CancelReason.PrerequisiteLost);local.Refund="";RoleIssue(n.Token,staged.Error.Message);return;}
            var final=action.Commit(tx);if(!final.IsSuccess){local.Refund="";RoleIssue(n.Token,final.Error.Message);return;}
        }
        var report=api.GetHandEntry(battle,authority.LocalPlayer,begin.Value.Operation);local.Refund="";
        var returned=report.IsSuccess?report.Value.Lines.FirstOrDefault(x=>x.InstanceId==n.Physical):null;
        Diag.For(log, "companion.entry-card-refund")?.Write(("original", n.Physical), ("outcome", returned?.Outcome), ("zone", returned?.Destination));
    }
}
