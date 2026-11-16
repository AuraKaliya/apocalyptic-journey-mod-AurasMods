# AuraTools static rule compiler

Builds the production CIL frontend against repository Managed assemblies and links the declared P3 or P4 program scope. It reads native metadata; it never invokes a game script, starts a battle, runs a behavior test, publishes a DLL, or grants qualification.

```powershell
dotnet build tools/AuraToolsRuleCompiler/AuraToolsRuleCompiler.csproj -c Release --nologo
dotnet tools/AuraToolsRuleCompiler/bin/Release/net8.0/AuraToolsRuleCompiler.dll Managed output/auratools-ai-redesign/implementation-r23/action-03/battle-action/action-catalogue.aurarules output/auratools-ai-redesign/implementation-r28/p3-compile.json
```

The candidate's AllScripts identity must match Managed. The report includes explicit roots, conservative literal-reference edges, binding failures, linked program identities, effect/call link issues and the instant callback recipe. Its root contract includes complex-tag cards, Hard definitions, and acquisition/initialization of all blessings and relics. Dynamic ID construction and full runtime content reachability are separate qualification work; zero static failures is not a whole-game coverage claim.

Append `P4` to include Event, Build, EnchTag and Food bindings and their literal dependencies:

```powershell
dotnet tools/AuraToolsRuleCompiler/bin/Release/net8.0/AuraToolsRuleCompiler.dll Managed output/auratools-ai-redesign/implementation-r23/action-03/battle-action/action-catalogue.aurarules output/auratools-ai-redesign/implementation-r29/p4-compile.json P4
```

Linking also checks delegate targets, framework symbols, declared external-operation entries and undefined registers. Neither profile is a dynamic whole-adventure closure certificate.

Append `P5` instead to compile **every inventoried binding**, including entries outside the P3/P4 selected roots. The report distinguishes unresolved bindings from link issues. Its exit code reports whether the audit ran; inspect `uncompiled` and `linkIssues` before claiming compilation coverage. This conservative directory sweep does not freeze the required C/A roots or qualify dynamic dependencies, Lua environments or native scenarios.

The compiler now verifies the archive's actual effective delegate against the inspected native assembly, type, method, token, IL hash, target and invocation count before lowering it or selecting a frozen recipe. A similarly named static method cannot substitute for a different runtime binding. Reports include the complete definition inventory, binding source identities, native hashes, archive hash, acquisition candidates and declared external operations for scope joining. Program phase names come from the binding identity rather than the C#-sanitized identifier (which may add a prefix to numeric IDs).
