# Rule discovery and qualification

Discovery (`ScopeAudit`) conservatively inventories possible dependencies. It does not certify them. Qualification consumes a separate, versioned ledger with explicit roots and hashed evidence:

```powershell
dotnet run --project tools/AuraToolsRuleAudit/AuraToolsRuleAudit.csproj -c Release -- --qualify <ledger.json> <workspace-root> <new-report.json>
```

A ledger has `schemaVersion: 1`, `kind: aura-qualification-ledger`, a profile and scope revision, and these sections:

- `identities`: workspace-relative source, assembly or asset paths with SHA-256 hashes. Missing or changed identities invalidate downstream evidence.
- `capabilities`: unique IDs, dependencies, dispositions (`required`, `presentation-only`, `other-profile`, `unknown`) and evidence. Each evidence item specifies a path, SHA-256, JSONPath `select` and an `expected` value. An exclusion also requires an explicit rationale; no evidence never passes.
- `roots`: named capability sets and `membershipComplete`. Passing examples cannot close an unknown membership set. Missing dependencies block a root; fully evidenced recursive dependencies are allowed.
- `profileRoots`: roots needed for this declared profile. `profileQualified` is computed from them.
- `modelGateRoots`: additional, explicit full-stage roots. Omitting this list cannot grant `modelDecisionReady`, even when a component profile passes.

Evaluation leaves raw evidence immutable and records passed, failed, pending or stale capabilities. A successful evaluator process means the report was generated; read its qualification fields. Do not replace unresolved scope with an empty list to obtain a pass. Source publication, native oracle collection and independent comparisons must identify the same relevant inputs.

`tools/Test-AuraToolsRuleAudit.ps1` covers discovery, isolation and ledger behavior, including stale source/evidence, missing dependencies, incomplete roots, exclusion evidence and separate model gating.
