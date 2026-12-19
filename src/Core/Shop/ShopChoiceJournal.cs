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
    internal sealed class ChoiceOrder
    {
        public int Schema {get;set;}=1;
        public string Operation {get;set;}="";
        public string Player {get;set;}="";
        public string Adventure {get;set;}="";
        public string Identity {get;set;}="";
        public string Entry {get;set;}="";
        public long Shelf {get;set;}
        public int Seen {get;set;}
        public int Price {get;set;}
        public int MoneyBefore {get;set;}
        public int PurchasesBefore {get;set;}
        public int? WalletAfterDelivery {get;set;}
        public string Phase {get;set;}="Prepared";
        public string? Selection {get;set;}
        public SortedDictionary<string,string> Facts {get;set;}=new SortedDictionary<string,string>(StringComparer.Ordinal);
        public ShopBundle[] Options {get;set;}=Array.Empty<ShopBundle>();
        internal ShopReceipt Receipt(ShopTradeStatus status,string reason="")
        {
            bool paid=Phase=="Paid"||Phase=="Claiming"||Phase=="Delivered";
            var assets=Phase=="Delivered"&&status==ShopTradeStatus.Delivered?Options.Single(o=>o.Id==Selection).Assets.Select(a=>a.Instance):Array.Empty<string>();
            return new ShopReceipt(new OperationId(Operation),status,new OwnerRef(OwnerKind.Player,Player),Entry,Seen,paid?Price:0,
                MoneyBefore,status==ShopTradeStatus.Delivered&&WalletAfterDelivery.HasValue?WalletAfterDelivery.Value:paid?MoneyBefore-Price:MoneyBefore,
                new Revision(Shelf),reason,paid?Options.Select(o=>o.Option()):Array.Empty<ShopOption>(),assets)
                {Continuation=Phase switch {"Prepared"=>ShopContinuation.Reveal,"Charging"=>ShopContinuation.ReconcilePayment,
                    "Paid"=>ShopContinuation.Choose,"Claiming"=>ShopContinuation.ResumeDelivery,_=>ShopContinuation.None}};
        }
        internal ShopTradeStatus Status=>Phase switch {"Paid" or "Claiming"=>ShopTradeStatus.ChoicePurchased,"Delivered"=>ShopTradeStatus.Delivered,"Charging"=>ShopTradeStatus.NeedsReconciliation,
            "Cancelled"=>ShopTradeStatus.Cancelled,_=>ShopTradeStatus.AwaitingReveal};
    }
    internal sealed class ShopChoiceJournal
    {
        private readonly string root;
        private readonly Action<string> log;
        // A test may terminate between a native write and its journal acknowledgement.
        internal Action<string>? AfterNativeWrite;
        internal ShopChoiceJournal(string root,Action<string> log){this.root=root;this.log=log;}
        private static string Identity(string player,string adventure,string? order)=>AtomicFileStore.Key(new JArray(player,adventure,new JValue(order)).ToString(Formatting.None));
        private static string Folder(IShopAccount account)=>"Shop/"+Identity(account.Player,account.Adventure,null).Substring(0,24);
        private static string Filename(IShopAccount account,string operation)=>Identity(account.Player,account.Adventure,operation).Substring(0,32);
        private string OrderPath(IShopAccount account,string operation)=>AtomicFileStore.Resolve(root,Folder(account)+"/"+Filename(account,operation)+".json");
        private FileStream Lock(IShopAccount account)
        {
            string path=AtomicFileStore.Resolve(root,Folder(account)+"/writer.lock");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        }
        private static bool Healthy(ChoiceOrder row,IShopAccount account)
        {
            if(row.Schema!=1||row.Player!=account.Player||row.Adventure!=account.Adventure||string.IsNullOrEmpty(row.Operation)||
                row.Identity!=Identity(row.Player,row.Adventure,row.Operation)||
                string.IsNullOrEmpty(row.Entry)||row.Price<0||row.Seen<0||row.MoneyBefore<row.Price||row.PurchasesBefore<0||
                row.PurchasesBefore==int.MaxValue||row.Options==null||row.Options.Length==0||
                row.Options.Any(o=>o==null||string.IsNullOrWhiteSpace(o.Id)||o.Assets==null||o.Assets.Length==0||o.IllustratedCount<0||o.IllustratedCount>o.Assets.Length||
                    o.Assets.Any(a=>a==null||string.IsNullOrWhiteSpace(a.Instance)||string.IsNullOrWhiteSpace(a.Definition)||a.Variables==null)||
                    o.Assets.Select(a=>a.Instance).Distinct(StringComparer.Ordinal).Count()!=o.Assets.Length)||
                row.Options.Select(o=>o.Id).Distinct(StringComparer.Ordinal).Count()!=row.Options.Length||row.Facts==null||
                row.Facts.Any(p=>(p.Key!="ChoicePurchased"&&p.Key!="Delivered")||
                    (p.Value!="Done"&&!p.Value.StartsWith("Dispatching/",StringComparison.Ordinal))))return false;
            return row.Phase switch {"Prepared" or "Charging" or "Paid" or "Cancelled"=>row.Selection==null,
                "Claiming" or "Delivered"=>row.Options.Any(o=>o.Id==row.Selection),_=>false};
        }
        private ChoiceOrder Read(string path,IShopAccount account)
        {
            var json=OperationJournal.Parse(AtomicFileStore.ReadUtf8(File.ReadAllBytes(path))) as JObject;
            if(json?["Schema"]?.Type!=JTokenType.Integer||json["MoneyBefore"]?.Type!=JTokenType.Integer||
                json["PurchasesBefore"]?.Type!=JTokenType.Integer||json["Price"]?.Type!=JTokenType.Integer||json["Phase"]?.Type!=JTokenType.String)
                throw new InvalidDataException("Malformed or unsupported shop order: "+Path.GetFileName(path));
            var order=json.ToObject<ChoiceOrder>();
            if(order==null||!Healthy(order,account)||Path.GetFileNameWithoutExtension(path)!=Filename(account,order.Operation))
                throw new InvalidDataException("Shop order identity, candidates or phase is invalid: "+Path.GetFileName(path));
            return order;
        }
        internal Action? Changed;
        internal long Revision {get;private set;}
        private void Write(IShopAccount account,ChoiceOrder row)
        {
            if(!Healthy(row,account))throw new InvalidDataException("Invalid candidate or order identity.");
            AtomicFileStore.Write(OrderPath(account,row.Operation),AtomicFileStore.Utf8(JsonConvert.SerializeObject(row,Formatting.None)));
            Revision++;Changed?.Invoke();
            Diag.For(log, "shop.choice")?.Write(
                ("order", row.Operation), ("owner", account.Player), ("save", AtomicFileStore.Key(account.Adventure)),
                ("phase", row.Phase), ("amount", row.Price), ("walletBefore", row.MoneyBefore),
                ("candidates", row.Options.Length), ("selection", row.Selection));
        }
        internal ChoiceOrder Prepare(IShopAccount account,OperationId operation,string entry,long shelf,int seen,int price,Func<ShopBundle[]> draw)
        {
            using var guard=Lock(account);
            string path=OrderPath(account,operation.Value);
            if(File.Exists(path))return Read(path,account);
            if(!account.CanCheckpoint)throw new InvalidOperationException("The original host save cannot be checkpointed.");
            if(price<0||account.Money<price)throw new InvalidOperationException("Insufficient balance.");
            var candidates=draw().Where(option=>option.Assets.Length>0).ToArray();
            if(candidates.Length==0)throw new EmptyShopPoolException();
            var row=new ChoiceOrder{Operation=operation.Value,Player=account.Player,Adventure=account.Adventure,Entry=entry,Shelf=shelf,Seen=seen,
                Price=price,MoneyBefore=account.Money,PurchasesBefore=account.Purchases,Options=candidates,Identity=Identity(account.Player,account.Adventure,operation.Value)};
            Write(account,row);
            return row;
        }
        internal ChoiceOrder? Find(IShopAccount account,OperationId operation)
        {string file=OrderPath(account,operation.Value);return File.Exists(file)?Read(file,account):null;}
        internal IReadOnlyList<ChoiceOrder> Pending(IShopAccount account)
            =>Records(account).Where(r=>r.Phase!="Delivered"&&r.Phase!="Cancelled").ToArray();
        private IEnumerable<ChoiceOrder> Records(IShopAccount account)
        {
            string directory=AtomicFileStore.Resolve(root,Folder(account));
            if(!Directory.Exists(directory))yield break;
            foreach(string path in Directory.EnumerateFiles(directory,"*.json").OrderBy(s=>s,StringComparer.Ordinal))
            {
                ChoiceOrder row;
                try{row=Read(path,account);}
                catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is JsonException||ex is UnauthorizedAccessException||
                    ex is ArgumentException||ex is FormatException||ex is OverflowException)
                {Diag.For(log, "shop.choice-file-rejected")?.Write(("file", Path.GetFileName(path)), ("reason", ex.GetBaseException()));continue;}
                yield return row;
            }
        }
        internal IEnumerable<ShopReceipt> Unpublished(IShopAccount account)
        {
            foreach(var row in Records(account))
            {
                if(row.Phase!="Paid"&&row.Phase!="Claiming"&&row.Phase!="Delivered")continue;
                foreach(var status in new[]{ShopTradeStatus.ChoicePurchased,ShopTradeStatus.Delivered})
                {
                    if(status==ShopTradeStatus.Delivered&&row.Phase!="Delivered")continue;
                    if(!row.Facts.TryGetValue(status.ToString(),out string recorded)||recorded!="Done")yield return row.Receipt(status);
                }
            }
        }
        internal bool BeginFact(IShopAccount account,ShopReceipt fact,OperationId parent)
        {
            using var guard=Lock(account);
            var row=Read(OrderPath(account,fact.Operation.Value),account);string key=fact.Status.ToString();
            if(row.Facts.TryGetValue(key,out string prior))
            {
                if(prior=="Done")return false;
                throw new InvalidDataException("The original continuation may already have run. Inspect its recorded parent "+prior+" for order "+row.Operation);
            }
            row.Facts.Add(key,"Dispatching/"+parent.Value);Write(account,row);return true;
        }
        internal void CompleteFact(IShopAccount account,ShopReceipt fact,OperationId parent)
        {
            using var guard=Lock(account);
            var row=Read(OrderPath(account,fact.Operation.Value),account);string key=fact.Status.ToString();
            if(!row.Facts.TryGetValue(key,out var prior)||prior!="Dispatching/"+parent.Value)throw new InvalidDataException("Shop continuation parent changed.");
            row.Facts[key]="Done";Write(account,row);
        }
        internal ChoiceOrder CancelUnrevealed(IShopAccount account,OperationId operation)
        {
            using var guard=Lock(account);var row=Read(OrderPath(account,operation.Value),account);
            if(row.Phase=="Prepared"){row.Phase="Cancelled";Write(account,row);}
            return row;
        }
        private void Pay(IShopAccount account,ChoiceOrder row)
        {
            if(!account.CanCheckpoint)throw new InvalidOperationException("The original player/save is not available for repair.");
            string? marker=account.PaymentMarker(row.Operation);
            if(marker=="Paid"||marker=="Delivered"){if(row.Phase=="Charging")account.Checkpoint();return;}
            if(marker!=null)throw new InvalidDataException("Unknown native purchase marker.");
            int after=row.MoneyBefore-row.Price;
            if(account.Money!=row.MoneyBefore||account.Purchases!=row.PurchasesBefore)
                throw new InvalidDataException("Wallet or purchase count changed without this order's native payment marker.");
            if(row.Price>0)account.Charge(row.Price);
            if(account.Money!=after)throw new InvalidDataException("The native wallet did not accept the recorded payment.");
            if(account.Purchases==row.PurchasesBefore)account.CountPurchase();
            if(account.Purchases!=row.PurchasesBefore+1)throw new InvalidDataException("The native purchase count did not advance.");
            account.SetPaymentMarker(row.Operation,"Paid");account.Checkpoint();
            AfterNativeWrite?.Invoke("payment");
        }
        internal ChoiceOrder Reveal(IShopAccount account,OperationId operation,int? priceAtFirstReveal=null)
        {
            using var guard=Lock(account);var row=Read(OrderPath(account,operation.Value),account);
            if(row.Phase=="Cancelled"||row.Phase=="Delivered")return row;
            if(row.Phase=="Prepared")
            {
                // While waiting behind an existing input, the payer may have spent money elsewhere.
                int currentPrice=priceAtFirstReveal??row.Price;
                if(currentPrice<0||account.Money<currentPrice)throw new InvalidOperationException("Insufficient balance at the first reveal.");
                row.Price=currentPrice;
                row.MoneyBefore=account.Money;row.PurchasesBefore=account.Purchases;row.Phase="Charging";Write(account,row);
                AfterNativeWrite?.Invoke("before-payment");
            }
            Pay(account,row);
            if(row.Phase=="Charging"){row.Phase="Paid";Write(account,row);}
            return row;
        }
        internal ChoiceOrder Claim(IShopAccount account,OperationId operation,string selected)
        {
            using var guard=Lock(account);var row=Read(OrderPath(account,operation.Value),account);
            var option=row.Options.SingleOrDefault(o=>o.Id==selected)??throw new InvalidDataException("Unknown frozen shop option.");
            if(row.Selection!=null&&row.Selection!=selected)throw new InvalidDataException("This order already selected another option.");
            if(row.Phase=="Cancelled"||row.Phase=="Prepared")throw new InvalidOperationException("The choice has not been purchased.");
            if(row.Phase=="Delivered"&&account.PaymentMarker(row.Operation)=="Delivered")return row;
            Pay(account,row);
            if(row.Phase!="Claiming"&&row.Phase!="Delivered"){row.Selection=selected;row.Phase="Claiming";Write(account,row);}
            foreach(var asset in option.Assets)
            {
                string key=row.Operation+"/grant/"+AtomicFileStore.Key(asset.Instance);
                string? evidence=account.PaymentMarker(key);
                if(evidence=="Delivered")continue;
                if(evidence=="Granting")
                {
                    if(!account.Owns(asset))throw new InvalidDataException("The in-flight native grant cannot be distinguished from a consumed item: "+asset.Instance);
                }
                else
                {
                    if(evidence!=null||account.Owns(asset))throw new InvalidDataException("Missing or contradictory native grant evidence for "+asset.Instance);
                    account.SetPaymentMarker(key,"Granting");account.Checkpoint();
                    account.Grant(asset);
                    if(!account.Owns(asset))throw new InvalidDataException("Native grant did not produce "+asset.Instance);
                }
                account.SetPaymentMarker(key,"Delivered");
                account.Checkpoint();AfterNativeWrite?.Invoke("grant");
            }
            account.SetPaymentMarker(row.Operation,"Delivered");account.Checkpoint();
            row.WalletAfterDelivery=account.Money;row.Phase="Delivered";Write(account,row);return row;
        }
    }
    internal sealed class EmptyShopPoolException : Exception
    {internal EmptyShopPoolException():base("The random shop has no valid candidates; nothing was charged."){}}
}
