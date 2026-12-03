# Game Reference Workflow

Use local decompilation to understand host control flow. Repository Managed
assemblies are the current compilation contract; installed game assemblies
determine the runtime being diagnosed.

## Host version

Use the Managed assemblies supplied for the product and a matching game version when researching native behavior. Record the assembly hash and the method or table used.

## Search by behavior

Run rg against the selected directory rather than a remembered version path.

| Boundary | Useful search terms |
| --- | --- |
| Script execution/locality | ScriptExecutor, ForEachObject, TrySendOnlineEvent, RoleStatusMap |
| Battle lifecycle | Fight_Start, Fight_PlayerTurn, StartRound, FightEnd, EventCenter |
| Card and intent presentation | CardUI, EnemyCard, PartnerCard, FightUI |
| Maps/events | MapSelectUI, NormalMapManager, NodeDice, TypeGenerate |
| Listener lifecycle | AddEventListener, RemoveEventListener, EventDispose |
| UI/input/transition | CanvasGroup, GraphicRaycaster, raycastTarget, GraphicRegistry |
| Multiplayer | NetworkBehaviour, Command, ClientRpc, NetworkWriter |
| Live2D | CubismModel, CubismMotion, CubismRenderer |

Read the complete relevant call chain and return-value semantics. Current
public signatures may match while behavior has changed. Avoid copying large
decompiled implementations or overriding repository architecture with native
placement patterns.

## Corrections

Record the checked assembly/snapshot, symbol, observed mismatch, consequence
and revalidation/removal condition with the incident evidence. Promote only
the durable invariant into a skill. Do not store current protocol versions or
host-specific findings in multiple skill bodies.

For focused upstream research, use
[external sources](external-best-practice-index.md). Historical repository and
snapshot anchors belong in the
[evolution registry](../../aura-skill-evolution/references/stale-anchor-registry.md).
