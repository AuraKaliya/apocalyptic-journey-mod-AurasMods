using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Inventory;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Inventory
{
    internal sealed class InventoryEntry
    {
        public string Item = "";
        public string? DestinationId;
        public InventoryContainer? From;
        // A flushed Before marks the narrow interval in which native side effects may have occurred.
        public InventoryBalances? Before;
        public InventoryChange? Result;
    }

    internal sealed class InventoryRecord
    {
        public int Format = 1;
        public string Operation = "", Request = "", Save = "", Player = "", Provider = "", Module = "";
        public InventoryAction Action;
        public List<InventoryEntry> Entries = new List<InventoryEntry>();
    }

    internal sealed class InventoryJournal
    {
        private readonly string root;
        internal InventoryJournal(string dataRoot) => root = dataRoot;

        internal static string Key(params string[] parts) => AtomicFileStore.Key(new JArray(parts).ToString(Formatting.None));
        private string PathFor(string key, string extension) => AtomicFileStore.Resolve(root, "Inventory/Operations/" + key + extension);

        internal IDisposable Lock(string save, string player)
        {
            string path = PathFor(Key(save, player), ".lock");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        internal InventoryRecord? Read(string operation)
        {
            string path = PathFor(operation, ".json");
            if (!File.Exists(path)) return null;
            var record = JsonConvert.DeserializeObject<InventoryRecord>(File.ReadAllText(path));
            if (record == null || record.Format != 1 || record.Operation != operation || record.Entries == null ||
                record.Entries.Count == 0 || record.Entries.Any(x => x == null))
                throw new InvalidDataException("The saved inventory receipt cannot be decoded.");
            return record;
        }

        internal void Save(InventoryRecord record) =>
            AtomicFileStore.Write(PathFor(record.Operation, ".json"), AtomicFileStore.Utf8(JsonConvert.SerializeObject(record)));
    }
}
