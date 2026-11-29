# Shared assembly and product ownership

The existing implementation compiles shared sources through [Aura.Shared.csproj](../../../../src/shared/Aura.Shared/Aura.Shared.csproj). The two consumers are [Terrias](../../../../src/Terrias/Runtime/Terrias.Dll.csproj) and [AuraToolsExp](../../../../src/AuraToolsExp/Runtime/AuraToolsExp.Dll.csproj). Their project references show which dependencies each product owns.

When discussing the redesign, identify the owner of each shared contract, its consumers, the state it shares across Mods, and what happens when either product is absent. Record the agreed contracts and their observable behavior in the system design.
