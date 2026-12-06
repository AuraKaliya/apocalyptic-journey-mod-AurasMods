using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Data.Save;
using Mirror;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Rewards;

internal sealed partial class CheckedCardRewardService
{
    private sealed class Report
    {
        public string Id="",Stage="",Profile="",Physical="",Outcome="",Location="",Detail="";
        public CheckedRewardDraw? Draw;
        public PrizeMotion[] Motions=Array.Empty<PrizeMotion>();
    }
    private sealed class Sent {internal NetworkTicket? Ticket;internal int Attempt;internal DateTime Retry;}
    private readonly Dictionary<string,Sent> outgoing=new();
    private INetworkActionApi sender=null!;
    private IDisposable projection=null!;
    private DateTime next;
    private void Configure()
    {
        sender=network.Bind(host);
        var a=sender.RegisterNetworkAction<Report>(new NetworkActionSpec("CheckedPrizeReport",1,ScopeKind.Adventure,NetworkInitiator.RoomMember,
            "CheckedPrize.Owner.v1","CheckedPrize.Seal.v1","CheckedPrize.Receipt.v1"),
            c=>Verify(c.Player.Id,c.Payload,false),(stage,c)=>{
                var r=operations.StageNativeStep(host,stage,"prize/"+c.Payload.Id,()=>Verify(c.Player.Id,c.Payload,false),()=>
                {var done=Verify(c.Player.Id,c.Payload,true);if(!done.IsSuccess)throw new InvalidDataException(done.Error.Message);});
                return r.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Id):Result<string>.Failure(r.Error);
            });
        if(!a.IsSuccess)throw new InvalidOperationException(a.Error.Message);
        projection=network.RegisterMemberProjection("Rewards.CheckedPrize.v1",Project,Consume);
    }
    private static CheckedRewardOrder Parse(string id,string json)
    {
        var o=JsonConvert.DeserializeObject<CheckedRewardOrder>(json);
        if(o==null||o.Schema!=1||id!=o.Key()||id!=o.Id||o.Threshold<0||o.Rarity<1||o.Rarity>4||o.Step<1)
            throw new InvalidDataException("原奖品收据不匹配。");
        return o;
    }
    private IEnumerable<CheckedRewardOrder> For(string member)
    {
        if(!Authority)return remote.Values.Where(x=>x.Actor==member&&x.Save==saveIdentity()&&x.Host==network.CurrentMembership.HostMember).ToArray();
        var save=WalletNative.CurrentSave();var result=new List<CheckedRewardOrder>();if(save?.GameVars==null)return result;
        foreach(var cell in save.GameVars.Where(p=>p.Key.StartsWith(Prefix,StringComparison.Ordinal)).ToArray())
        {
            try{var o=Parse(cell.Key.Substring(Prefix.Length),cell.Value);if(o.Actor==member&&o.Save==saveIdentity()&&o.Host==host.LocalPlayer.Id)result.Add(o);}
            catch(Exception error){Issue(cell.Key,error);}
        }
        return result;
    }
    private static JObject Disk(SaveInfo save)=>WalletNative.ReadAdventure(save).Data;
    private static bool Recorded(JObject native,CheckedRewardOrder o)=>(string?)native["GameVars"]?[o.Reservation]==JsonConvert.SerializeObject(o);
    private static JToken Role(JObject native,string member)
    {
        var role=native["roleTable"]?[member];if((string?)role?["Id"]!=member)throw new InvalidDataException("原存档缺少该玩家。");return role!;
    }
    private void Write(SaveInfo save,CheckedRewardOrder o,RoleTable? role=null)
    {
        if(!Authority||o.Save!=saveIdentity()||o.Host!=host.LocalPlayer.Id||o.Id!=o.Key())throw new InvalidDataException("原主机或冒险已更换。");
        string body=JsonConvert.SerializeObject(o);bool had=save.GameVars.TryGetValue(o.Reservation,out var prior);
        if(role!=null&&role.Id!=o.Actor)throw new InvalidDataException("本人原角色不匹配。");
        try
        {
            if(role!=null){save.roleTable[o.Actor]=role;if(GameServer.Instance!=null)GameServer.Instance.RoleTables[o.Actor]=role;}
            save.GameVars[o.Reservation]=body;
            Aura.Core.Adventure.Modes.NativeAdventureSave.Write(save);
            var read=Disk(save);if(!Recorded(read,o))throw new InvalidDataException("等待原存档中的奖品授权。");
            if(o.State=="Granted"&&role!=null)
            {
                var original=Role(read,o.Actor);var prize=o.Draw??throw new InvalidDataException("原奖品身份缺失。");
                if((string?)original["SpecialVarMap"]?[o.Field]!=o.Stamp()||!SavedAsset(o,original)||
                    ((string?)original["SpecialVarMap"]?[o.MotionField]??"")!=o.MotionProof||
                    (NativePrizeAsset.Locate(original,o.AssetType,prize.Asset,prize.Relic)??"outside")!=o.Location)throw new InvalidDataException("原存档尚未证实本件资产及其入库回执。");
            }
        }
        catch{if(had)save.GameVars[o.Reservation]=prior!;else save.GameVars.Remove(o.Reservation);throw;}
        issues.Remove(o.Id);network.ProjectionsChanged();
    }
    private IReadOnlyDictionary<string,string> Project(ScopeRef scope,string member)
    {
        var result=new Dictionary<string,string>();if(!Authority||scope.Kind!=ScopeKind.Adventure||WalletNative.CurrentSave() is not SaveInfo save)return result;
        var rows=For(member).ToArray();if(rows.Length==0)return result;
        try
        {
            var disk=Disk(save);
            foreach(var o in rows)
            {
                if(!Recorded(disk,o)){Issue(o.Id,new InvalidDataException("原冒险的奖品授权暂不可核实。"));continue;}
                if(o.State=="Granted"&&((string?)Role(disk,o.Actor)["SpecialVarMap"]?[o.Field]!=o.Stamp()||!SavedAsset(o,Role(disk,o.Actor))||
                    o.ObservedMotion==o.Motion&&((string?)Role(disk,o.Actor)["SpecialVarMap"]?[o.MotionField]!=o.MotionProof||
                    (NativePrizeAsset.Locate(Role(disk,o.Actor),o.AssetType,o.Draw!.Asset,o.Draw.Relic)??"outside")!=o.Location)))
                {Issue(o.Id,new InvalidDataException("原角色收据已回滚。"));continue;}
                result[o.Id]=JsonConvert.SerializeObject(o);
            }
        }
        catch(Exception error){Issue("disk/"+member,error);}
        return result;
    }
    private void Consume(ScopeRef scope,IReadOnlyDictionary<string,string?> payload)
    {
        if(scope.Kind!=ScopeKind.Adventure||Authority)return;
        foreach(var pair in payload)
            try{if(pair.Value==null){remote.Remove(pair.Key);continue;}var o=Parse(pair.Key,pair.Value);if(o.Actor==host.LocalPlayer.Id&&o.Host==network.CurrentMembership.HostMember&&o.Save==saveIdentity())remote[o.Id]=o;}
            catch(Exception e){Issue(pair.Key,e);}
        next=DateTime.MinValue;
    }
    private Result<Unit> Verify(string member,Report m,bool apply)
    {
        try
        {
            if(!Authority||m==null||!CheckedRewardOrder.Digest(m.Id)||!Name(m.Profile)||member!=host.LocalPlayer.Id&&!network.CurrentMembership.Members.Contains(member))return Fail<Unit>(CoreErrorCode.NotAuthorized,"缺少原连接及个人凭据。");
            var save=WalletNative.CurrentSave()??throw new InvalidDataException("原冒险未打开。");
            if(!save.GameVars.TryGetValue(Prefix+m.Id,out var raw))return Fail<Unit>(CoreErrorCode.SourceUnavailable,"等待原出牌成功步。");
            var o=Parse(m.Id,raw);
            if(o.Actor!=member||o.Save!=saveIdentity()||o.Host!=host.LocalPlayer.Id||o.Profile!=""&&o.Profile!=m.Profile)
                return Fail<Unit>(CoreErrorCode.NotAuthorized,"已受理原单与玩家、存档或资料不符。");
            var disk=Disk(save);if(!Recorded(disk,o))return Fail<Unit>(CoreErrorCode.NeedsReconciliation,"原存档中的奖品授权已失配。");
            if(m.Stage=="checked")
            {
                if(o.VictoryBlessing)return ApproveVictoryPrize(save,o,m,apply);
                var d=m.Draw;
                if(d==null||!Name(m.Physical)||!o.Original.Split(',').Contains(Binding(o.Rule,m.Physical))||!CheckedRewardOrder.Digest(d.Pool)||
                    d.Count<0||d.Count>100000||d.Relic==""&&(d.Count!=0||d.Asset!=""||d.Source!="")||
                    d.Relic!=""&&(d.Roll<o.Threshold||d.Count<1||!Visible(d.Relic,o.Excluded)||!Guid.TryParseExact(d.Asset,"N",out _)||!CheckedRewardOrder.Digest(d.Source)||!CheckedRewardOrder.Digest(d.Release)))
                    return Fail<Unit>(CoreErrorCode.Conflict,"本人原骰、候选或实物身份不一致。");
                string fact=CheckedRewardOrder.Hash("native-prize-die",o.Save,o.Host,o.Actor,o.Play,o.Rule,m.Physical,o.Step,m.Profile,d.Signature());
                if(m.Outcome!=fact||!o.OwnerProof.Split(',').Contains(fact))return Fail<Unit>(CoreErrorCode.Conflict,"缺少原卡成功步骤签出的本人检定。");
                if(o.Draw!=null)return o.Draw.Signature()==d.Signature()&&o.Physical==m.Physical?Ok():Fail<Unit>(CoreErrorCode.Conflict,"原单已确认不同的检定。");
                if(d.Relic!="")
                {
                    var row=Singleton<GameConfigManager>.Instance.GetTable(DataType.Relic).GetOneById(d.Relic);
                    if(row==null||!row.TryGetValue("Rarity",out var level)||!int.TryParse(level,out var value)||value!=o.Rarity||RowSignature(row)!=d.Source||publishedSource(DataType.Relic,d.Relic)!=d.Release)
                        return Fail<Unit>(CoreErrorCode.SourceUnavailable,"原遗物表已更换，保留原奖品。");
                    var r=Role(disk,member);if(NativePrizeAsset.Locate(r,DataType.Relic,d.Asset,d.Relic)!=null)
                        return Fail<Unit>(CoreErrorCode.Conflict,"原存档中已存在同号遗物。");
                }
                if(apply){o.Profile=m.Profile;o.Physical=m.Physical;o.Draw=d;o.State=d.Relic==""?"DrawAuthorized":"RelicAuthorized";Write(save,o);}return Ok();
            }
            if(m.Stage=="motion"&&o.Draw?.Relic.Length>0&&(o.State=="RelicAuthorized"||o.State=="Granted"))
                return AdvanceMotion(save,o,m,apply);
            if(m.Stage=="granted"&&o.Draw?.Relic.Length>0&&(o.State=="RelicAuthorized"||o.State=="Granted"))
            {
                if(o.FirstLocation==""||o.MotionProof!=m.Outcome)return Fail<Unit>(CoreErrorCode.SourceUnavailable,"等待原物实际存取的批准序号。");
                if(o.State=="Granted"&&o.ObservedMotion==o.Motion)return (string?)Role(disk,member)["SpecialVarMap"]?[o.Field]==o.Stamp()&&
                    (string?)Role(disk,member)["SpecialVarMap"]?[o.MotionField]==o.MotionProof&&
                    SavedAsset(o,Role(disk,member))&&(NativePrizeAsset.Locate(Role(disk,member),o.AssetType,o.Draw.Asset,o.Draw.Relic)??"outside")==o.Location?Ok():Fail<Unit>(CoreErrorCode.NeedsReconciliation,"原档中的发放收据已回滚。");
                var recipient=WalletNative.HostRole(member);
                if(recipient==null||!MatchesCustody(o,recipient)||!ConfirmedAsset(o,recipient)||o.Location!=m.Location)
                    return Fail<Unit>(CoreErrorCode.SourceUnavailable,"等待原玩家真实遗物、取得凭据及已证明的永久栏位。");
                if(apply){o.ObservedMotion=o.Motion;o.State="Granted";Write(save,o,recipient);}return Ok();
            }
            if((m.Stage=="drawn"||m.Stage=="expired")&&o.Draw?.Relic==""&&(o.State=="DrawAuthorized"||o.State=="Drawn"||o.State=="Expired"))
            {
                string finish=m.Stage=="drawn"?"Drawn":"Expired";if(!Name(m.Detail)||o.State!="DrawAuthorized"&&o.State!=finish)return Fail<Unit>(CoreErrorCode.Conflict,"本次抽牌已另行结算。");
                if(apply&&o.State=="DrawAuthorized"){o.State=finish;o.Detail=m.Detail;Write(save,o);}return Ok();
            }
            return Fail<Unit>(CoreErrorCode.Conflict,"奖品尚未到达该步骤。");
        }
        catch(Exception error){Issue(m?.Id??"incoming",error);return Fail<Unit>(CoreErrorCode.NeedsReconciliation,"本次原存档、原卡或个人奖品需要对账。");}
    }
    private void Send(ScopeRef scope,Report m)
    {
        if(!network.CurrentMembership.Connected&&Authority)
        {var local=Verify(host.LocalPlayer.Id,m,true);if(!local.IsSuccess)Issue(m.Id,new InvalidDataException(local.Error.Message));return;}
        string digest=CheckedRewardOrder.Hash(m);if(!outgoing.TryGetValue(digest,out var entry))outgoing[digest]=entry=new Sent();
        if(DateTime.UtcNow<entry.Retry)return;entry.Retry=DateTime.UtcNow.AddSeconds(1);
        if(entry.Ticket!=null)
        {
            var status=sender.GetNetworkResult(entry.Ticket);
            if(status.IsSuccess&&(status.Value.Status==OperationStatus.Accepted||status.Value.Status==OperationStatus.Committed))return;
            entry.Ticket=null;entry.Attempt++;
        }
        var result=sender.SubmitNetworkAction(new NetworkActionRequest<Report>("Core/CheckedPrizeReport",1,scope,"prize/"+digest+"/"+entry.Attempt,m));
        if(result.IsSuccess)entry.Ticket=result.Value;
    }
}
