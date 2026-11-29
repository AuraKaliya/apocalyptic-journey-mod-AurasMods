# Map Event Authoring Checklist

Use this reference when adding or changing Terrias map-visible events or event
chains. Pair it with the `terrias-event-dev` skill for event-specific checks.

## Files To Inspect

- `src/resource/Terrias/data/Map/terrias.csv`
- `src/resource/Terrias/text/Map/terrias.csv`
- `src/resource/Terrias/data/EventList/terrias.csv`
- `src/resource/Terrias/text/EventList/terrias.csv`
- `src/Terrias/Runtime/Scripting/EventScripts.cs`
- `src/Terrias/Runtime/Hooks/*` when map generation or selection behavior is involved.

## Authoring Rules

- Keep event CSV scripts as short `CS.Terrias.Dll.Scripting.EventScripts.*` calls.
- Keep Data and Text rows synchronized for every event and map row.
- Use `Sub_` ids for controlled story-chain event rows so they are not ordinary top-level events.
- Use full mod IDs in script arguments when referencing Terrias cards, relics, maps, or events.
- Put shared event behavior in `EventScripts.cs` or a supporting C# helper.
- Put map-generation or selection hooks under `src/Terrias/Runtime/Hooks/` after verifying the target game method in the decompiled reference.

## Game Reference Searches

Load [the game reference workflow](game-reference-index.md) before searching
the applicable decompile. Confirm the call chain and argument shape; keep
versioned findings with the incident evidence.
