using System;
using System.Collections.Generic;
using System.Globalization;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.State;

namespace RuntimeReference
{
    // Compiled into the two independent fixture modules. Only BCL values cross the
    // observation boundary to the external Player driver. Gameplay goes through the SDK.
    internal static class StudyEvidence
    {
        internal const string EvidenceKey = "Aura.Runtime.Reference.Evidence.v1";
        internal static readonly ProviderId Ledger = new ProviderId("StudyLedger");
        internal static readonly ListPoint<string> Names = new ListPoint<string>(Ledger, "BattleNames");
        internal static readonly NumericPoint Increment = new NumericPoint(Ledger, "BattleIncrement");
        internal static readonly ExclusivePoint<string> Marker = new ExclusivePoint<string>(Ledger, "BattleMarker");
        internal static string Invariant(long value) => value.ToString(CultureInfo.InvariantCulture);

        internal static T Need<T>(Result<T> result) => result.IsSuccess ? result.Value :
            throw new InvalidOperationException(result.Error.Code + " " + result.Error.Message);

        internal static void Write(string provider, string name, string details)
        {
            string line = "[Aura.Runtime.Reference] event=" + name + " provider=" + provider + " " + details;
            var domain = AppDomain.CurrentDomain;
            lock (domain)
            {
                var old = domain.GetData(EvidenceKey) as string[] ?? Array.Empty<string>();
                var next = new string[old.Length + 1];
                Array.Copy(old, next, old.Length);
                next[old.Length] = line;
                domain.SetData(EvidenceKey, next);
            }
            Console.WriteLine(line);
        }

        internal static TableTarget<long> Target(string table, ScopeRef scope) =>
            new TableTarget<long>(new TableKey<long>(Ledger, table), scope, OwnerRef.System);

        internal static TableQuery<long> Query(string table, ScopeRef scope) => new TableQuery<long>(Target(table, scope));

        internal static TableSchema<long> Schema(string id, ScopeKind lifetime) => new TableSchema<long>(id, 1, lifetime,
            OwnerKind.System, TableAuthority.Host, new[] { new TableField("Count", FieldKind.Integer) },
            fields => Convert.ToInt64(fields["Count"], CultureInfo.InvariantCulture));

        internal static long Count(TableSnapshot<long> snapshot) => snapshot.Rows.TryGetValue("counter", out var value) ? value : 0L;
        internal static TablePatch<long> Change(TableSnapshot<long> snapshot, long value) => new TablePatch<long>(
            new RowMutation("counter", snapshot.Rows.ContainsKey("counter") ? RowChange.Update : RowChange.Insert,
                new Dictionary<string, object?> { ["Count"] = value }));
        internal static string Context<T>(StepContext<T> step) =>
            "scope=" + step.Staging.Scope.InstanceId + " parent=" + step.Parent + " child=" + step.Staging.Operation + " step=" + step.Step;
    }
}
