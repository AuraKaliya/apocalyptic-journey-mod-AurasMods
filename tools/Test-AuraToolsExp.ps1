param(
    [string]$Configuration = 'Release',
    [switch]$SkipBuild,
    [switch]$SkipModelIntegration,
    [switch]$SkipMedia
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'AuraToolsExp-Dev.Tests/AuraToolsExp-Dev.Tests.csproj'
$arguments = @('run','--project',$project,'-c',$Configuration)
if ($SkipBuild) { $arguments += '--no-build' }
& dotnet @arguments
if ($LASTEXITCODE -ne 0) { throw 'AuraTools behavior tests failed.' }
& (Join-Path $PSScriptRoot 'Test-AuraToolsContent.ps1')
if (-not $SkipMedia) { & (Join-Path $PSScriptRoot 'Test-AuraToolsMedia.ps1') }
if (-not $SkipModelIntegration) {
    & (Join-Path $PSScriptRoot 'Test-AuraToolsBundledModelRegistrationIntegration.ps1') -Configuration $Configuration -SkipBuild:$SkipBuild
}
Write-Host 'AuraTools behavior and owned content passed; game rendering is a separate acceptance layer.'
