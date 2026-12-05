#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Rewards;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Rewards
{
    internal interface IRewardAccount
    {
        string Save { get; }
        string Player { get; }
        int Wallet { get; }
        int CountInstance(RewardGrantKind kind,string instanceId);
    }
    internal interface IRewardGrantSource
    {
        IRewardAccount Account { get; }
        RewardGrantPlan? Describe(RewardRow row,RewardClaim claim);
    }
    internal sealed class RewardGrantPlan
    {
        internal readonly RewardGrantKind Kind;
        internal readonly string? NativeId,Instance;
        internal readonly int ExpectedWallet;
        internal readonly string[] Affected;
        internal int[] Amounts=Array.Empty<int>();
        internal RewardGrantPlan(RewardGrantKind kind,string? nativeId,string? instance,int expectedWallet,params string[] affected)
        { Kind=kind; NativeId=nativeId; Instance=instance; ExpectedWallet=expectedWallet; Affected=affected; }
    }
    internal sealed class RewardGrantRecord
    {
        public int Format=1;
        public string Operation="",Save="",Player="",Provider="",CallerProvider="",Module="",Reward="",Entry="";
        public RewardGrantKind Kind;
        public string? NativeId,Instance;
        public string[] Affected=Array.Empty<string>();
        public int[] Amounts=Array.Empty<int>();
        public int Before,Expected,BeforeInstances;
        public int? After,AfterInstances;
        public bool Observed;
    }
    internal sealed class RewardGrantJournal
    {
        private readonly string root;
        internal RewardGrantJournal(string root) => this.root=root;
        internal static string Key(params string[] parts) => AtomicFileStore.Key(new JArray(parts).ToString(Formatting.None));
        private string PathFor(string save,string player,string operation) =>
            AtomicFileStore.Resolve(root,"Rewards/Operations/" + Key(save,player,operation) + ".json");
        private static IDisposable Lock(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return new FileStream(path + ".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        }
        private static void Save(string path,RewardGrantRecord data) =>
            AtomicFileStore.Write(path,AtomicFileStore.Utf8(JsonConvert.SerializeObject(data)));
        private static RewardGrantRecord Load(string path,string save,string player,string operation)
        {
            var record=JsonConvert.DeserializeObject<RewardGrantRecord>(File.ReadAllText(path));
            if (record==null || record.Format!=1 || record.Save!=save || record.Player!=player || record.Operation!=operation ||
                string.IsNullOrEmpty(record.Reward) || string.IsNullOrEmpty(record.Entry) || record.Affected==null || !Enum.IsDefined(typeof(RewardGrantKind),record.Kind) ||
                record.Observed && !record.After.HasValue)
                throw new InvalidDataException("Invalid reward grant record for the requested save, actor and operation.");
            return record;
        }
        internal RewardGrantRecord Begin(IRewardAccount account,RewardLedger reward,string entry,string provider,string module,
            OperationId operation,RewardGrantPlan plan)
        {
            string save=account.Save,player=account.Player;
            if (string.IsNullOrEmpty(save) || string.IsNullOrEmpty(player) || player!=reward.Scope.Owner.Id)
                throw new InvalidOperationException("Cannot prove the receiving save and player for this reward.");
            string path=PathFor(save,player,operation.Value);
            using var lease=Lock(path);
            if (File.Exists(path))
            {
                var prior=Load(path,save,player,operation.Value);
                throw new InvalidOperationException("Reward operation already has durable evidence; original grant will not be replayed: " + prior.Operation);
            }
            var record=new RewardGrantRecord {Operation=operation.Value,Save=save,Player=player,Reward=reward.Scope.InstanceId,Entry=entry,
                Provider=reward.Find(entry)?.Provider ?? "Game",CallerProvider=provider,Module=module,Kind=plan.Kind,NativeId=plan.NativeId,Instance=plan.Instance,Affected=plan.Affected,
                Before=account.Wallet,Expected=plan.ExpectedWallet,Amounts=plan.Amounts,BeforeInstances=plan.Instance==null?0:account.CountInstance(plan.Kind,plan.Instance)};
            if ((record.Kind==RewardGrantKind.Card || record.Kind==RewardGrantKind.Relic) && (string.IsNullOrWhiteSpace(record.Instance) || record.BeforeInstances!=0))
                throw new InvalidOperationException("The proposed physical reward instance has no unique unclaimed identity.");
            Save(path,record);
            return record;
        }
        internal void Complete(IRewardAccount account,RewardGrantRecord record)
        {
            if (account.Save!=record.Save || account.Player!=record.Player) throw new InvalidOperationException("The original reward receiver changed.");
            string path=PathFor(record.Save,record.Player,record.Operation);
            using var lease=Lock(path);
            var stored=Load(path,record.Save,record.Player,record.Operation);
            if(stored.Observed)return;
            stored.After=account.Wallet;
            if(stored.Instance!=null)stored.AfterInstances=account.CountInstance(stored.Kind,stored.Instance);
            bool money=stored.Kind==RewardGrantKind.Money || stored.Kind==RewardGrantKind.ExitConversion;
            stored.Observed=money ? stored.After==stored.Expected : stored.AfterInstances==stored.BeforeInstances+1;
            Save(path,stored);
            if(!stored.Observed)throw new InvalidOperationException("Original native result differs from the prepared grant evidence.");
        }
        internal Result<RewardGrantReceipt> Read(IRewardAccount account,OperationId operation)
        {
            if(string.IsNullOrWhiteSpace(operation.Value))return Result<RewardGrantReceipt>.Failure(CoreErrorCode.InvalidInput,"Missing reward operation ID.");
            try
            {
                string save=account.Save,player=account.Player,path=PathFor(save,player,operation.Value);
                if(!File.Exists(path))return Result<RewardGrantReceipt>.Failure(CoreErrorCode.SourceUnavailable,"No grant for this save, player and operation.");
                var r=Load(path,save,player,operation.Value);
                int? instancesNow=r.Instance==null?(int?)null:account.CountInstance(r.Kind,r.Instance);
                bool proven=r.Instance!=null && r.BeforeInstances==0 && instancesNow==1;
                var status=r.Observed?RewardGrantStatus.Observed:proven?RewardGrantStatus.VerifiedAfterReopen:RewardGrantStatus.NeedsReconciliation;
                string reason=status==RewardGrantStatus.NeedsReconciliation ?
                    "The original write is uncertain. A missing instance or a fungible wallet balance cannot justify repeating the grant." : "";
                return Result<RewardGrantReceipt>.Success(new RewardGrantReceipt(operation,save,new OwnerRef(OwnerKind.Player,player),r.Provider,
                    r.CallerProvider,r.Module,r.Reward,r.Entry,r.Kind,status,r.NativeId,r.Instance,r.Affected,r.Before,r.After,account.Wallet,r.Expected,
                    r.Amounts,r.Instance==null?(int?)null:r.BeforeInstances,r.AfterInstances,instancesNow,reason));
            }
            catch(Exception e) when(e is IOException || e is UnauthorizedAccessException || e is JsonException || e is InvalidOperationException)
            {return Result<RewardGrantReceipt>.Failure(CoreErrorCode.NeedsReconciliation,e.GetBaseException().Message);}
        }
    }
}
