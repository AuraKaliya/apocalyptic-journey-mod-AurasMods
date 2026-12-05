using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Data.Save;
using Mirror;

namespace Aura.Core.Rewards;

internal sealed partial class CheckedCardRewardService
{
    private RoleTable? observedOwner;
    private readonly Dictionary<string,(CheckedRewardOrder Order,DataConfig? Body)> observedAssets=new(StringComparer.Ordinal);
    private static bool InitialArea(CheckedRewardOrder o,string s)=>o.VictoryBlessing?s=="blessingConfigs":s=="relicList"||s=="WithoutArmedRelicList";
    private static bool MatchesCustody(CheckedRewardOrder o,RoleTable role)=>o.FirstLocation.Length>0&&
        role.SpecialVarMap.TryGetValue(o.Field,out var stamp)&&stamp==o.Stamp()&&role.SpecialVarMap.TryGetValue(o.MotionField,out var proof)&&proof==o.MotionProof&&
        (NativePrizeAsset.Locate(role,o.AssetType,o.Draw!.Asset,o.Draw.Relic)??"outside")==o.Location;
    private void Track(CheckedRewardOrder o,RoleTable role,PersonalCheckedReward p)
    {
        if(!ReferenceEquals(observedOwner,role))
        {
            Unwatch();observedOwner=role;role.relicList.CollectionChanged+=Moved;role.WithoutArmedRelicList.CollectionChanged+=Moved;role.blessingConfigs.CollectionChanged+=Moved;
        }
        var d=o.Draw!;var obj=AssetItems(o,role).SingleOrDefault(c=>c?.InstanceID==d.Asset);
        if(!observedAssets.ContainsKey(d.Asset))observedAssets[d.Asset]=(o,obj);
        else if(obj!=null)observedAssets[d.Asset]=(o,obj);
    }
    private void Unwatch()
    {
        if(observedOwner!=null)
        {observedOwner.relicList.CollectionChanged-=Moved;observedOwner.WithoutArmedRelicList.CollectionChanged-=Moved;observedOwner.blessingConfigs.CollectionChanged-=Moved;}
        observedAssets.Clear();observedOwner=null;
    }
    private void Moved(object sender,NotifyCollectionChangedEventArgs e)
    {
        var role=observedOwner;
        if(role==null||!ReferenceEquals(role,RoleTable.Instance)||role.Id!=host.LocalPlayer.Id||
            !ReferenceEquals(sender,role.relicList)&&!ReferenceEquals(sender,role.WithoutArmedRelicList)&&!ReferenceEquals(sender,role.blessingConfigs))return;
        var old=e.OldItems?.OfType<DataConfig>().ToArray()??Array.Empty<DataConfig>();
        var added=e.NewItems?.OfType<DataConfig>().ToArray()??Array.Empty<DataConfig>();
        foreach(var tracked in observedAssets.Values.ToArray())
        {
            var o=tracked.Order;var target=o.Draw!;
            if(o.Actor!=role.Id||o.Save!=saveIdentity()||o.Host!=CurrentHost||o.VictoryBlessing!=ReferenceEquals(sender,role.blessingConfigs))continue;
            var removed=old.Any(x=>ReferenceEquals(x,tracked.Body));
            var inserted=added.FirstOrDefault(x=>x.InstanceID==target.Asset&&x.data.TryGetValue("Id",out var def)&&def==target.Relic);
            bool reset=e.Action==NotifyCollectionChangedAction.Reset&&tracked.Body!=null;
            if(!removed&&inserted==null&&!reset)continue;
            try
            {
                var path=CheckedRewardJournal.PathFor(root,o.Actor,o.Save,o.Id);using var held=CheckedRewardJournal.Lock(path);
                var p=CheckedRewardJournal.Read(path,o.Id,o.Actor,o.Save);if(p==null||p.State!="Granted")continue;
                string before=p.Motions.LastOrDefault()?.After??p.Location;
                string source=o.VictoryBlessing?"blessingConfigs":ReferenceEquals(sender,role.relicList)?"relicList":"WithoutArmedRelicList";
                string after=NativePrizeAsset.Locate(role,o.AssetType,target.Asset,target.Relic)??"outside";
                if(before==after||reset&&before!=source||removed&&before!=source||inserted!=null&&after!=source)continue;
                if(inserted!=null&&!ReferenceEquals(inserted,tracked.Body)&&before!="outside")throw new InvalidDataException("原库存编号被其他实物替换。");
                if(reset&&!removed&&inserted==null&&after!="outside")continue;
                string prior=p.Motions.LastOrDefault()?.Proof??o.Stamp();
                if(!role.SpecialVarMap.TryGetValue(o.Field,out var stamp)||stamp!=o.Stamp()||
                    !role.SpecialVarMap.TryGetValue(o.MotionField,out var last)||last!=prior)throw new InvalidDataException("本人存取凭据尚未匹配原物。");
                long n=p.Motions.Count+1L;var move=new PrizeMotion{Serial=n,Prior=prior,Before=before,After=after,Proof=o.NextMotion(n,prior,after)};
                p.Motions.Add(move);CheckedRewardJournal.Save(root,p);
                role.SpecialVarMap[o.MotionField]=move.Proof;observedAssets[target.Asset]=(o,inserted??tracked.Body);next=DateTime.MinValue;
            }
            catch(Exception ex){Issue(o.Id,ex);}
        }
    }
    private void ReportCustody(ScopeRef scope,CheckedRewardOrder o,RoleTable role,PersonalCheckedReward p)
    {
        if(!InitialArea(o,p.Location))throw new InvalidDataException("原获奖栏位不同。");
        if(o.Motion<0||o.Motion>p.Motions.Count||o.Motion>0&&p.Motions[(int)o.Motion-1].Proof!=o.MotionProof)
            throw new InvalidDataException("本人的实物存取记录比原存档旧或分支不同。");
        if(o.FirstLocation.Length==0||o.Motion<p.Motions.Count)
        {
            Send(scope,new Report{Id=o.Id,Profile=p.Profile,Stage="motion",Location=p.Location,Outcome=p.Resolved,
                Motions=p.Motions.Skip((int)o.Motion).Take(24).ToArray()});return;
        }
        var custody=o.Motion==0?o.Stamp():p.Motions[(int)o.Motion-1].Proof;
        string area=p.Motions.LastOrDefault()?.After??p.Location;
        if(o.MotionProof!=custody||o.Location!=area||!MatchesCustody(o,role))throw new InvalidDataException("本人实际栏位与已认证的存取序号不同，保留原物。");
        if(o.State=="Granted"&&o.ObservedMotion==o.Motion)return;
        if(NetworkClient.active&&!NetworkServer.active)PlayerManager.Instance.CmdSyncRoleTable(role);
        Send(scope,new Report{Id=o.Id,Profile=p.Profile,Stage="granted",Location=area,Outcome=custody});
    }
    private Result<Unit> AdvanceMotion(SaveInfo save,CheckedRewardOrder o,Report report,bool apply)
    {
        if(!InitialArea(o,report.Location)||o.FirstLocation!=""&&o.FirstLocation!=report.Location||
            report.Motions==null||report.Motions.Length>24||!o.OwnerProof.Split(',').Contains(report.Outcome)||
            report.Outcome!=CheckedRewardOrder.Hash("native-prize-die",o.Save,o.Host,o.Actor,o.Play,o.Rule,o.Physical,o.Step,o.Profile,o.Draw!.Signature()))
            return Fail<Unit>(CoreErrorCode.Conflict,"原奖品取得证明或最初栏位不同。");
        long serial=o.Motion;string area=o.FirstLocation==""?report.Location:o.Location;string prior=o.MotionProof==""?o.Stamp():o.MotionProof;
        foreach(var item in report.Motions)
        {
            if(item==null||item.After!="outside"&&!InitialArea(o,item.After)||item.Serial!=serial+1||item.Before!=area||item.Prior!=prior||
                item.After==area||item.Proof!=o.NextMotion(item.Serial,prior,item.After))return Fail<Unit>(CoreErrorCode.Conflict,"原实物移动序号有缺口。");
            serial=item.Serial;area=item.After;prior=item.Proof;
        }
        if(apply&&(o.FirstLocation==""||o.Motion<serial))
        {o.FirstLocation=report.Location;o.Location=area;o.Motion=serial;o.MotionProof=prior;Write(save,o);}
        return Ok();
    }
}
