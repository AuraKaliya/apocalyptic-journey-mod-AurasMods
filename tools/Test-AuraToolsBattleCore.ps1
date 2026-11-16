param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
& dotnet build (Join-Path $repoRoot 'AuraToolsExp.BattleCore/AuraToolsExp.BattleCore.csproj') -c $Configuration -f net472 --nologo
if ($LASTEXITCODE -ne 0) { throw 'Game-compatible BattleCore compilation failed.' }
& dotnet run --project (Join-Path $repoRoot 'AuraToolsExp.BattleCore.Tests/AuraToolsExp.BattleCore.Tests.csproj') -c $Configuration
if ($LASTEXITCODE -ne 0) { throw 'BattleCore state/choice/transport/commit tests failed.' }
