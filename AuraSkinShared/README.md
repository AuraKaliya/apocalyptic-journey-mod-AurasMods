# AuraSkinShared

`AuraSkinShared` is the shared character-skin installer and runtime used by AuraToolsExp and Terrias. SkinExp is an archived prototype.

## Runtime model

- Product consumers reference `AuraSharedRuntime-Dev/Aura.Shared.csproj` and
  package the same built `Aura.Shared.dll`.
- The first consumer creates the persistent `AuraSkin.Global` component; later consumers use its reflected protocol.
- A selected skin resolves its explicit assets, then the original appearance of its source career.
  The default restores the host image and layout. Gameplay career identities are never replaced.
- Products also ship `Aura.Skin.Native.dll` and `0Harmony.dll`, declared in the consumer manifest.
  The native adapter patches only presentation: per-instance animation location, view initialization,
  and cached sprite-array loading. View data is restored in a Harmony finalizer, including failures.
- Native career resource addresses are never redirected. Private appearance addresses map each
  animation state and its config to the same source. Missing package states use the source career;
  missing native states use that appearance's Idle. Shared caches serve the resolved resources.
- Explicit skin changes refresh the selected role immediately. Career-detail images mirror the host UI's native-size
  behavior after the selected sprite is assigned and keep aspect-ratio preservation enabled.
- Mod resources under `SharedResources/Skins` are installation sources only.
- The runtime enumerates active-session skin packages plus native appearances from explicitly registered character groups.
- Logical skin paths use `Skin/Role/<careerId>/Skin/<owner>/<skinId>/content`.
  Long identities are stored physically under `Skin/_Store/<prefix>/<hash>/content`
  and remain resolvable through the logical path;
  registered v2 `Skins/<careerId>/<skinId>` paths remain readable as aliases.

## Persistent data

- Installed skins: the readable logical hierarchy above, or the compact
  `ModsData/AuraShared/Skin/_Store/<prefix>/<hash>/content` hierarchy when the
  logical resource directory exceeds the portable path budget
- Owner package registry: `ModsData/AuraShared/_Registry/V4/Owners/<owner>/<packageId>.json`
- Active leases: `ModsData/AuraShared/_Runtime/Leases/<session>/<owner>/<packageId>.json`
- Selections: `ModsData/AuraShared/Config/Shared/Skin/selections.json`
- Staging: `ModsData/AuraShared/Cache/Packages`
- Replaced payload backups: `ModsData/AuraShared/Backups/Skin`
- Transaction journals: `ModsData/AuraShared/Transactions`

Publication source folders may use shorter names because the installer derives canonical scope and resource identities from the manifests.

## Installation, identity, and candidate selection

Consumers call `AuraSkinRuntime.RegisterPackage(modConfig, ownerModId)`. SkinShared validates skin manifests, translates
the package into v4 resource declarations, and delegates path policy, migration aliases, storage, hashing, leases, locking,
and recovery to AuraSharedCore. Registration identity is `(ownerModId, packageId)` and resource identity is the normalized
`Skin/Role/targetCareerId/Skin/ownerModId/skinId` tuple. `targetCareerId::skinId` is only the semantic grouping key.

Different owners may publish the same role and skin id. `SkinRegistry` keeps every
`ownerModId:targetCareerId:skinId` candidate, groups
semantic duplicates, and orders them by priority and qualified id. It never uses directory order as conflict policy.
Selections and multiplayer snapshots persist the qualified id; legacy bare ids are resolved deterministically and rewritten
on the next explicit selection. AuraToolsExp can enable or disable individual qualified candidates while leaving inactive
or temporarily missing MOD ids in JSON. With no tool override, all content-owned candidates remain enabled.

AuraTools skin settings schema 5 is the sole candidate-override authority. Its
one-way migration preserves the former effective scoped values (including
unloaded roles), then removes only the retired skin fields after the module
commit is durable. Cleanup progress survives interruption. Scoped overrides
are no longer an operational input once migration completes.

