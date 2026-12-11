using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Api.Adventure.Wallets;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Wallets
{
    internal sealed class WalletOrder
    {
        public int Schema=1;
        public string Id="",Host="",Save="",Actor="",Provider="",LocalId="",Version="",Card="",Play="",Profile="";
        public string SettlementOperation="",SettlementStep="",Trade="";
        [JsonProperty(NullValueHandling=NullValueHandling.Ignore)] public string? VictoryPlan,VictoryChoice;
        public int TradeBefore;
        internal bool FromSettlement=>!string.IsNullOrEmpty(SettlementOperation);
        public int Step,Gold,Truth,MoneyBefore,Multiplier,MoneyAfter,TruthBefore,Proposal;
        public int? GoldPrimary,GoldAfterCallbacks,ActualTruth;
        public long Sequence;
        public bool GoldReported;
        [JsonIgnore] internal bool OriginalGoldBaseline;
        public CardWalletStatus Status;
        public string GoldSeal="",GoldBaseline="",TruthSeal="",Reason="",PreviousReservation="",PreviousRoleReservation="";
        internal string Field=>"Aura.Core.CardWallet."+Id;
        internal string Identity()=>FromSettlement?
            Hash(new[]{"damage-dividend",Host,Save,Actor,Provider,LocalId,SettlementOperation,SettlementStep}):
            Hash(new[]{Host,Save,Actor,Provider,LocalId,Card,Play,Step.ToString(CultureInfo.InvariantCulture)});
        internal string Terms()=>Hash(new[]{Id,Version,Profile,Proposal.ToString(CultureInfo.InvariantCulture),Gold.ToString(CultureInfo.InvariantCulture),
            Truth.ToString(CultureInfo.InvariantCulture),MoneyBefore.ToString(CultureInfo.InvariantCulture),Multiplier.ToString(CultureInfo.InvariantCulture),MoneyAfter.ToString(CultureInfo.InvariantCulture)});
        internal static string Hash(IEnumerable<string> values)=>AtomicFileStore.Key(JsonConvert.SerializeObject(values));
        internal bool Valid()=>Schema==1&&WalletNative.Digest(Id)&&Id==Identity()&&WalletNative.Digest(Save)&&!string.IsNullOrEmpty(Host)&&!string.IsNullOrEmpty(Actor)&&
            (VictoryPlan==null?VictoryChoice==null&&!(FromSettlement&&Card=="FamiliarVictoryGold"&&SettlementStep.StartsWith("victory/",StringComparison.Ordinal)):WalletNative.Digest(VictoryChoice))&&
            (VictoryPlan==null||Card=="FamiliarVictoryGold"&&LocalId==VictoryPlan+"/VictoryGold"&&SettlementStep=="victory/"+VictoryPlan&&WalletNative.Digest(SettlementOperation)&&WalletNative.Digest(Version))&&
            !string.IsNullOrEmpty(Provider)&&!string.IsNullOrEmpty(LocalId)&&!string.IsNullOrEmpty(Card)&&!string.IsNullOrEmpty(Version)&&
            (FromSettlement?SettlementStep.Length>0&&Truth==0&&(Gold>0||WalletNative.Digest(Trade)):Guid.TryParseExact(Play,"N",out _))&&Step>0&&(Gold>=0||WalletNative.Digest(Trade))&&Truth>=0&&(Gold!=0||Truth>0||WalletNative.Digest(Trade))&&Enum.IsDefined(typeof(CardWalletStatus),Status);
        internal CardWalletReceipt Receipt(string? reason=null)=>new CardWalletReceipt(Id,Actor,Save,Play,Step,Card,
            reason!=null?CardWalletStatus.NeedsReconciliation:Status,Gold,Truth,Proposal==0?null:MoneyBefore,Proposal==0?null:MoneyAfter,GoldPrimary-MoneyBefore,GoldAfterCallbacks,ActualTruth,reason??Reason,SettlementOperation,SettlementStep);
    }
    internal sealed class PersonalWalletOrder
    {
        public int Schema=1;
        public string Id="",Actor="",Profile="",Host="",Save="",Terms="",Process="",GoldBeforeFile="",TruthBeforeFile="",TruthProof="";
        public bool GoldStarted,TruthStarted,TruthReserved,TruthSetterStarted,TruthObserved,TruthComplete;
        public int TruthBefore,TruthAfter;
        public int? GoldPrimary,GoldAfterCallbacks;
    }
    internal sealed class WalletJournal
    {
        private readonly string root;
        private readonly Action<string> log;
        internal WalletJournal(string root,Action<string> log){this.root=root;this.log=log;}
        private string DirectoryFor(string kind,string a,string b)=>AtomicFileStore.Resolve(root,"CardWallets/"+kind+"/"+WalletOrder.Hash(new[]{a,b}).Substring(0,20));
        private static string FileFor(string dir,string id)=>AtomicFileStore.Resolve(dir,id.Substring(0,30)+".json");
        private static void Write<T>(string path,T data)=>AtomicFileStore.Write(path,AtomicFileStore.Utf8(JsonConvert.SerializeObject(data)));
        private static T? Read<T>(string path) where T:class
        {
            try{return JsonConvert.DeserializeObject<T>(AtomicFileStore.ReadUtf8(File.ReadAllBytes(path)))??throw new InvalidDataException("Wallet receipt is empty.");}
            catch(FileNotFoundException){return null;}catch(DirectoryNotFoundException){return null;}
        }
        internal IEnumerable<WalletOrder> List(string host,string save)
        {
            var dir=DirectoryFor("Host",host,save);
            string[] paths;try{paths=Directory.GetFiles(dir,"*.json");}catch(DirectoryNotFoundException){yield break;}
            foreach(var path in paths)
            {
                WalletOrder? row=null;
                try{row=Read<WalletOrder>(path);if(row==null||!row.Valid()||row.Host!=host||row.Save!=save||FileFor(dir,row.Id)!=path)throw new InvalidDataException("Wallet receipt identity mismatch.");}
                catch(Exception e){Diag.For(log, "wallet.journal-unavailable")?.Write(("item", Path.GetFileName(path)), ("reason", e.GetBaseException()));row=null;}
                if(row!=null)yield return row;
            }
        }
        internal void SaveOrder(WalletOrder order)
        {
            var path=FileFor(DirectoryFor("Host",order.Host,order.Save),order.Id);var prior=Read<WalletOrder>(path);
            if(prior!=null&&(!prior.Valid()||prior.Id!=order.Id||prior.Provider!=order.Provider||prior.Version!=order.Version||prior.Gold!=order.Gold||prior.Truth!=order.Truth))
                throw new InvalidDataException("Conflicting original wallet receipt.");
            Write(path,order);
        }
        internal PersonalWalletOrder ReadPerson(WalletOrder o,string profile)
        {
            var path=FileFor(DirectoryFor("Player",o.Actor,profile),o.Id);var stored=Read<PersonalWalletOrder>(path);
            if(stored!=null&&(stored.Schema!=1||stored.Id!=o.Id||stored.Actor!=o.Actor||stored.Profile!=profile||stored.Host!=o.Host||stored.Save!=o.Save))
                throw new InvalidDataException("Original player wallet intent belongs to different native data.");
            return stored??new PersonalWalletOrder{Id=o.Id,Actor=o.Actor,Profile=profile,Host=o.Host,Save=o.Save};
        }
        internal void SavePerson(PersonalWalletOrder p)=>Write(FileFor(DirectoryFor("Player",p.Actor,p.Profile),p.Id),p);
    }
}
