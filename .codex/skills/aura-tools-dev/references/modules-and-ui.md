# Modules and UI

## Current source and contracts

- [Tool feature source](../../../../src/AuraToolsExp/Runtime/Features)
- [Module/settings architecture](../../../../docs/AuraToolsExp/toolbox-settings-and-module-architecture-design.md)
- [Presets, health, lobby and archives](../../../../docs/AuraToolsExp/foundation-modules.md)
- Unity preview workflow
- [Version compatibility](../../../../docs/AuraToolsExp/version-compatibility-contract.md)
- [Unified CG](../../../../docs/AuraToolsExp/unified-cg-system-contract.md)

Search the active module identity across production definitions, codecs, icons,
page factories and preview inventory. A new category/page is incomplete if the
real toolbox cannot select it or the preview substitutes a different catalog.

## Settings transactions

Follow the owning module's persistence and change-notification model. Validate
an import before writing; batch notifications during a multi-module transaction
and restore touched modules in reverse order on failure. Presets contain
settings and logical resource references, not media, datasets, databases or
secrets. Preserve unknown-module/version handling according to the current codec.

Custom-start loadouts require the declared native world-simulation run identity;
the presence of a particular map manager does not establish ownership of a run.
Content-defined modes retain their own setup and starter-deck contracts.

## UI state

The selected value, effective value and saved value have separate lifetimes. Reset, close, reopen and module disable each affect those lifetimes. Pooled and asynchronous views release listeners and cancel obsolete work on replacement. Discovery uses the loaded Mods already present in the game.
