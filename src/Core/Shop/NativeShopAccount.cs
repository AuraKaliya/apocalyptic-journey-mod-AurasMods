using System;
using System.Linq;
using Data.Save;
using Mirror;

namespace Aura.Core.Shop
{
    internal sealed class NativeShopAccount : IShopAccount
    {
        private readonly RoleTable role;
        private readonly SaveInfo save;
        public string Player { get; }
        public string Adventure { get; }
        private NativeShopAccount(RoleTable role, SaveInfo save, string player)
        {
            this.role = role; this.save = save; Player = player;
            Adventure = save.Name.Length + "/" + save.Name + "/" + save.CreatedTime;
        }
        internal static NativeShopAccount? Current()
        {
            var role = RoleTable.Instance;
            var save = GameSaveManager.GetNowSave();
            var player = GameRuntimeData.Instance?.PlayerId;
            if (role == null || save == null || string.IsNullOrWhiteSpace(player) || role.Id != player ||
                string.IsNullOrEmpty(save.Name) || string.IsNullOrEmpty(save.CreatedTime)) return null;
            return new NativeShopAccount(role, save, player!);
        }
        public bool CanCheckpoint => ReferenceEquals(role, RoleTable.Instance) && ReferenceEquals(save, GameSaveManager.GetNowSave()) &&
            role.Id == Player && GameRuntimeData.Instance?.PlayerId == Player && (!NetworkClient.active || NetworkServer.active);
        public int Money => role.Money;
        public int Purchases => role.BuyBlessCount;
        private static string Key(string operation) => "Aura.Core.Shop/" + operation;
        public string? PaymentMarker(string operation) => role.SpecialVarMap.TryGetValue(Key(operation), out string marker) ? marker : null;
        public void SetPaymentMarker(string operation, string stage) => role.SpecialVarMap[Key(operation)] = stage;
        public void Charge(int amount) => role.Money = (int)role.Money - amount;
        public void CountPurchase() => role.BuyBlessCount++;
        public bool Owns(ShopAsset asset) => role.blessingConfigs.Any(b => b.InstanceID == asset.Instance && b.data["Id"] == asset.Definition);
        public void Grant(ShopAsset asset)
        {
            if (role.blessingConfigs.Any(b => b.InstanceID == asset.Instance))
                throw new InvalidOperationException("Another blessing already uses the selected instance identity.");
            var blessing = new DataConfig(asset.Definition, DataType.Bless);
            foreach (var pair in asset.Variables) blessing.Vars[pair.Key] = pair.Value;
            if (blessing.InstanceID != asset.Instance) throw new InvalidOperationException("The frozen blessing instance cannot be reconstructed.");
            GameSaveAnalyser.Instance.TryPushNative(blessing, OperObj.Blessings, OperType.Select);
            role.blessingConfigs.Add(blessing);
        }
        public void Checkpoint()
        {
            if (!CanCheckpoint) throw new InvalidOperationException("The original payer and writable game save are unavailable.");
            GameSaveManager.UpdateRoles(role);
            save.Save();
        }
    }
}