Selections remain in the shared selection store. `Snapshot` returns a copy;
`Update` commits a batch before publishing `Changed`, and failed writes do not
alter live selection state. Skin presets include persistent per-career choices;
older presets without choices preserve them. The tool uses a recoverable commit
intent for the module settings and shared choices, then publishes one batched
configuration notification. Remote and replay-scoped choices are not exported.

The existing skin RPC wire type now optionally carries sync protocol 1, client
epoch/revision, server-issued room/revision, and request/reply tokens. Enabling
sync or changing membership requests fresh peer state. Effective local appearance
changes publish even when the stored choice is unchanged. Disabling sync withdraws
the published appearance without deleting the local choice. Requests reuse the
known wire type and always include a valid ordinary selection, so older peers can
read the snapshot; they cannot satisfy snapshot recovery and are reported as such.
Delivery retries are bounded and old room or owner revisions are rejected.

Repeated registration of one package is idempotent. A second active package from the same owner cannot claim an existing
qualified resource identity. Equal content hashes may share physical package storage, but their owner registrations remain
independent.

Registration always refreshes the skin catalog after a package is successfully
activated, including a deduplicated package on a new process session. Failures
log expected and processed resource counts plus the structured Core failure,
path, and path length instead of reporting an unexplained rejection.

## Character groups and native appearances

AuraTools owns one explicit built-in table: Amelia (1, 17), Caroline (5, 11),
Coco (7, 10), and Emiya (6, 12, 18). Temporary transformations 4 and 13 remain
native and cannot be selected as additional skins. Returning from transformation
resolves the original career's saved choice. No group-wide selection is stored.

Other MODs may register groups on the Unity main thread after initializing the
shared skin runtime:

```csharp
SkinCharacterRegistry.Register("ExampleMod", new[]
{
    new SkinCharacterGroup
    {
        GroupId = "hero",
        Name = "角色名称",
        CareerIds = new List<string> { "ExampleMod_hero_a", "ExampleMod_hero_b" }
    }
});
```

Registration replaces that owner's declarations atomically and rejects overlapping
membership or excluded careers. It is idempotent and copies caller data.
`Unregister(owner)` removes applicability while retaining user choices.
Unregistered MOD characters stay independent; names and resource similarity have
no role in membership. This is a public registration API, not an automatic folder scan.

Existing v2 package identities and paths remain unchanged. A package's
`targetCareerId` is its stable source anchor; explicit group membership expands
its applicability. Native appearances use `native://<content-owner>/<career-id>`,
with ownership read from the effective game-data catalog, so they cannot collide
with package references. Original resources are referenced directly, not copied
into package storage. Cosmetic availability does not unlock gameplay careers.

Selections remain per career. Candidate enablement remains per qualified resource,
shared across its applicable forms. Native default is represented by an empty
selection, distinct from explicitly borrowing another form's native appearance.
Remote defaults and missing-resource snapshots are retained; they never inherit
the local player's selection. Instance animation and preview follow that same
resolver. CG consumes resolved portrait paths; replay v17 records actual source
state paths rather than private session addresses. Loaded frame arrays retain
their resource path, configuration and appearance provenance through a weak
binding, so pending selection changes or catalog reloads cannot relabel frames
already on screen. Replay descriptors distinguish appearances of the same role.

The reflected skin runtime protocol is now 8 (minimum 8) because the permanent
career-path writer has been removed. The v2 package/selection formats are still
supported and need no file migration. Standalone third-party consumers must ship
the native adapter dependencies alongside Aura.Shared, or reuse an initialized
compatible shared runtime.

## Validation

Shared behavior is covered by `tools/Test-AuraSkinShared.ps1`.
`tools/Test-AuraSkinUnity.ps1` runs the production resolver, cache, native adapter,
and image binding against matched native boundary fixtures in Unity 6000.0.46f1.
It checks rendered pixels, independent players, transformation return, map/lobby/
scene reuse, missing-state/config pairing, disable, and initialization failure.
These fixtures do not replace actual-game multiplayer and native-scene acceptance.
Product-owned
skin packages are validated by their owning MOD suites. Archived prototypes
under `TestMods` are isolated behind `tools/Test-TestMods.ps1` and are not part
of shared or product release gates.
