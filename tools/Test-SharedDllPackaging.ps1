param(
    [string]$Configuration = "Release",
    [ValidateSet("All", "AuraToolsExp")]
    [string]$Product = "All"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $repoRoot "tools\modules\SharedConsumerManifest.psm1") -Force
$sharedDll = Join-Path $repoRoot "AuraSharedRuntime-Dev\bin\$Configuration\net472\Aura.Shared.dll"

if (-not (Test-Path -LiteralPath $sharedDll -PathType Leaf)) {
    throw "Aura.Shared.dll is missing. Build shared consumers before packaging validation: $sharedDll"
}

$assemblyName = [System.Reflection.AssemblyName]::GetAssemblyName($sharedDll)
if ($assemblyName.Name -ne "Aura.Shared") {
    throw "Packaged shared runtime has wrong assembly name: $($assemblyName.Name)"
}

$expectedHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $sharedDll).Hash
$consumers = @(Get-SharedConsumers -RepoRoot $repoRoot -Classification product -DefaultOnly)
if ($consumers.Count -ne 2 `
    -or @($consumers.id) -notcontains "Terrias" `
    -or @($consumers.id) -notcontains "AuraToolsExp") {
    throw "Product shared consumers must be exactly Terrias and AuraToolsExp."
}
if ($Product -eq 'AuraToolsExp') { $consumers = @($consumers | Where-Object id -eq AuraToolsExp) }
$packagedDlls = @($consumers | ForEach-Object {
    ([string]$_.packagePath).Replace('/', '\') + "\Aura.Shared.dll"
})

foreach ($relative in $packagedDlls) {
    $path = Join-Path $repoRoot $relative
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Packaged Aura.Shared.dll is missing: $relative"
    }

    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash
    if ($hash -ne $expectedHash) {
        throw "Packaged Aura.Shared.dll hash mismatch: $relative"
    }
}

