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
foreach ($product in 'Terrias','AuraTools') {
    $spec = Get-Content -Raw -LiteralPath (Join-Path $root "src/Mods/$product/Package/Product.json") | ConvertFrom-Json
    $package = Join-Path $FixtureRoot $product
    $manifest = Get-Content -Raw -LiteralPath (Join-Path $package 'CorePackage.json') | ConvertFrom-Json
    $sources = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $targets = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($file in $manifest.files) { [void]$targets.Add($file.path) }
    foreach ($file in $spec.resources) {
        [void]$sources.Add($file.source)
        if (!$targets.Contains($file.target)) { throw "Missing packaged target $product/$($file.target)" }
        if ((Get-FileHash -LiteralPath (Join-Path $root $file.source)).Hash -ne
            (Get-FileHash -LiteralPath (Join-Path $package $file.target)).Hash) {
            throw "Published bytes differ from source $($file.source)"
        }
    }
    # Historical portraits are pinned artwork inputs in the authored shot. Moving them changes the reviewed
    # storyboard and generation receipts. Check the exact bytes and reject publishing either path or digest.
    $references = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $masters = Join-Path $root "src/resource/$product/GUI/Masters/SkillCinematics"
    foreach ($shotFile in Get-ChildItem -Path "$masters/*/Shot.json" -File) {
        $shot = Get-Content -LiteralPath $shotFile.FullName -Raw | ConvertFrom-Json
        $digest = $shot.input.sourcePortraitSha256
        if (!$digest) { continue }
        $path = $shot.input.portrait
        $base = "src/resource/$product/Resources/Media/Scenes/"
        if ($shot.provider -cne $product -or $shot.slot -cne 'SkillScene' -or
            !$path.StartsWith($base,[StringComparison]::Ordinal) -or $path -cnotmatch '^[A-Za-z0-9/_-]+\.png$' -or
            (Get-FileHash -LiteralPath (Join-Path $root $path)).Hash -ne $digest -or
            $sources.Contains($path) -or $manifest.files.sha256 -contains $digest) {
            throw "Invalid or packaged source portrait $path"
        }
        [void]$references.Add($path)
    }
    foreach ($folder in 'Data','Text','ModResource','Resources','Archive','audio','images') {
        $directory = Join-Path $root "src/resource/$product/$folder"
        if (!(Test-Path -LiteralPath $directory)) { continue }
        foreach ($asset in Get-ChildItem -LiteralPath $directory -File -Recurse) {
            $path = [IO.Path]::GetRelativePath($root,$asset.FullName).Replace('\','/')
            if (!$sources.Contains($path) -and !$references.Contains($path)) { throw "Missing product resource $path" }
        }
    }
}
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

# A pack made from a CRLF checkout is internally consistent but cannot register the LF release.
$archiveRelative = 'Resources/Archive/witches.json'
$archivePath = Join-Path $terrias $archiveRelative
$originalArchive = [IO.File]::ReadAllBytes($archivePath)
try {
    $utf8 = [Text.UTF8Encoding]::new($false,$true)
    if ($IsWindows) {
        $caseOnly = $utf8.GetString($originalManifest) | ConvertFrom-Json -AsHashtable
        ($caseOnly.files | Where-Object path -ceq $archiveRelative).path = $archiveRelative.ToLowerInvariant()
        [IO.File]::WriteAllText($manifestPath,($caseOnly | ConvertTo-Json -Depth 20),$utf8)
        & $check -PackageRoot $terrias @checkOptions -Quiet
    }
    $crlf = $utf8.GetString($originalArchive).Replace("`r`n","`n").Replace("`n","`r`n")
    [IO.File]::WriteAllBytes($archivePath,$utf8.GetBytes($crlf))
    $changed = $utf8.GetString($originalManifest) | ConvertFrom-Json -AsHashtable
    $archiveRow = $changed.files | Where-Object path -ceq $archiveRelative
    $archiveRow.size = (Get-Item -LiteralPath $archivePath).Length
    $archiveRow.sha256 = (Get-FileHash -LiteralPath $archivePath).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText($manifestPath,($changed | ConvertTo-Json -Depth 20),$utf8)
    Expect-Rejection $terrias "Registered resource SHA-256 mismatch: $archiveRelative"
} finally {
    [IO.File]::WriteAllBytes($archivePath,$originalArchive)
    [IO.File]::WriteAllBytes($manifestPath,$originalManifest)
}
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
    # Keep all original module identities. An invalid final declaration must fail even after valid earlier ones.
    foreach ($module in $manifest.modules) { $module.entryType = 'HostingPackageFixtures.InheritedModule' }
    $manifest.modules[-1].entryType = $TypeName
    $productEntry.size = (Get-Item -LiteralPath $productFile).Length
    $productEntry.sha256 = (Get-FileHash -LiteralPath $productFile).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 20))
}

try {
    $apiReference = '/reference:' + (Join-Path $terrias 'Runtime/Aura.Core.Api.dll')
    Build-EntryFixture $productFile @($apiReference)
    Set-EntryType 'HostingPackageFixtures.InheritedModule'
    & $check -PackageRoot $terrias @checkOptions -Quiet
    Write-Output 'Verified concrete module inheriting a generic base and an indirect interface without invoking its throwing constructors.'
    $archiveModule = $manifest.modules | Where-Object id -ceq 'WitchArchive'
    $archiveModule.entryType = 'Terrias.Presentation.WitchArchiveModule'
    [IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 20))
    Expect-Rejection $terrias "Missing registered resource fingerprint: $archiveRelative"
    foreach ($wrongType in 'Missing','NoContract','AbstractModule','InternalModule','OpenModule`1','RequiresArgument','InternalContainer+NestedModule') {
        $typeName = 'HostingPackageFixtures.' + $wrongType
        Set-EntryType $typeName
        Expect-Rejection $terrias "Invalid module entry type '$typeName'"
    }

    $missingDll = Join-Path $FixtureRoot 'System.VerificationMissing.dll'
    Build-EntryFixture $missingDll @('/define:BUILD_MISSING_REFERENCE')
    Build-EntryFixture $productFile @($apiReference, '/define:USE_MISSING_REFERENCE', "/reference:$missingDll")
    Set-EntryType 'HostingPackageFixtures.InheritedModule'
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
