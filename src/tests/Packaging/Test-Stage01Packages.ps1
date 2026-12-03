[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$FixtureRoot,
    [string]$GameManagedDir,
    [string]$DotNet
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$check = Join-Path $root 'tools/Verification/Test-ModPackage.ps1'
$terrias = Join-Path $FixtureRoot 'Terrias'
$tools = Join-Path $FixtureRoot 'AuraTools'
if (-not $GameManagedDir) {
    $GameManagedDir = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) "Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/Managed"
}
$checkOptions = @{ GameManagedDir = $GameManagedDir; DotNet = $DotNet }
foreach ($package in @($terrias,$tools)) { & $check -PackageRoot $package @checkOptions }
foreach ($name in 'Aura.Core.Api','Aura.Foundation','Aura.Core') {
    $a = (Get-FileHash -LiteralPath (Join-Path $terrias "Runtime/$name.dll")).Hash
    $b = (Get-FileHash -LiteralPath (Join-Path $tools "Runtime/$name.dll")).Hash
    if($a -ne $b){throw "Shared binaries differ: $name"}
}
function Expect-Rejection([string]$Package, [string]$ExpectedError) {
    try { & $check -PackageRoot $Package @checkOptions -Quiet }
    catch {
        if (-not $_.Exception.Message.Contains($ExpectedError)) { throw }
        Write-Output "Expected rejection: $($_.Exception.Message)"
        return
    }
    throw "Unexpected acceptance in $Package, expected '$ExpectedError'"
}

$manifestPath = Join-Path $terrias 'CorePackage.json'
$originalManifest = [IO.File]::ReadAllBytes($manifestPath)
$manifest = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json -AsHashtable
$productEntry = @($manifest.files | Where-Object role -eq 'product')[0]
$productFile = Join-Path $terrias $productEntry.path
$originalProduct = [IO.File]::ReadAllBytes($productFile)
$entrySource = Join-Path $PSScriptRoot 'ModuleEntryFixture.cs'
$sdk = & (Join-Path $root 'tools/Verification/Get-VerificationSdk.ps1') -DotNet $DotNet
$compiler = Join-Path $sdk.Directory 'Roslyn/bincore/csc.dll'
$runtimeReferences = @(
    ('/reference:' + (Join-Path $GameManagedDir 'mscorlib.dll'))
    ('/reference:' + (Join-Path $GameManagedDir 'netstandard.dll'))
)
function Build-EntryFixture([string]$Output, [string[]]$Options) {
    & $sdk.DotNet $compiler /noconfig /nologo /nostdlib+ /target:library "/out:$Output" @runtimeReferences @Options $entrySource
    if ($LASTEXITCODE -ne 0) { throw "Unable to compile the package metadata fixture: $Output" }
}
function Set-EntryType([string]$TypeName) {
    $manifest.modules[0].entryType = $TypeName
    $productEntry.size = (Get-Item -LiteralPath $productFile).Length
    $productEntry.sha256 = (Get-FileHash -LiteralPath $productFile).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 20))
}

try {
    $apiReference = '/reference:' + (Join-Path $terrias 'Runtime/Aura.Core.Api.dll')
    Build-EntryFixture $productFile @($apiReference)
    Set-EntryType 'Stage01PackageFixtures.InheritedModule'
    & $check -PackageRoot $terrias @checkOptions -Quiet
    Write-Output 'Verified concrete module inheriting a generic base and an indirect interface without invoking its throwing constructors.'
    foreach ($wrongType in 'Missing','NoContract','AbstractModule','InternalModule','OpenModule`1','RequiresArgument','InternalContainer+NestedModule') {
        $typeName = 'Stage01PackageFixtures.' + $wrongType
        Set-EntryType $typeName
        Expect-Rejection $terrias "Invalid module entry type '$typeName'"
    }

    $missingDll = Join-Path $FixtureRoot 'System.VerificationMissing.dll'
    Build-EntryFixture $missingDll @('/define:BUILD_MISSING_REFERENCE')
    Build-EntryFixture $productFile @($apiReference, '/define:USE_MISSING_REFERENCE', "/reference:$missingDll")
    Set-EntryType 'Stage01PackageFixtures.InheritedModule'
    Expect-Rejection $terrias 'Unresolved reference System.VerificationMissing'
} finally {
    [IO.File]::WriteAllBytes($manifestPath, $originalManifest)
    [IO.File]::WriteAllBytes($productFile, $originalProduct)
}
& $check -PackageRoot $terrias @checkOptions -Quiet

[IO.File]::WriteAllText((Join-Path $tools 'unlisted.txt'),'not a release file')
Expect-Rejection $tools 'Unlisted package file'
$manifest = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json -AsHashtable
$entry = @($manifest.files | Where-Object role -eq 'entry')[0]
$entry.sha256 = '0' * 64
[IO.File]::WriteAllText($manifestPath,($manifest | ConvertTo-Json -Depth 20))
Expect-Rejection $terrias 'Size or SHA-256 mismatch'
$entry.path = '../outside.dll'
[IO.File]::WriteAllText($manifestPath,($manifest | ConvertTo-Json -Depth 20))
Expect-Rejection $terrias 'Invalid or duplicate package path'

Write-Output 'PASS packaging'
