using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;

namespace Aura.Core.Registration
{
    internal sealed class OrderNode
    {
        internal string Id { get; }
        internal string[] After { get; }
        internal string[] Before { get; }
        internal OrderNode(string id, IEnumerable<string> after, IEnumerable<string>? before = null)
        {
            Id = id;
            After = Normalize(after);
            Before = Normalize(before ?? Array.Empty<string>());
        }

        private static string[] Normalize(IEnumerable<string> keys) =>
            keys.Distinct(StringComparer.Ordinal).OrderBy(key => key, StringComparer.Ordinal).ToArray();
    }

    internal static class RegistrationOrder
    {
        // Permit forward declarations while providers are registering. Invocation always
        // requires every named prerequisite and validates the whole graph before calling anyone.
        internal static Result<string[]> Sort(IEnumerable<OrderNode> nodes, bool requireReferences, Func<string,int>? priority=null)
        {
            var graph = nodes.ToDictionary(n => n.Id, n => n, StringComparer.Ordinal);
            var dependencies = graph.Keys.ToDictionary(k => k, _ => new SortedSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
            foreach (var node in graph.Values.OrderBy(n => n.Id, StringComparer.Ordinal))
            {
                foreach (string key in node.After.Concat(node.Before))
                    if (requireReferences && !graph.ContainsKey(key))
                        return Result<string[]>.Failure(new CoreError(CoreErrorCode.SourceUnavailable,
                            "Missing ordering reference: " + node.Id + " -> " + key, "dependencies", null, new[] { node.Id, key }));
                foreach (string key in node.After)
                    if (graph.ContainsKey(key)) dependencies[node.Id].Add(key);
                foreach (string key in node.Before)
                    if (graph.ContainsKey(key)) dependencies[key].Add(node.Id);
            }

            var remaining = dependencies.ToDictionary(pair => pair.Key, pair => pair.Value.Count, StringComparer.Ordinal);
            var dependents = graph.Keys.ToDictionary(k => k, _ => new List<string>(), StringComparer.Ordinal);
            foreach (var pair in dependencies)
                foreach (string dep in pair.Value) dependents[dep].Add(pair.Key);
            IComparer<string> comparer=priority==null?StringComparer.Ordinal:Comparer<string>.Create((a,b)=>
            {
                int byPriority=priority(b).CompareTo(priority(a));
                return byPriority!=0?byPriority:StringComparer.Ordinal.Compare(a,b);
            });
            var ready = new SortedSet<string>(remaining.Where(p => p.Value == 0).Select(p => p.Key), comparer);
            var sorted = new List<string>(graph.Count);
            while (ready.Count != 0)
            {
                string next = ready.Min!;
                ready.Remove(next);
                sorted.Add(next);
                foreach (string dependent in dependents[next])
                    if (--remaining[dependent] == 0) ready.Add(dependent);
            }
            if (sorted.Count == graph.Count) return Result<string[]>.Success(sorted.ToArray());

            // Every remaining node depends on a remaining node. Following those edges
            // iteratively returns a real closed cycle, without recursive stack growth.
            string cursor = remaining.Where(p => p.Value != 0).Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).First();
            var path = new List<string>();
            var visited = new Dictionary<string, int>(StringComparer.Ordinal);
            while (!visited.ContainsKey(cursor))
            {
                visited.Add(cursor, path.Count);
                path.Add(cursor);
                cursor = dependencies[cursor].First(k => remaining[k] != 0);
            }
            var cycle = path.Skip(visited[cursor]).Concat(new[] { cursor }).ToArray();
            return Result<string[]>.Failure(new CoreError(CoreErrorCode.Conflict,
                "Dependency cycle: " + string.Join(" -> ", cycle), "dependencies", null, cycle));
        }
    }
}
