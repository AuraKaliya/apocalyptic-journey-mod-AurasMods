using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Shop;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Shop
{
    // A materialized native item cannot safely be invoked again after losing its original window.
    // Record the intent before entering the game, and put the receipt digest beside the assets in the native save.
    internal sealed class ShopSettlementJournal
    {
        internal sealed class Entry
        {
            public int Schema=1;
            public string Identity="", Operation="", Player="", Save="", EntryId="", NativeInstance="", Kind="", Phase="Started";
            public int Seen, SettlementPrice, Amount, Before, After;
            public long Shelf;
            public string Target="", Reason="", NativeReceipt="", Continuation="";
            public ShopTradeStatus Status;
            public string[] Delivered=Array.Empty<string>();
            internal ShopReceipt Receipt(bool confirmed)
            {
                var status=confirmed?Status:ShopTradeStatus.NeedsReconciliation;
                string reason=confirmed?Reason:"The original native settlement has no confirmed matching receipt in this save. Inspect operation "+Operation+".";
                return new ShopReceipt(new OperationId(Operation),status,new OwnerRef(OwnerKind.Player,Player),EntryId,Seen,
                    Amount,Before,After,new Revision(Shelf),reason,instances:Delivered,target:Target.Length==0?null:Target);
            }
        }
        private readonly string root;
        private readonly Action<string> log;
        internal Action<string>? AfterWrite;
        internal ShopSettlementJournal(string root,Action<string> log){this.root=root;this.log=log;}
        private static string Hash(string owner,string save,string? operation)=>AtomicFileStore.Key(new JArray(owner,save,new JValue(operation)).ToString(Formatting.None));
        private static string Folder(IShopAccount account)=>"ShopOrders/"+Hash(account.Player,account.Adventure,null).Substring(0,24);
        private string Filename(IShopAccount account,string operation)=>AtomicFileStore.Resolve(root,Folder(account)+"/"+Hash(account.Player,account.Adventure,operation).Substring(0,32)+".json");
        private static string Marker(string operation)=>operation+"/settlement";
        private FileStream Lock(IShopAccount account)
        {
            string path=AtomicFileStore.Resolve(root,Folder(account)+"/writer.lock");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        }
        private static string ReceiptHash(Entry e)=>AtomicFileStore.Key(new JArray(e.Identity,(int)e.Status,e.EntryId,e.NativeInstance,
            e.Kind,e.Target,e.Seen,e.SettlementPrice,e.Amount,e.Before,e.After,e.Shelf,e.Reason,new JArray(e.Delivered)).ToString(Formatting.None));
        private static bool RequiresNative(Entry e)=>e.Status!=ShopTradeStatus.Rejected||e.Before!=e.After;
        private Entry Read(IShopAccount account,string path,string? expected=null)
        {
            var doc=OperationJournal.Parse(AtomicFileStore.ReadUtf8(File.ReadAllBytes(path))) as JObject;
            if(doc?["Schema"]?.Type!=JTokenType.Integer||doc["Operation"]?.Type!=JTokenType.String||doc["Phase"]?.Type!=JTokenType.String||
                doc["Before"]?.Type!=JTokenType.Integer||doc["Seen"]?.Type!=JTokenType.Integer||doc["Shelf"]?.Type!=JTokenType.Integer)
                throw new InvalidDataException("Incomplete shop settlement document.");
            var e=doc.ToObject<Entry>()!;
            if(e.Schema!=1||e.Player!=account.Player||e.Save!=account.Adventure||string.IsNullOrEmpty(e.Operation)||
                (expected!=null&&e.Operation!=expected)||e.Identity!=Hash(e.Player,e.Save,e.Operation)||
                Path.GetFileNameWithoutExtension(path)!=e.Identity.Substring(0,32)||string.IsNullOrEmpty(e.EntryId)||e.Target==null||e.Continuation==null||e.Shelf<0||
                e.Seen<0||e.SettlementPrice<0||e.Delivered==null||e.Delivered.Any(string.IsNullOrEmpty)||
                !Enum.IsDefined(typeof(ShopTradeStatus),e.Status)||(e.Phase!="Started"&&e.Phase!="Observed"&&e.Phase!="Final")||
                (e.Phase!="Started"&&e.NativeReceipt!=ReceiptHash(e)))
                throw new InvalidDataException("Native shop receipt identity, fields or digest do not match the original settlement.");
            return e;
        }
        private void Write(IShopAccount account,Entry entry)=>AtomicFileStore.Write(Filename(account,entry.Operation),
            AtomicFileStore.Utf8(JsonConvert.SerializeObject(entry,Formatting.None)));
        internal (Entry Entry,bool New) Begin(IShopAccount account,OperationId id,ShopQuote quote,ShopLine? line,int price,int before,string? target)
        {
            using var guard=Lock(account);
            string path=Filename(account,id.Value);
            if(File.Exists(path))return(Read(account,path,id.Value),false);
            var entry=new Entry{Identity=Hash(account.Player,account.Adventure,id.Value),Operation=id.Value,Player=account.Player,
                Save=account.Adventure,EntryId=quote.Entry?.Id??"refresh",NativeInstance=line?.Instance??"",Kind=line?.Kind.ToString()??"Refresh",
                Seen=quote.Price,SettlementPrice=price,Before=before,After=before,Shelf=quote.ShelfRevision.Value,Target=target??""};
            Write(account,entry);AfterWrite?.Invoke("before-native");return(entry,true);
        }
        internal void Finish(IShopAccount account,Entry e,ShopReceipt receipt)
        {
            using var guard=Lock(account);
            var original=Read(account,Filename(account,e.Operation),e.Operation);
            if(original.Phase!="Started")throw new InvalidDataException("This native shop operation is already settling.");
            e.Status=receipt.Status;e.Amount=receipt.ActualAmount;e.After=receipt.WalletAfter;e.Shelf=receipt.ShelfRevision.Value;
            e.Target=receipt.TargetCard??e.Target;e.Reason=receipt.Reason;e.Delivered=receipt.DeliveredInstances.ToArray();
            e.NativeReceipt=ReceiptHash(e);e.Phase="Observed";Write(account,e);
            if(RequiresNative(e))
            {
                account.SetPaymentMarker(Marker(e.Operation),e.NativeReceipt);
                account.Checkpoint();AfterWrite?.Invoke("native-checkpoint");
            }
            e.Phase="Final";Write(account,e);
            Diag.For(log, "shop.native-receipt")?.Write(
                ("order", e.Operation), ("payer", e.Player), ("kind", e.Kind),
                ("nativeInstance", e.NativeInstance), ("status", e.Status));
        }
        private static bool Confirmed(IShopAccount account,Entry entry)=>entry.Phase!="Started"&&
            (!RequiresNative(entry)||account.PaymentMarker(Marker(entry.Operation))==entry.NativeReceipt);
        internal ShopReceipt? Find(IShopAccount account,OperationId id)
        {
            string path=Filename(account,id.Value);if(!File.Exists(path))return null;
            var e=Read(account,path,id.Value);return e.Receipt(Confirmed(account,e));
        }
        internal IEnumerable<ShopReceipt> Unpublished(IShopAccount account)
        {
            string folder=AtomicFileStore.Resolve(root,Folder(account));if(!Directory.Exists(folder))yield break;
            foreach(string path in Directory.EnumerateFiles(folder,"*.json").OrderBy(x=>x,StringComparer.Ordinal))
            {
                Entry entry;
                try{entry=Read(account,path);}
                catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is JsonException||ex is UnauthorizedAccessException||
                    ex is ArgumentException||ex is FormatException||ex is OverflowException)
                {Diag.For(log, "shop.settlement-file-rejected")?.Write(("file", Path.GetFileName(path)), ("reason", ex.GetBaseException()));continue;}
                if(!Confirmed(account,entry)){Diag.For(log, "shop.native-reconciliation")?.Write(("order", entry.Operation), ("phase", entry.Phase));continue;}
                if((entry.Status==ShopTradeStatus.Delivered||entry.Status==ShopTradeStatus.Refreshed)&&entry.Continuation!="Done")
                    yield return entry.Receipt(true);
            }
        }
        internal bool UpdateFact(IShopAccount account,ShopReceipt fact,OperationId parent,bool finish)
        {
            using var guard=Lock(account);
            var e=Read(account,Filename(account,fact.Operation.Value),fact.Operation.Value);
            if(!Confirmed(account,e))throw new InvalidDataException("The original native shop receipt has not been confirmed.");
            if(e.Continuation=="Done")return false;
            if(finish?e.Continuation!=parent.Value:e.Continuation.Length!=0)
                throw new InvalidDataException("Inspect the original continuation parent '"+e.Continuation+"' before modifying this native order.");
            e.Continuation=finish?"Done":parent.Value;e.Phase="Final";Write(account,e);return true;
        }
    }
}