$sharedSourcePattern = 'Compile Include="[^"]*(AuraSharedCore|AuraAudioShared|AuraCardUseFxShared|AuraDecisionShared|AuraCombatAiShared|AuraLogShared|AuraJourneyShared|AuraModeShared|AuraSkinShared|AudioArbiterShared|BattleBgmArbiterShared|StarterDeckArbiterShared|UiRaycastSafetyShared|UiTransitionGuardShared|AuraCgShared|AuraDirectorShared|AuraDirectorDetour-Dev|AuraOnlineShared|AuraRoleShared)'
$consumerProjects = @($consumers | ForEach-Object { ([string]$_.projectPath).Replace('/', '\') })

foreach ($relative in $consumerProjects) {
    $text = Get-Content -Raw -LiteralPath (Join-Path $repoRoot $relative)
    if (-not $text.Contains("AuraSharedRuntime-Dev\Aura.Shared.csproj")) {
        throw "Consumer does not reference Aura.Shared runtime project: $relative"
    }

    if ($text -match $sharedSourcePattern) {
        throw "Consumer still compiles private shared source: $relative"
    }

    [xml]$projectXml = $text
    if (@($projectXml.SelectNodes('//Target/Copy')).Count -gt 0) {
        throw "Product consumer project must not write packaged DLLs directly: $relative"
    }
}

$artifactRoot = Join-Path $repoRoot "artifacts/shared-release/$Configuration"
if ($Product -eq 'AuraToolsExp') { $artifactRoot = Join-Path $artifactRoot 'AuraToolsExp' }
$publishManifestPath = Join-Path $artifactRoot 'shared-package-manifest.json'
if (-not (Test-Path -LiteralPath $publishManifestPath -PathType Leaf)) {
    throw "Product package publish manifest is missing: $publishManifestPath"
}
$publishManifest = Get-Content -Raw -LiteralPath $publishManifestPath | ConvertFrom-Json
if ($publishManifest.schemaVersion -ne 2 `
    -or [string]$publishManifest.configuration -ne $Configuration `
    -or [string]$publishManifest.transactionId -notmatch '^[0-9a-f]{32}$' `
    -or $publishManifest.sharedSha256 -ne $expectedHash) {
    throw "Product package publish manifest does not match the canonical shared DLL."
}
$publishedIds = @($publishManifest.consumers | ForEach-Object { [string]$_.id } | Sort-Object)
$expectedIds = @($consumers | ForEach-Object { [string]$_.id } | Sort-Object)
if ([string]::Join('|', $publishedIds) -ne [string]::Join('|', $expectedIds)) {
    throw "Product package publish manifest consumer set is stale."
}

foreach ($consumer in $consumers) {
    $manifestConsumer = @($publishManifest.consumers | Where-Object {
        [string]$_.id -eq [string]$consumer.id
    })
    if ($manifestConsumer.Count -ne 1) {
        throw "Product package publish manifest must contain one record for $($consumer.id)."
    }

    $expectedFiles = @(foreach ($artifact in Get-SharedConsumerPackageArtifacts -RepoRoot $repoRoot -Consumer $consumer -Configuration $Configuration) {
        [pscustomobject]@{
            Kind = $artifact.Kind
            Target = $artifact.Target
            Sha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $artifact.Source).Hash
        }
    })
    $actualFiles = @($manifestConsumer[0].files | Where-Object { $_.kind -ne 'payload' })
    if ($actualFiles.Count -ne $expectedFiles.Count) {
        throw "Product package publish manifest file set is stale: $($consumer.id)"
    }

    foreach ($expectedFile in $expectedFiles) {
        $actualFile = @($actualFiles | Where-Object { [string]$_.target -eq $expectedFile.Target })
        if ($actualFile.Count -ne 1 `
            -or [string]$actualFile[0].kind -ne $expectedFile.Kind `
            -or [string]$actualFile[0].sha256 -ne $expectedFile.Sha256) {
            throw "Product package publish manifest entry is stale: $($consumer.id)/$($expectedFile.Kind)"
        }

        $publishedPath = Resolve-ConsumerPath `
            -RepoRoot $repoRoot `
            -RelativePath $expectedFile.Target
        $publishedHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $publishedPath).Hash
        if ($publishedHash -ne $expectedFile.Sha256) {
            throw "Published package file does not match its manifest: $($expectedFile.Target)"
        }
    }
}

$inputSnapshot = Get-Content -LiteralPath (Join-Path $artifactRoot 'build-input.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if ($inputSnapshot.fingerprint -ne $publishManifest.inputFingerprint) { throw 'Manifest input fingerprint is stale.' }
foreach ($consumer in $publishManifest.consumers) {
    $prefix = [string]$consumer.id + '/'
    $expectedPayload = @($inputSnapshot.files | Where-Object { ([string]$_.path).StartsWith($prefix,[StringComparison]::Ordinal) })
    $payload = @($consumer.files | Where-Object kind -eq 'payload')
    if ($payload.Count -ne $expectedPayload.Count) { throw "Payload inventory differs: $($consumer.id)" }
    foreach ($entry in $expectedPayload) {
        $matches = @($payload | Where-Object target -eq $entry.path)
        if ($matches.Count -ne 1 -or $matches[0].sha256 -ne $entry.sha256 -or (Get-FileHash -LiteralPath (Join-Path $repoRoot $entry.path)).Hash -ne $entry.sha256) { throw "Payload is missing or changed: $($entry.path)" }
    }
}

$sanGuo = @(Get-SharedConsumers -RepoRoot $repoRoot -Classification test -Id "SanGuoShaExp")
if ($sanGuo.Count -ne 1 `
    -or -not ([string]$sanGuo[0].projectPath).StartsWith("TestMods/", [System.StringComparison]::Ordinal) `
    -or [bool]$sanGuo[0].defaultBuild) {
    throw "SanGuoShaExp must remain an explicit-only TestMods consumer."
}

Write-Host "Aura.Shared DLL packaging validation passed."
