using System;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Aura.Core.Companions.Collection;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private static bool OriginalDrawPaid(CompanionRosterBootstrap rules,string owner,string token)
    {
        var profile=GameRuntimeData.Instance;
        if(!Named(token)||rules.LegacyDebitField==null||profile==null||profile.PlayerId!=owner)
            throw new InvalidDataException("缺少旧祈愿本人的钱包或原操作号。");
        if(!profile.Variables.TryGetValue(rules.LegacyDebitField,out var live)||!live.Split('|').Contains(token,StringComparer.Ordinal))return false;
        string disk=WalletNative.Marker(WalletNative.ReadProfile(profile).Data["Variables"],rules.LegacyDebitField)??"";
        return disk.Split('|').Contains(token,StringComparer.Ordinal);
    }

    private string? ReadOriginalCancellation(RosterSource entry,string owner,string digest,DeferredRosterDraw draw)
    {
        if(draw.PreparationPath.Length<1 || draw.PreparationPath.Length>8 || draw.PreparationPath.Any(p=>!Named(p,100)))return null;
        var manager=GameConfigManager.Instance;
        var mod=manager?.modConfigs?.SingleOrDefault(m=>m.ModId==entry.Owner.Provider.Value&&m.Enabled);
        if(manager==null||mod==null)return null;
        var original=FindRosterOrigin(entry,mod.DirectoryName,owner,manager.PlayerId);
        if(original==null||AtomicFileStore.Digest(original.Bytes)!=digest)return null;
        string? result=null;
        var parse=new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error};
        foreach(var file in new[]{original}.Concat(original.Aliases))
        {
            if(!File.Exists(file.Path)||File.GetLastWriteTimeUtc(file.Path)<=File.GetLastWriteTimeUtc(file.Archive))return null;
            byte[]? changed=ReadRosterBytes(file.Path,64*1024*1024);
            if(changed==null)return null;
            string hash=AtomicFileStore.Digest(changed);
            if(hash==digest || result!=null&&result!=hash)return null;
            var before=JObject.Parse(AtomicFileStore.ReadUtf8(original.Bytes),parse);
            var after=JObject.Parse(AtomicFileStore.ReadUtf8(changed),parse);
            JObject? oldParent=before,newParent=after;
            foreach(var segment in draw.PreparationPath.Take(draw.PreparationPath.Length-1))
            {oldParent=oldParent?[segment] as JObject;newParent=newParent?[segment] as JObject;}
            string key=draw.PreparationPath.Last();
            if(oldParent?[key] is not JObject || newParent==null || newParent[key]!=null&&newParent[key]!.Type!=JTokenType.Null)return null;
            oldParent.Remove(key);newParent.Remove(key);
            if(draw.RevisionField is string revision)
            {
                if(!Named(revision,100) || before[revision]?.Type!=JTokenType.Integer || after[revision]?.Type!=JTokenType.Integer ||
                    !long.TryParse(before[revision]!.ToString(),out long prior) || !long.TryParse(after[revision]!.ToString(),out long next) ||
                    prior<0 || prior==long.MaxValue || next!=prior+1)return null;
                before.Remove(revision);after.Remove(revision);
            }
            if(!JToken.DeepEquals(before,after))return null; // Every other asset, order and pity field must still be the original.
            result=hash;
        }
        var profile=GameRuntimeData.Instance;
        string? debit=entry.Declaration.LegacyDebitField;
        if(profile==null||profile.PlayerId!=owner||debit==null)return null;
        string live=profile.Variables.TryGetValue(debit,out var v)?v:"";
        string disk=WalletNative.Marker(WalletNative.ReadProfile(profile).Data["Variables"],debit)??"";
        return live.Split('|').Contains(draw.Token,StringComparer.Ordinal)||disk.Split('|').Contains(draw.Token,StringComparer.Ordinal)?null:result;
    }

    private Result<Unit> ReconcileLegacyDraw(CaptureCollectionFile file,RosterSource entry,CompanionRosterBootstrap rules,string provider,string owner,string source,JObject original)
    {
        if(original["order"] is not JObject raw || (string?)original["origin"]!=source || rules.EquipmentCatalog==null ||
            (string?)original["catalog"]!=rules.EquipmentCatalog || (string?)original["hash"]!=Hash(source,owner,raw.ToString(Formatting.None)))
            return Fail<Unit>(CoreErrorCode.NeedsReconciliation,"待核旧祈愿的玩家、原件或摘要不符。");
        var pending=raw.ToObject<DeferredRosterDraw>();
        if(pending==null||!Named(pending.Token)||pending.Equipment.Count!=10)
            return Fail<Unit>(CoreErrorCode.NeedsReconciliation,"待核旧祈愿没有完整的十件实物。");
        bool paid=OriginalDrawPaid(rules,owner,pending.Token);
        string? cancellation=null;
        if(!paid && DateTime.UtcNow>=entry.NextCancellationCheck)
        {
            entry.NextCancellationCheck=DateTime.UtcNow.AddSeconds(5);
            cancellation=ReadOriginalCancellation(entry,owner,source,pending);
        }
        if(!paid&&cancellation==null)return Fail<Unit>(CoreErrorCode.NeedsReconciliation,"待核旧祈愿 "+pending.Token+"，等待本人的原扣费凭据或原仓库明确撤单。");
        var result=file.ChangeDevelopment(rules.Collection,provider,"Companions.OriginalEquipmentDraw","original/"+Hash(source,owner,pending.Token),
            "receive-original",new JArray(source,pending.Token,(string)original["hash"]!,cancellation??"paid"),d=>{
            if(!JToken.DeepEquals(d.Body["initialRoster"]?["pendingWish"],original) || !JToken.DeepEquals(WishState(d,rules.EquipmentCatalog),original["before"]))
                return Fail<(string,long,long)>(CoreErrorCode.NeedsReconciliation,"待核旧祈愿或其保底基线已经变化。");
            int before=d.Items.Count;
            if(cancellation!=null)
            {
                if(cancellation!=ReadOriginalCancellation(entry,owner,source,pending))
                    return Fail<(string,long,long)>(CoreErrorCode.StaleRevision,"原钱包或原仓库在确认撤单前发生变化。");
                var copy=(JObject)d.Body["initialRoster"]!;
                copy["cancelledWish"]=new JObject{["token"]=pending.Token,["origin"]=source,["cancellation"]=cancellation,["hash"]=(string?)original["hash"]};
                copy.Remove("pendingWish");return Result<(string,long,long)>.Success((rules.Collection,before,before));
            }
            if(!OriginalDrawPaid(rules,owner,pending.Token))
                return Fail<(string,long,long)>(CoreErrorCode.NeedsReconciliation,"原扣费凭据在入库前发生变化。");
            var transfer=new RosterTransfer{Pool=pending.Pool,TargetSet=pending.TargetSet,Pity=pending.Pity,Guarantee=pending.Guarantee};
            transfer.Equipment.AddRange(pending.Equipment);ImportRosterGear(d,rules,transfer,owner,true);
            var marker=(JObject)d.Body["initialRoster"]!;
            marker["receivedWish"]=new JObject{["token"]=pending.Token,["origin"]=source,["hash"]=(string?)original["hash"]};
            marker.Remove("pendingWish");return Result<(string,long,long)>.Success((rules.Collection,before,d.Items.Count));
        });
        return result.IsSuccess?Ok():Result<Unit>.Failure(result.Error);
    }
}
