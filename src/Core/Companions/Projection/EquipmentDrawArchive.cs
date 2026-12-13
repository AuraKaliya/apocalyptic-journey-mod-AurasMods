using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Aura.Core.Companions.Collection;
using Aura.Core.Content.Resources;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private static string DrawBefore(CompanionCollectionFile.Development d,string catalog)
    {
        WishState(d,catalog);WishOrders(d);
        return Hash(Invariant(d.Revision),OperationJournal.Canonical(d.Body).ToString(Formatting.None));
    }
    private string DrawFolder(SessionAccess actor,string collection)
    {
        if(cards==null)throw new IOException("个人收藏原单目录不可用。");
        return AtomicFileStore.Resolve(cards.RecordDataRoot,"wishes/"+Hash(actor.Provider.Value,actor.Module.Value,actor.LocalPlayer.Id,collection).Substring(0,15));
    }
    private string DrawPath(SessionAccess actor,string c,string id,string extension)=>
        AtomicFileStore.Resolve(DrawFolder(actor,c),id.Substring(0,25)+extension);
    private static byte[]? OptionalDrawFile(string path)
    {
        try{return File.ReadAllBytes(path);}
        catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
    }
    private DrawOrder? ArchivedDraw(SessionAccess actor,string c,string id)
    {
        var bytes=OptionalDrawFile(DrawPath(actor,c,id,".order"));if(bytes==null)return null;
        var o=ReadOrder(JObject.Parse(AtomicFileStore.ReadUtf8(bytes)));
        if(o.Id!=id||o.Collection!=c||o.Player!=actor.LocalPlayer.Id||o.Provider!=actor.Provider.Value||o.Module!=actor.Module.Value||o.State!="Prepared")
            throw new IOException("独立的本次祈愿原单与当前个人、收藏或操作身份不符。");
        return o;
    }
    private DrawOrder ArchiveDraw(SessionAccess actor,DrawOrder typed)
    {
        checkedDrawFolders.Clear();
        var path=DrawPath(actor,typed.Collection,typed.Id,".order");
        ResourceCatalog.InstallOnce(path,AtomicFileStore.Utf8(JObject.FromObject(typed).ToString(Formatting.None)));
        return ArchivedDraw(actor,typed.Collection,typed.Id)??throw new IOException("尚未读回原祈愿的十件实物。");
    }
    private static string PaidField(DrawOrder o)=>"Aura.Core.EquipmentDraw/1/"+o.Id;
    private static ProfileTruthDebit DrawPayment(DrawOrder o)=>new(Hash(o.Id,o.Proof),o.Person,PaidField(o),o.Cost);
    private static string? NativeDrawStamp(GameRuntimeData profile,string field)
    {
        var disk=WalletNative.ReadProfile(profile);
        var saved=WalletNative.Marker(disk.Data["Variables"],field);profile.Variables.TryGetValue(field,out var live);
        if(saved!=live)throw new IOException("本人原钱包的内存印记与磁盘不一致。");
        return saved;
    }
    private string? PaymentWitness(SessionAccess actor,DrawOrder o)
    {
        var raw=OptionalDrawFile(DrawPath(actor,o.Collection,o.Id,".paid"));if(raw==null)return null;
        var row=JObject.Parse(AtomicFileStore.ReadUtf8(raw));string? stamp=(string?)row["stamp"];
        if((string?)row["id"]!=o.Id||(string?)row["terms"]!=o.Proof||stamp==null||(string?)row["proof"]!=Hash(o.Id,o.Proof,stamp)||
            stamp.Length!=0&&!DrawPayment(o).ReadStamp(stamp,out _,out _))throw new IOException("原扣款见证与冻结的个人祈愿不同。");
        return stamp;
    }
    private void RecordPaymentWitness(SessionAccess actor,DrawOrder o,string stamp)
    {
        var row=new JObject{["id"]=o.Id,["terms"]=o.Proof,["stamp"]=stamp,["proof"]=Hash(o.Id,o.Proof,stamp)};
        ResourceCatalog.InstallOnce(DrawPath(actor,o.Collection,o.Id,".paid"),AtomicFileStore.Utf8(row.ToString(Formatting.None)));
        if(PaymentWitness(actor,o)!=stamp)throw new IOException("原付款行为已有另一份结果。");
    }
    private static void VerifyDrawPaid(GameRuntimeData profile,DrawOrder o,string fieldStamp,int? expectedBefore,int? expectedAfter)
    {
        if(profile==null||profile.PlayerId!=o.Person||fieldStamp.Length==0||NativeDrawStamp(profile,PaidField(o))!=fieldStamp||
            !DrawPayment(o).ReadStamp(fieldStamp,out int before,out int after)||expectedBefore.HasValue&&before!=expectedBefore||expectedAfter.HasValue&&after!=expectedAfter)
            throw new IOException("原祈愿已受理，当时的真实钱包扣款印记缺失或被回滚。");
    }
    // A crash can leave the signed order on disk before the collection receives it.
    // Preserve the original pre-image check before *any* unrelated mutation. Only
    // restore the reservation inside that mutation. Payment still needs Recover.
    private readonly HashSet<(string Provider,string Module,string Player,string Profile,string Catalog)> checkedDrawFolders=new();
    private void RestorePendingDraw(string collection,JObject body,long revision,string? preparing)
    {
        if(cards==null)return;
        foreach(var catalog in draws.Values.Where(x=>x.Registration.Definition.Collection==collection))
        foreach(var actor in catalog.Owners)
        {
            string id=catalog.Registration.Id;
            var profile=GameRuntimeData.Instance?.PlayerId;
            if(!Named(profile))throw new InvalidDataException("需先取得本人资料以核对原祈愿。");
            var key=(actor.Provider.Value,actor.Module.Value,actor.LocalPlayer.Id,profile!,id);
            if(checkedDrawFolders.Contains(key))continue;
            var copy=new CompanionCollectionFile.Development((JObject)body.DeepClone(),revision);
            var order=OrphanDraw(actor,collection,id,copy);
            if(order==null){checkedDrawFolders.Add(key);continue;}
            if(preparing=="wish-prepare/"+order.Id)continue;
            RestoreReservation(body,revision,order);
        }
    }
    private static void RestoreReservation(JObject body,long revision,DrawOrder order)
    {
        var current=new CompanionCollectionFile.Development(body,revision);
        if(!order.Valid()||order.State!="Prepared"||order.Revision!=revision||
            order.BeforeInventory!=DrawBefore(current,order.Catalog)||WishOrders(current)[order.Id]!=null)
            throw new InvalidDataException("原祈愿与收藏前态不同，已保留原件等待核对。");
        WishOrders(current).Add(order.Id,JObject.FromObject(order));
    }
    private DrawOrder? OrphanDraw(SessionAccess actor,string collection,string catalog,CompanionCollectionFile.Development d)
    {
        var folder=DrawFolder(actor,collection);string[] files;
        try{files=Directory.GetFiles(folder,"*.order");}catch(DirectoryNotFoundException){return null;}
        var candidates=new List<DrawOrder>();
        foreach(var path in files)
        {
            var partial=Path.GetFileNameWithoutExtension(path);
            // A populated primary record already owns further recovery and survives a later upgrade or dismantle.
            if(WishOrders(d).Properties().Any(p=>p.Name.StartsWith(partial,StringComparison.Ordinal)))continue;
            try
            {
                var o=ReadOrder(JObject.Parse(AtomicFileStore.ReadUtf8(File.ReadAllBytes(path))));
                if(o.Catalog==catalog&&o.Provider==actor.Provider.Value&&o.Module==actor.Module.Value&&o.Player==actor.LocalPlayer.Id&&
                    o.Collection==collection&&o.Person==GameRuntimeData.Instance?.PlayerId&&o.Id.StartsWith(partial,StringComparison.Ordinal))
                    candidates.Add(o);
            }catch(Exception e)
            {
                Diag.For(log, "equipment.wish-archive-unavailable")?.Write(("file", partial), ("reason", e.GetType().Name));
                throw new IOException("未能核对独立祈愿原单，已保留收藏前态，请稍后重试。"+partial,e);
            }
        }
        return candidates.OrderBy(x=>x.Revision).ThenBy(x=>x.Id,StringComparer.Ordinal).FirstOrDefault();
    }
}
