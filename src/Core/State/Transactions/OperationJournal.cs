using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.State.Files;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.State.Transactions
{
    internal sealed class JournalStep
    {
        public string Step = "";
        public string Target = "";
        public string Before = "";
        public string After = "";
        public byte[]? Contents;
        public bool Applied;
        public string ObjectId = "";
        public long? BeforeRevision;
        public long? AfterRevision;
        public string Provider = "";
        public string FileKind = "";
        public string Document = "";
        public OwnerKind OwnerKind;
        public string Owner = "";
    }

    internal sealed class OperationRecord
    {
        public int Format = 1;
        public string Id = "";
        public string? Parent;
        public bool HostChild;
        public string Provider = "";
        public string Module = "";
        public OwnerKind ActorKind;
        public string Actor = "";
        public string Fingerprint = "";
        public string Scope = "";
        public OwnerKind ScopeOwnerKind;
        public string ScopeOwner = "";
        public string Intent = "";
        public string Kind = "";
        public SortedDictionary<string, long> ExpectedRevisions = new SortedDictionary<string, long>(StringComparer.Ordinal);
        public OperationStatus Status = OperationStatus.Accepted;
        public string Reason = "";
        public List<JournalStep> Steps = new List<JournalStep>();

        internal Receipt ToReceipt() => new Receipt(new OperationId(Id), Parent == null ? (OperationId?)null : new OperationId(Parent),
            Status, Reason, Steps.Select(s => new StepReceipt(new StepId(s.Step), s.Target, s.Before, s.After, s.Applied,
                string.IsNullOrEmpty(s.ObjectId) ? s.Target : s.ObjectId, s.BeforeRevision, s.AfterRevision)));
        internal bool Pending => Status == OperationStatus.Accepted || Status == OperationStatus.NeedsReconciliation;
        internal bool Persisted;
    }

    internal sealed class OperationJournal
    {
        private readonly string root;
        private readonly string directory;
        private readonly Action<string> log;
        private readonly Action<OperationId, int>? afterWrite;

        internal OperationJournal(string root, Action<string> log, Action<OperationId, int>? afterWrite)
        {
            this.root = Path.GetFullPath(root);
            directory = AtomicFileStore.Resolve(root, "Operations");
            this.log = log;
            this.afterWrite = afterWrite;
        }

        internal static string ScopeKey(ScopeRef scope) => new JArray((int)scope.Kind, scope.InstanceId, scope.Generation,
            (int)scope.Owner.Kind, scope.Owner.Id).ToString(Formatting.None);

        internal static string Identify(OperationRequest request) => AtomicFileStore.Key(new JArray(
            ScopeKey(request.Scope), (int)request.Actor.Kind, request.Actor.Id, request.IntentId).ToString(Formatting.None));

        internal static string Fingerprint(string provider, string module, OperationRequest request)
        {
            var revisions = new JObject();
            foreach (var rev in request.ExpectedRevisions)
            {
                if (string.IsNullOrWhiteSpace(rev.Key) || rev.Value < 0) throw new InvalidDataException("Invalid expected revision.");
                revisions.Add(rev.Key, rev.Value);
            }
            return AtomicFileStore.Key(new JArray(provider, module, request.Kind, new JValue(request.Parent?.Value),
                Canonical(Parse(request.PayloadJson)), revisions).ToString(Formatting.None));
        }

        internal static JToken Parse(string json)
        {
            using var source = new StringReader(json);
            using var reader = new JsonTextReader(source) { DateParseHandling = DateParseHandling.None };
            var token = JToken.ReadFrom(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (reader.Read()) throw new InvalidDataException("Unexpected data after the JSON document.");
            return token;
        }

        internal static JToken Canonical(JToken token)
        {
            if (token is JObject obj)
                return new JObject(obj.Properties().OrderBy(p => p.Name, StringComparer.Ordinal)
                    .Select(p => new JProperty(p.Name, Canonical(p.Value))));
            if (token is JArray array) return new JArray(array.Select(Canonical));
            return token;
        }

        private static bool IsDigest(string? value) => value != null && value.Length == 64 && value.All(Uri.IsHexDigit);
        private static bool IsFileTarget(string? value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            var parts = value.Split('/');
            return parts.Length == 4 && parts[0] == "Profiles" && parts[1].Length == 12 && parts[1].All(Uri.IsHexDigit) && parts[2] == "Files" &&
                parts[3].EndsWith(".json", StringComparison.Ordinal) && IsDigest(parts[3].Substring(0, parts[3].Length - 5));
        }

        internal FileStream Acquire()
        {
            Directory.CreateDirectory(directory);
            return new FileStream(AtomicFileStore.Resolve(root, "Operations/writer.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        internal OperationRecord? Read(string id)
        {
            if (!IsDigest(id)) return null;
            string path = AtomicFileStore.Resolve(root, "Operations/" + id + ".json");
            if (!File.Exists(path)) return null;
            try { return ReadRecord(id, File.ReadAllBytes(path)); }
            catch (Exception ex) when (ex is JsonException || ex is InvalidCastException || ex is FormatException ||
                ex is OverflowException || ex is ArgumentException)
            { throw new InvalidDataException("Invalid operation journal " + id + ": " + ex.Message, ex); }
        }

        private static OperationRecord ReadRecord(string id, byte[] bytes)
        {
            var obj = Parse(AtomicFileStore.ReadUtf8(bytes)) as JObject;
            if (obj == null || obj["Format"]?.Type != JTokenType.Integer || (int)obj["Format"]! != 1 ||
                obj["Status"]?.Type != JTokenType.Integer || obj["Steps"] is not JArray ||
                obj["ActorKind"]?.Type != JTokenType.Integer || obj["ScopeOwnerKind"]?.Type != JTokenType.Integer ||
                new[] { "Id", "Provider", "Module", "Actor", "Fingerprint", "Scope", "ScopeOwner", "Intent", "Kind" }
                    .Any(key => obj[key]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string?)obj[key])))
                throw new InvalidDataException("Invalid operation journal: " + id);
            var record = obj.ToObject<OperationRecord>() ?? throw new InvalidDataException("Empty operation: " + id);
            var scope = Parse(record.Scope) as JArray;
            if (record.Id != id || !IsDigest(record.Fingerprint) || !Enum.IsDefined(typeof(OperationStatus), record.Status)
                || !Enum.IsDefined(typeof(OwnerKind),record.ActorKind) || !Enum.IsDefined(typeof(OwnerKind),record.ScopeOwnerKind)
                || scope == null || scope.Count != 5 || scope[0].Type != JTokenType.Integer || !Enum.IsDefined(typeof(ScopeKind),(int)scope[0])
                || scope[1].Type != JTokenType.String || string.IsNullOrWhiteSpace((string?)scope[1]) || scope[2].Type != JTokenType.Integer
                || scope[3].Type != JTokenType.Integer || (int)scope[3] != (int)record.ScopeOwnerKind || (string?)scope[4] != record.ScopeOwner
                || id != AtomicFileStore.Key(new JArray(record.Scope,(int)record.ActorKind,record.Actor,record.Intent).ToString(Formatting.None))
                || (record.Parent != null && !IsDigest(record.Parent)) || record.Steps.Count == 0)
                throw new InvalidDataException("Invalid operation identity or state: " + id);
            var targets = new HashSet<string>(StringComparer.Ordinal);
            foreach (var step in record.Steps)
            {
                if (step == null || !IsFileTarget(step.Target) || !targets.Add(step.Target) || string.IsNullOrEmpty(step.Step)
                    || string.IsNullOrWhiteSpace(step.Provider) || string.IsNullOrWhiteSpace(step.FileKind) || string.IsNullOrWhiteSpace(step.Document)
                    || string.IsNullOrWhiteSpace(step.Owner) || !Enum.IsDefined(typeof(OwnerKind),step.OwnerKind)
                    || (step.Before != "" && !IsDigest(step.Before)) || !IsDigest(step.After)
                    || (record.Pending && (step.Contents == null || AtomicFileStore.Digest(step.Contents) != step.After)))
                    throw new InvalidDataException("Invalid operation participant: " + id);
                var file = new SystemFileId(step.FileKind, step.Document, new OwnerRef(step.OwnerKind, step.Owner));
                if (SystemFileStore.Relative(step.Provider, file) != step.Target || OperationTargets.File(new ProviderId(step.Provider), file) != step.ObjectId)
                    throw new InvalidDataException("Operation participant identity differs from its recorded path: " + id);
                if (!step.BeforeRevision.HasValue || step.BeforeRevision.Value < 0 || !step.AfterRevision.HasValue ||
                    step.BeforeRevision.Value==long.MaxValue || step.AfterRevision.Value != step.BeforeRevision.Value+1)
                    throw new InvalidDataException("Invalid participant revision: " + id);
                if (record.Pending)
                {
                    var body = Parse(AtomicFileStore.ReadUtf8(step.Contents!)) as JObject;
                    if (body == null || (string?)body["format"] != "Aura.SystemFile" || (int?)body["formatVersion"] != 1 ||
                        (string?)body["kind"] != step.FileKind || (string?)body["document"] != step.Document ||
                        (string?)body["provider"] != step.Provider || (string?)body["owner"] != step.Owner ||
                        (string?)body["ownerKind"] != step.OwnerKind.ToString() || (long?)body["revision"] != step.AfterRevision ||
                        body["payload"] is not JObject || body["schemaVersion"]?.Type != JTokenType.Integer || (int)body["schemaVersion"]! < 1)
                        throw new InvalidDataException("Staged content differs from its participant identity: " + id);
                }
            }
            record.Persisted = true;
            return record;
        }

        internal void Save(OperationRecord record)
        {
            string destination = AtomicFileStore.Resolve(root, "Operations/" + record.Id + ".json");
            string pending = AtomicFileStore.Resolve(root, "Operations/" + record.Id + ".pending");
            if (record.Pending && !File.Exists(pending))
            {
                var reservations = new JArray(record.Steps.Select(step => step.Target));
                var marker = new JObject { ["operation"] = record.Id, ["targets"] = reservations };
                AtomicFileStore.Write(pending, AtomicFileStore.Utf8(marker.ToString(Formatting.None)));
            }
            var data = JObject.FromObject(record);
            if (!record.Pending)
                foreach (var step in (JArray)data["Steps"]!) ((JObject)step).Remove("Contents");
            AtomicFileStore.Write(destination, AtomicFileStore.Utf8(data.ToString(Formatting.None)));
            record.Persisted = true;
            if (!record.Pending && File.Exists(pending)) File.Delete(pending);
        }

        internal bool HasReservations(IEnumerable<string> requested, string except)
        {
            var targets = new HashSet<string>(requested, StringComparer.Ordinal);
            foreach (string path in Paths())
            {
                string id = Path.GetFileNameWithoutExtension(path);
                if (id == except) continue;
                string marker;
                try { marker = AtomicFileStore.ReadUtf8(File.ReadAllBytes(AtomicFileStore.Resolve(root,"Operations/" + id + ".pending"))); }
                catch (FileNotFoundException) { continue; } // Another process finished between enumeration and read.
                if (marker != id) // First-format markers contained only their operation ID.
                {
                    if (Parse(marker) is not JObject header || (string?)header["operation"] != id || header["targets"] is not JArray paths ||
                        paths.Count == 0 || paths.Any(p => p.Type != JTokenType.String || !IsFileTarget((string?)p)))
                        throw new InvalidDataException("Invalid pending operation marker: " + id);
                    if (!paths.Any(p => targets.Contains((string)p!))) continue;
                    return true;
                }
                var record = Read(id);
                if (record != null && record.Pending && record.Steps.Any(s => targets.Contains(s.Target))) return true;
            }
            return false;
        }

        private IEnumerable<string> Paths() => Directory.Exists(directory) ? Directory.EnumerateFiles(directory, "*.pending") : Array.Empty<string>();

        internal void Recover(Func<OperationRecord, bool> authorized)
        {
            if (!Directory.Exists(directory)) return;
            try
            {
                using var writer = Acquire();
                foreach (string path in Paths().OrderBy(p => p, StringComparer.Ordinal))
                {
                    string id = Path.GetFileNameWithoutExtension(path);
                    try
                    {
                        var record = Read(id);
                        if (record != null && record.Pending)
                        {
                            if (authorized(record)) Apply(record,()=>authorized(record));
                        }
                        else File.Delete(AtomicFileStore.Resolve(root, "Operations/" + id + ".pending"));
                    }
                    catch (Exception ex) { Diag.For(log, "operation.recovery-failed")?.Write(("operation", id), ("reason", ex)); }
                }
            }
            catch (IOException ex) { Diag.For(log, "operation.recovery-deferred")?.Write(("reason", ex)); }
        }

        internal bool AllAtBase(OperationRecord record) => record.Steps.All(step =>
            string.Equals(AtomicFileStore.Fingerprint(AtomicFileStore.Resolve(root, step.Target)), step.Before, StringComparison.Ordinal));

        // Caller owns the durable writer lease. Compare every participant before attempting a repair.
        internal void Apply(OperationRecord record, Func<bool> authorized)
        {
            try
            {
                var remaining = new List<JournalStep>();
                foreach (var step in record.Steps)
                {
                    string actual = AtomicFileStore.Fingerprint(AtomicFileStore.Resolve(root, step.Target));
                    if (actual == step.After) { step.Applied = true; continue; }
                    if (!step.Applied && actual == step.Before) { remaining.Add(step); continue; }
                    throw new InvalidDataException("Participant has an unrecognized value: " + step.Target);
                }
                foreach (var step in remaining)
                {
                    if (!authorized()) throw new InvalidDataException("Write authority changed during reconciliation.");
                    string path = AtomicFileStore.Resolve(root, step.Target);
                    if (AtomicFileStore.Fingerprint(path) != step.Before)
                        throw new InvalidDataException("Participant changed before repair: " + step.Target);
                    AtomicFileStore.Write(path, step.Contents!);
                    int index = record.Steps.IndexOf(step);
                    Diag.For(log, "operation.participant-written")?.Write(
                        ("operation", record.Id), ("index", index), ("provider", record.Provider),
                        ("target", step.Target), ("sha256", step.After));
                    afterWrite?.Invoke(new OperationId(record.Id), index);
                    step.Applied = true;
                    Save(record);
                }
                record.Status = OperationStatus.Committed;
                record.Reason = "";
                Save(record);
                Diag.For(log, "operation.reconciled")?.Write(("operation", record.Id), ("provider", record.Provider), ("scope", record.Scope));
            }
            catch (Exception ex)
            {
                record.Status = OperationStatus.NeedsReconciliation;
                record.Reason = ex.Message;
                Save(record);
                Diag.For(log, "operation.pending")?.Write(("operation", record.Id), ("reason", ex.Message));
            }
        }
    }
}
