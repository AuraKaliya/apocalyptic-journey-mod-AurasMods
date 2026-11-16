param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$ManagedPath = "",
    [switch]$RunTests
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $repoRoot "tools\modules\SharedConsumerManifest.psm1") -Force
Import-Module (Join-Path $repoRoot "tools\modules\AuraReleaseInputs.psm1") -Force

if ([string]::IsNullOrWhiteSpace($ManagedPath)) {
    $ManagedPath = Join-Path $repoRoot "Managed"
}
$ManagedPath = [System.IO.Path]::GetFullPath($ManagedPath)
if (-not (Test-Path -LiteralPath $ManagedPath -PathType Container)) {
    throw "Managed reference directory is missing: $ManagedPath"
}
if ($null -eq (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "The .NET SDK is not available on PATH."
}

$releaseMutex = Enter-AuraReleaseLock -RepoRoot $repoRoot
try {
function Invoke-BuildStep {
    param(
        [string]$Name,
        [string]$Script,
        [hashtable]$Arguments
    )

    $scriptPath = Join-Path $PSScriptRoot $Script
    if (-not (Test-Path -LiteralPath $scriptPath -PathType Leaf)) {
        throw "Build script is missing: $scriptPath"
    }

    Write-Host ""
    Write-Host "==> $Name" -ForegroundColor Cyan
    $global:LASTEXITCODE = 0
    & $scriptPath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Name failed with exit code $LASTEXITCODE."
    }
}

Write-Host "Rebuilding repository deliverables"
Write-Host "Configuration: $Configuration"
Write-Host "Managed references: $ManagedPath"

Invoke-BuildStep `
    -Name "Main MOD assemblies" `
    -Script "Build-MainSharedConsumers.ps1" `
    -Arguments @{
        Configuration = $Configuration
        ManagedPath = $ManagedPath
    }

if ($RunTests) {
    Invoke-BuildStep `
        -Name "AuraToolsExp regression tests" `
        -Script "Test-AuraToolsExp.ps1" `
        -Arguments @{
            Configuration = $Configuration
        }
}

$expectedOutputs = @(
    foreach ($consumer in @(Get-SharedConsumers -RepoRoot $repoRoot -Classification product -DefaultOnly)) {
        Get-SharedConsumerPackageArtifacts -RepoRoot $repoRoot -Consumer $consumer -Configuration $Configuration |
            ForEach-Object { $_.Target }
    }
)

$artifacts = foreach ($relativePath in $expectedOutputs) {
    $path = Join-Path $repoRoot $relativePath
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Expected build output is missing: $path"
    }
    $file = Get-Item -LiteralPath $path
    if ($file.Length -le 0) {
        throw "Expected build output is empty: $path"
    }
    [pscustomobject]@{
        Artifact = $relativePath
        SizeMB = [Math]::Round($file.Length / 1MB, 2)
    }
}

Write-Host ""
Write-Host "All repository deliverables rebuilt successfully." `
    -ForegroundColor Green
$artifacts | Format-Table -AutoSize

} finally { $releaseMutex.ReleaseMutex(); $releaseMutex.Dispose() }
