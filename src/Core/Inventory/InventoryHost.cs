using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Inventory;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Inventory
{
    internal enum InventoryAction { Move, DepositMoney, WithdrawMoney, Eat }

    internal sealed class InventoryReading
    {
        internal readonly string Save;
        internal readonly string Player;
        internal readonly InventoryItem[] Items;
        internal readonly InventoryBalances Balances;
        internal readonly int VaultWindow;
        internal readonly string Conditions;

        internal InventoryReading(string save, string player, IEnumerable<InventoryItem> items, InventoryBalances balances,
            int vaultWindow, string conditions)
        {
            Save = save; Player = player; Items = items.ToArray(); Balances = balances;
            VaultWindow = vaultWindow; Conditions = conditions;
        }

        internal string Fingerprint() => AtomicFileStore.Key(new JArray(Save, Player, VaultWindow, Conditions,
            JObject.FromObject(Balances), new JArray(Items.Select(i =>
                new JArray((int)i.Container, i.InstanceId, i.DefinitionId, i.PendingVaultDeposit)))).ToString(Formatting.None));

        internal InventoryItem[] Find(string instanceId) => Items.Where(item => item.InstanceId == instanceId).ToArray();
    }

    internal interface IInventoryHost
    {
        Result<InventoryReading> Read();
        Result<Unit> Apply(InventoryAction action, InventoryContainer? from, string item, Action<string> identityChanged);
    }
}
