---
name: aura-combat-ai-dev
description: Develop Aura gameplay AI, exact simulation, model artifacts and training datasets. Distinguish the AuraToolsExp player-AI rebuild from retained shared actor decisions. Recorded battle viewing and video export belong to the battle-replay skill.
---

# Aura Combat AI Dev

旧实现参考。重构时先商定系统行为和[阶段验收条件](../aura-project-dev/references/validation.md)。

Start with the [AI contract index](../../../docs/AuraCombatAI/README.md).
It distinguishes current production behavior, training/shadow capabilities and
planned designs. A target architecture is not evidence that an online path is
active or a content package has been certified.

## Select the execution surface

| Surface | Owner |
| --- | --- |
| Retained actor observation, legal actions, search and value | AuraCombatAiShared; preserve independent consumers |
| AuraToolsExp player AI, state/rules and new execution | Current implementation status and ownership in documents 15–19 |
| Retained shared simulation | AuraCombatSimulationShared; not the new player rules environment |
| New external training and model deployment | Follow the new design and actual source; retired Foundation executables are not available |
| Shared content/rule semantics | AuraGameDataShared and declared AI content contracts |

Read [decision/execution](references/live-decision.md) or
[training and recovery](references/training-and-simulation.md) for the actual
surface. Avoid loading the playback skill for training Replay Warehouse data.

## Invariants

- Use the observation boundary of the owning capability. AuraToolsExp's new
  player design permits full runtime state; retained actor observation contracts
  are separate. Revalidate legality, session, target and interaction at commit.
- The live session owns online execution. UI/transaction failures return control
  according to that contract; they do not automatically prove model failure.
- Training, evolution and large-scale simulation run outside the game process.
  Online recording remains bounded and seals on the authoritative terminal event.
- Preserve deterministic seeds, frozen rule/content identity and real transition
  labels. Hypothetical candidates are not observed executed outcomes.
- Training losses, shadow quality and screening are not promotion evidence.
  Qualification requires the actual declared comparison and acceptance stages.
- Recovery and GC preserve all reachable retained generations, including valid
  backups. Uncertain integrity blocks destructive reclamation.
- Read current protocol/feature/schema values from their owning sources and
  document index. Do not bake today's dimensions or versions into this skill.
- Change writers, supported readers, fixtures, examples and docs together for a
  protocol cutover; follow the
  [complete-solution gate](../aura-complete-solution-gate/SKILL.md).
