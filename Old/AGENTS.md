# Aura project

Terrias and AuraToolsExp are the two maintained Mods. Their C# projects are under src/Terrias and src/AuraToolsExp. [Resource layout](src/resource/layout.json) maps product resource sources to the game package layout. Reuse the repository build directory for incremental compilation. The shared project lists its source inputs in [Aura.Shared.csproj](src/shared/Aura.Shared/Aura.Shared.csproj). Use the repository src/host/Managed assemblies when inspecting game interfaces.

Use [the project map](.codex/skills/aura-project-dev/references/project-map.md), the domain skills and the design documents as references for discussion. Their earlier implementation decisions have historical scope. The new architecture may intentionally break compatibility and remove superseded systems.

Follow the [refactoring agreement](README.md#重构约定). Agree on the complete behavior, automated coverage, log evidence and manual acceptance procedure before implementing a system. During a phase run automated checks only. Mark a phase ready for manual acceptance when its full agreed scope is implemented. Record reproduction steps and logs from failed acceptance and use them to plan the next phase.
