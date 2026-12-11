using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace Aura.Core.Registration
{
    internal static class RegistrationData
    {
        // The wire shape is the canonical set of public properties. SDK types that
        // grew With... options or overloads explicitly declare how to restore all
        // those properties. Unmarked types keep the normal Json.NET contract.
        private sealed class SnapshotResolver : DefaultContractResolver
        {
            protected override JsonObjectContract CreateObjectContract(Type objectType)
            {
                var contract = base.CreateObjectContract(objectType);
                if (objectType.Assembly != typeof(RegistrationConstructorAttribute).Assembly) return contract;
                var ctor = objectType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .SingleOrDefault(c => c.IsDefined(typeof(RegistrationConstructorAttribute), false));
                if (ctor == null) return contract;

                var parameters = ctor.GetParameters();
                var properties = CreateConstructorParameters(ctor, contract.Properties);
                contract.CreatorParameters.Clear();
                for (var i = 0; i < parameters.Length; i++)
                {
                    var property = properties[i];
                    var field = parameters[i].GetCustomAttribute<RegistrationFieldAttribute>();
                    var name = field?.Name ?? parameters[i].Name!;
                    var member = contract.Properties.GetClosestMatchProperty(name)
                        ?? throw new JsonSerializationException($"Unknown registration field {objectType.FullName}.{name}.");
                    property.PropertyName = member.PropertyName;
                    contract.CreatorParameters.AddProperty(property);
                }
                contract.OverrideCreator = args => ctor.Invoke(args);
                return contract;
            }
        }

        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            ContractResolver = new SnapshotResolver(),
            TypeNameHandling = TypeNameHandling.None,
            DateParseHandling = DateParseHandling.None,
            ReferenceLoopHandling = ReferenceLoopHandling.Error,
            MaxDepth = 64
        };

        internal static bool IsName(string? value) => !string.IsNullOrWhiteSpace(value) && value == value.Trim() &&
            value.IndexOfAny(new[] { '/', '\\' }) < 0 && !value.Any(char.IsControl);

        internal static string StepKey(ProviderId provider, string localId) =>
            Uri.EscapeDataString(provider.Value) + "/" + Uri.EscapeDataString(localId);

        internal static string Key(ProviderId provider, RegistrationKind kind, string localId, ScopeRef scope) =>
            StepKey(provider, localId) + "@" + kind + "/" +
            new JArray((int)scope.Kind, scope.InstanceId, scope.Generation, (int)scope.Owner.Kind, scope.Owner.Id).ToString(Formatting.None);

        internal static string Freeze(object? value)
        {
            var json = value == null ? JValue.CreateNull() : JToken.FromObject(value, JsonSerializer.Create(Settings));
            return Canonical(json).ToString(Formatting.None);
        }

        internal static object? Thaw(string json, Type type) => JsonConvert.DeserializeObject(json, type, Settings);

        private static JToken Canonical(JToken token)
        {
            if (token is JObject map)
                return new JObject(map.Properties().OrderBy(p => p.Name, StringComparer.Ordinal)
                    .Select(p => new JProperty(p.Name, Canonical(p.Value))));
            if (token is JArray items) return new JArray(items.Select(Canonical));
            return token;
        }
    }

    internal sealed class RegistrationEntry
    {
        internal SessionAccess Owner { get; }
        internal RegistrationHandle Handle { get; }
        internal RegistrationSpec Spec { get; }
        internal RegistrationPoint? Point { get; }
        internal Type PayloadType { get; }
        internal Delegate? Callback { get; }
        internal Func<object?, OperationId, StepId, IStagingContext, Result<Unit>>? StepHandler { get; }
        internal string? Content { get; }
        internal int Priority { get; }
        internal RulePolicy? RulePolicy { get; }
        internal OrderNode Order { get; }

        internal RegistrationEntry(SessionAccess owner, RegistrationDefinition definition, RegistrationHandle handle)
        {
            Owner = owner;
            Handle = handle;
            Spec = definition.Spec;
            Point = definition.Point;
            PayloadType = definition.PayloadType;
            Callback = definition.Callback;
            StepHandler = definition.StepHandler;
            Priority = definition.Priority;RulePolicy=definition.Policy;
            if(handle.Kind==RegistrationKind.AppendStep)Content=definition.Content as string;
            if (handle.Kind == RegistrationKind.List || handle.Kind == RegistrationKind.Exclusive)
            {
                // A provider's serializer may itself run code. Capture data under the same
                // restrictions as a read-only callback so registration remains atomic.
                using var restricted = ExecutionGuard.Restrict(owner);
                Content = RegistrationData.Freeze(definition.Content);
            }
            string Resolve(RegistrationRef reference) =>
                RegistrationData.Key(reference.Provider, handle.Kind, reference.LocalId, reference.Scope ?? handle.Scope);
            Order = new OrderNode(RegistrationData.Key(owner.Provider, handle.Kind, handle.LocalId, handle.Scope),
                Spec.After.Select(Resolve), Spec.Before.Select(Resolve));
        }

        internal bool Equivalent(RegistrationEntry other) =>
            Point?.Id == other.Point?.Id && Point?.GetType() == other.Point?.GetType() &&
            PayloadType == other.PayloadType && Spec.HandlerId == other.Spec.HandlerId &&
            Spec.SemanticVersion == other.Spec.SemanticVersion && Spec.Sources.SequenceEqual(other.Spec.Sources) &&
            Order.After.SequenceEqual(other.Order.After) && Order.Before.SequenceEqual(other.Order.Before) &&
            Priority == other.Priority && Content == other.Content;

        internal bool SameExecutableContract(RegistrationEntry other) =>
            Spec.HandlerId == other.Spec.HandlerId && Spec.SemanticVersion == other.Spec.SemanticVersion &&
            PayloadType == other.PayloadType && Point?.GetType() == other.Point?.GetType() &&
            (Handle.Kind!=RegistrationKind.AppendStep || Content==other.Content);

        // Share the canonical content and handle while invoking only callbacks published
        // by this particular module. A closed module's captured services are never reused.
        internal RegistrationEntry(RegistrationEntry declaration, SessionAccess owner, RegistrationEntry? implementation, RegistrationHandle handle)
        {
            Owner = owner;
            Handle = handle;
            Spec = declaration.Spec;
            Point = declaration.Point;
            PayloadType = declaration.PayloadType;
            Callback = implementation?.Callback;
            StepHandler = implementation?.StepHandler;
            Priority = declaration.Priority;RulePolicy=declaration.RulePolicy;
            Content = declaration.Content;
            Order = declaration.Order;
        }

        internal Result<Unit> Check(ScopeRef target)
        {
            var registration = Owner.CheckRead(Handle.Scope);
            return registration.IsSuccess ? Owner.CheckRead(target) : registration;
        }
    }

    internal sealed class RegistrationGroup
    {
        private readonly Dictionary<SessionAccess, RegistrationEntry?> holders = new Dictionary<SessionAccess, RegistrationEntry?>();
        internal RegistrationEntry Declaration { get; private set; }
        internal int Count => holders.Count;
        internal RegistrationGroup(RegistrationEntry first)
        {
            Declaration = first;
            holders.Add(first.Owner, first);
        }

        internal bool Holds(SessionAccess session) => holders.ContainsKey(session);
        internal RegistrationEntry? Implementation(SessionAccess session) => holders.TryGetValue(session, out var item) ? item : null;
        internal void Join(RegistrationEntry entry)
        {
            var joined = new RegistrationEntry(Declaration, entry.Owner, entry, Declaration.Handle);
            holders[entry.Owner] = joined;
            if (!holders.TryGetValue(Declaration.Owner, out var current) || current == null) Declaration = joined;
        }

        internal void Leave(SessionAccess session)
        {
            holders.Remove(session);
            if (holders.Count == 0 || !ReferenceEquals(Declaration.Owner, session)) return;
            Declaration = Snapshot().FirstOrDefault() ??
                new RegistrationEntry(Declaration, holders.Keys.First(), null, Declaration.Handle);
        }

        internal void Update(RegistrationEntry next)
        {
            // Every holder continues to own the declaration. A different executable
            // contract needs an implementation of that new version from each fallback holder.
            foreach (var session in holders.Keys.ToArray())
            {
                var previous = holders[session];
                holders[session] = previous != null && (next.Callback == null || next.SameExecutableContract(previous))
                    ? new RegistrationEntry(next, session, previous, next.Handle) : null;
            }
            holders[next.Owner] = next;
            Declaration = next;
        }

        internal RegistrationEntry[] Snapshot() => holders.Values.OfType<RegistrationEntry>()
            .OrderBy(binding => binding.Owner.Module.Value, StringComparer.Ordinal).ToArray();
    }

    internal sealed class FrozenRegistration
    {
        internal RegistrationEntry Declaration { get; }
        private readonly RegistrationEntry[] bindings;
        internal FrozenRegistration(RegistrationEntry declaration, RegistrationEntry[] bindings)
        { Declaration = declaration; this.bindings = bindings; }

        internal Result<RegistrationEntry> Select(ScopeRef scope)
        {
            CoreError? unavailable = null;
            foreach (var binding in bindings)
            {
                var health = binding.Check(scope);
                if (health.IsSuccess) return Result<RegistrationEntry>.Success(binding);
                unavailable = health.Error;
            }
            return Result<RegistrationEntry>.Failure(unavailable ?? new CoreError(CoreErrorCode.SourceUnavailable,
                "No holder supplies this version of " + Declaration.Order.Id));
        }
    }
}
