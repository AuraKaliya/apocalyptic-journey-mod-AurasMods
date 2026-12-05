using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Adventure.SharedInventory;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.SharedInventory
{
    internal sealed class StockItem
    {
        public string Id="",Definition="",Name="";
        public int Hp,Max;
        internal SharedItem Public()=>new SharedItem(Id,Definition,Name);
    }
    internal sealed class StockView
    {
        public string Id="",Generation="";
        public long Revision;
        public SharedItemKind Kind;
        public StockItem[] Items=Array.Empty<StockItem>();
    }
    internal sealed class MealEntry
    {
        public StockItem Item=new StockItem();
        public SharedClaimState State;
        public long EvidenceRevision;
        public bool AwaitingNativeCheckpoint;
        public bool Removed;
        public string Reason="";
        public MealVitals? Before,After;
        internal SharedClaimItem Snapshot(bool vitals)=>new SharedClaimItem(Item.Id,Item.Definition,State,Removed,Reason,vitals?Before:null,vitals?After:null);
    }
    internal sealed class ClaimRecord
    {
        public string Id="",Stock="",Generation="",Actor="",Recipient="",Operation="",Fingerprint="",Save="";
        public SharedItemKind Kind;
        public long Sequence;
        public List<MealEntry> Entries=new List<MealEntry>();
        internal SharedClaim Snapshot(bool vitals)=>new SharedClaim(Id,Stock,Actor,Recipient,new Api.Operations.OperationId(Operation),Sequence,Entries.Select(e=>e.Snapshot(vitals)));
    }
    internal sealed class SharedBook
    {
        public int Format=1;
        public string Save="",Host="";
        [JsonIgnore] internal string StoredDigest="";
        public Dictionary<string,string> Declarations=new Dictionary<string,string>(StringComparer.Ordinal);
        public Dictionary<string,ClaimRecord> Claims=new Dictionary<string,ClaimRecord>(StringComparer.Ordinal);
    }
    internal sealed class MealProof
    {
        public string Save="",Player="",Claim="",Item="";
        public SharedClaimState State=SharedClaimState.Reserved;
        public MealVitals? Before,After;
    }
    internal sealed class SharedLedger
    {
        private readonly string root;
        internal SharedLedger(string root)=>this.root=root;
        internal static string Key(params string[] fields)=>AtomicFileStore.Key(new JArray(fields).ToString(Formatting.None));
        internal static string Json(object? value)=>JsonConvert.SerializeObject(value,Formatting.None);
        internal static T Decode<T>(string raw)where T:class=>OperationJournal.Parse(raw).ToObject<T>()??throw new InvalidDataException("Shared inventory record is empty.");
        private string BookPath(string save,string host)=>AtomicFileStore.Resolve(root,"SharedInventory/host/"+Key(save,host).Substring(0,40)+".json");
        private string ProofPath(string save,string player,string claim,string item)=>AtomicFileStore.Resolve(root,"SharedInventory/local/"+Key(save,player,claim,item).Substring(0,40)+".json");
        internal SharedBook Open(string save,string host)
        {
            string path=BookPath(save,host);if(!File.Exists(path))return new SharedBook{Save=save,Host=host};
            var bytes=File.ReadAllBytes(path);var book=Decode<SharedBook>(AtomicFileStore.ReadUtf8(bytes));
            if(book.Format!=1||book.Save!=save||book.Host!=host||book.Claims==null||book.Declarations==null||
                book.Claims.Any(p=>p.Value==null||p.Value.Id!=p.Key||p.Value.Save!=save||string.IsNullOrEmpty(p.Value.Actor)||
                    string.IsNullOrEmpty(p.Value.Recipient)||p.Value.Entries==null||p.Value.Entries.Count==0||
                    p.Value.Entries.Any(e=>e?.Item==null||string.IsNullOrWhiteSpace(e.Item.Id)||!Enum.IsDefined(typeof(SharedClaimState),e.State))))
                throw new InvalidDataException("Cannot reconcile the original shared inventory journal: identity or shape differs.");
            book.StoredDigest=AtomicFileStore.Digest(bytes);return book;
        }
        internal void Write(SharedBook book)
        {
            string path=BookPath(book.Save,book.Host);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var writer=new FileStream(Path.ChangeExtension(path,".lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            if(AtomicFileStore.Fingerprint(path)!=book.StoredDigest)throw new IOException("Another host writer changed this save's shared inventory. Reload its original decisions.");
            var bytes=AtomicFileStore.Utf8(Json(book));AtomicFileStore.Write(path,bytes);book.StoredDigest=AtomicFileStore.Digest(bytes);
        }
        internal MealProof? ReadProof(string save,string player,string claim,string item)
        {
            var path=ProofPath(save,player,claim,item);if(!File.Exists(path))return null;
            var proof=Decode<MealProof>(File.ReadAllText(path));
            if(proof.Save!=save||proof.Player!=player||proof.Claim!=claim||proof.Item!=item||proof.Before==null)throw new InvalidDataException("Mismatched native meal receipt.");
            return proof;
        }
        internal void WriteProof(MealProof proof)=>AtomicFileStore.Write(ProofPath(proof.Save,proof.Player,proof.Claim,proof.Item),AtomicFileStore.Utf8(Json(proof)));
    }
}
