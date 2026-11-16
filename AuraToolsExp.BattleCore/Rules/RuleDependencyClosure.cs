using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public enum RuleSupport : byte { Unknown, Implemented, NativeVerified, VerifiedPresentation }

/// <summary>Support/evidence comes from the trusted adapter registry, never a package's self-declared eligibility.</summary>
public sealed class RuleDependencyNode
{
    public RuleDependencyNode(string id, RuleSupport support, string definitionHash, string? verifiedDefinitionHash,
        IEnumerable<string> dependencies, string? evidenceHash = null)
    {
        Id = Require.Text(id, nameof(id)); Support = Require.Defined(support);
        DefinitionHash = Require.Hash(definitionHash, nameof(definitionHash));
        VerifiedDefinitionHash = verifiedDefinitionHash == null ? null : Require.Hash(verifiedDefinitionHash, nameof(verifiedDefinitionHash));
        Dependencies = Require.Freeze(dependencies.Select(x => Require.Text(x, nameof(dependencies))).Distinct(StringComparer.Ordinal));
        EvidenceHash = evidenceHash == null ? null : Require.Hash(evidenceHash, nameof(evidenceHash));
    }
    public string Id { get; }
    public RuleSupport Support { get; }
    public string DefinitionHash { get; }
    public string? VerifiedDefinitionHash { get; }
    public string? EvidenceHash { get; }
    public IReadOnlyList<string> Dependencies { get; }
}

public sealed class RuleExclusion
{
    internal RuleExclusion(string root, string reason, IEnumerable<string> chain) { Root = root; Reason = reason; Chain = Require.Freeze(chain); }
    public string Root { get; }
    public string Reason { get; }
    public IReadOnlyList<string> Chain { get; }
}

public sealed class RuleClosureResult
{
    internal RuleClosureResult(IEnumerable<string> accepted, IEnumerable<string> reachable, IEnumerable<RuleExclusion> excluded)
    { AcceptedRoots = Require.Freeze(accepted); Reachable = Require.Freeze(reachable); Exclusions = Require.Freeze(excluded); }
    public IReadOnlyList<string> AcceptedRoots { get; }
    public IReadOnlyList<string> Reachable { get; }
    public IReadOnlyList<RuleExclusion> Exclusions { get; }
    public bool Complete => Exclusions.Count == 0 && AcceptedRoots.Count > 0;
}

public static class RuleDependencyClosure
{
    public static RuleClosureResult Evaluate(IEnumerable<RuleDependencyNode> inventory, IEnumerable<string> scenarioRoots)
    {
        var nodes = inventory.ToDictionary(x => x.Id, StringComparer.Ordinal);
        var roots = scenarioRoots.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var accepted = new List<string>(); var reachable = new SortedSet<string>(StringComparer.Ordinal); var excluded = new List<RuleExclusion>();
        foreach (var root in roots)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string[]>(); queue.Enqueue(new[] { root }); var valid = true;
            while (queue.Count > 0)
            {
                var chain = queue.Dequeue(); var id = chain[chain.Length - 1];
                if (!seen.Add(id)) continue;
                reachable.Add(id);
                if (!nodes.TryGetValue(id, out var node)) { excluded.Add(new RuleExclusion(root, "missing-dependency", chain)); valid = false; continue; }
                var reason = node.Support != RuleSupport.NativeVerified && node.Support != RuleSupport.VerifiedPresentation ? "unverified-rule" :
                    node.EvidenceHash == null ? "missing-native-evidence" : node.VerifiedDefinitionHash != node.DefinitionHash ? "effective-definition-changed" : null;
                if (reason != null) { excluded.Add(new RuleExclusion(root, reason, chain)); valid = false; }
                foreach (var dependency in node.Dependencies.OrderBy(x => x, StringComparer.Ordinal)) queue.Enqueue(chain.Concat(new[] { dependency }).ToArray());
            }
            if (valid) accepted.Add(root);
        }
        return new RuleClosureResult(accepted, reachable, excluded);
    }
}
