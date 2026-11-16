# Captured world diagnostic

Reproduces a real captured input using the current pure core. It admits the captured queues, plays one specified card and optionally advances recorded engine phases. No native after-state is an input. Passing is diagnostic evidence only; native comparisons and required-root closure remain separate gates.

The current native acceptance path records a hashed `world-transitions.json` manifest for 12 player-action, intent, state-command and lifecycle transitions. After the game exits, the same core independently predicts each transition and only then reads its native outcome:

```powershell
tools/Test-AuraToolsWorldBatch.ps1 -EvidenceDirectory <native-case-directory> -OutputDirectory <new-output-directory>
```

The wrapper verifies the native package transaction and frozen core source inputs before building the external interpreter. `Test-AuraGame.ps1 -Scenario battle-action` runs both native collection and this independent phase; a collection-only success cannot pass the combined scenario. For diagnosis against retained inputs, the executable also accepts `--batch <native-case-directory> <new-output-directory>`; its report remains unqualified until the surrounding identity/isolation gates pass.

```powershell
dotnet run --project tools/AuraToolsWorldProbe/AuraToolsWorldProbe.csproj -c Release -- <before.aurabattle.json> <action-catalogue.aurarules> <native-report.json> card_2 <new-output-directory> [frame-inputs-card_2.json]
```

The native report supplies only frozen damage-asset properties. The probe checks capture/semantic/blob hashes; world admission checks the captured and frozen rule identities. Re-export after framework fingerprints change. Output includes admitted/predicted snapshots, checkpoint counts and the exact failing operation if present. Frame inputs contain only phase names and engine clock bits, recorded before each installed UniTask Yield queue. Absolute clock samples avoid accumulating float rounding errors from `deltaTime`. Synthetic clocks without absolute values retain deliberate delta integration.

To inspect entities and their incoming references without running rules:

```powershell
dotnet run --project tools/AuraToolsWorldProbe/AuraToolsWorldProbe.csproj -c Release -- --inspect <capture.json-or-snapshot.aubs> <entity-id> [more-ids]
```

`NativeFrameTrace` in the native battle probe records engine input through a temporary observation prefix and removes it when the trace closes. It does not change the game clock, task queues or gameplay state. An overflow is a failed capture, never a truncated successful trace. The batch checks mechanical fields, RNG, async ownership/timing and separate rendering geometry. It does not qualify the complete P5 combat/adventure profile.
