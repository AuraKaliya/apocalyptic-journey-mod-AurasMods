param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$InputSnapshotPath = "",
    [string]$ValidationReceiptPath = "",
    [ValidateSet("All", "AuraToolsExp")]
    [string]$Product = "All"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $repoRoot "tools\modules\SharedConsumerManifest.psm1") -Force
Import-Module (Join-Path $repoRoot "tools\modules\RepositoryPath.psm1") -Force
Import-Module (Join-Path $repoRoot "tools\modules\AuraReleaseInputs.psm1") -Force
$releaseMutex = Enter-AuraReleaseLock -RepoRoot $repoRoot
try {
$artifactRoot = Join-Path $repoRoot "artifacts/shared-release/$Configuration"
$boundary = $null
if ($Product -eq 'AuraToolsExp') {
    $boundary = Assert-AuraToolsOnlyBoundary $repoRoot $Configuration
    $artifactRoot = Join-Path $artifactRoot 'AuraToolsExp'
}
if ([string]::IsNullOrWhiteSpace($InputSnapshotPath)) { $InputSnapshotPath = Join-Path $artifactRoot 'build-input.json' }
$inputSnapshot = Assert-AuraReleaseInputSnapshot -RepoRoot $repoRoot -Path $InputSnapshotPath
$validation = $null
if (-not [string]::IsNullOrWhiteSpace($ValidationReceiptPath)) {
    $validation = Get-Content -LiteralPath $ValidationReceiptPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($validation.schemaVersion -ne 2 -or -not $validation.success -or $validation.inputFingerprint -ne $inputSnapshot.fingerprint) { throw 'Validation receipt does not cover these release inputs and runtime dependencies. Revalidate the current build.' }
}

$consumers = @(Get-SharedConsumers -RepoRoot $repoRoot -Classification product -DefaultOnly)
if ($consumers.Count -ne 2 `
    -or @($consumers.id) -notcontains "Terrias" `
    -or @($consumers.id) -notcontains "AuraToolsExp") {
    throw "Product shared consumers must be exactly Terrias and AuraToolsExp."
}
$protectedPackages = @()
if ($Product -eq 'AuraToolsExp') {
    $protectedPackages = @(foreach ($consumer in @($consumers | Where-Object id -ne AuraToolsExp)) {
        foreach ($item in @(Get-SharedConsumerPackageArtifacts $repoRoot $consumer $Configuration)) {
            $path = Resolve-ConsumerPath $repoRoot $item.Target
            [pscustomobject]@{ path=$path; sha256=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
        }
    })
    $consumers = @($consumers | Where-Object id -eq AuraToolsExp)
}

$sharedSource = Join-Path $repoRoot "AuraSharedRuntime-Dev\bin\$Configuration\net472\Aura.Shared.dll"
if (-not (Test-Path -LiteralPath $sharedSource -PathType Leaf)) {
    throw "Canonical Aura.Shared.dll is missing: $sharedSource"
}
$sharedHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $sharedSource).Hash
if ($null -ne $validation -and $validation.sharedSha256 -ne $sharedHash) { throw 'Shared assembly changed after validation.' }
$transactionId = [Guid]::NewGuid().ToString("N")
$operations = New-Object System.Collections.Generic.List[object]
$transactionCommitted = $false
[IO.Directory]::CreateDirectory($artifactRoot) | Out-Null
$manifestPath = Join-Path $artifactRoot "shared-package-manifest.json"

try {
    foreach ($consumer in $consumers) {
        $artifacts = @(Get-SharedConsumerPackageArtifacts -RepoRoot $repoRoot -Consumer $consumer -Configuration $Configuration)
        if ($null -ne $validation) {
            $validatedAssembly = @($validation.assemblies | Where-Object id -eq $consumer.id)
            if ($validatedAssembly.Count -ne 1 -or @($validatedAssembly[0].files).Count -ne $artifacts.Count) {
                throw "Validation receipt does not cover all product artifacts: $($consumer.id)"
            }
        }

        $packageRoot = Resolve-ConsumerPath -RepoRoot $repoRoot -RelativePath ([string]$consumer.packagePath)
        [System.IO.Directory]::CreateDirectory($packageRoot) | Out-Null
        foreach ($item in $artifacts) {
            if (-not (Test-Path -LiteralPath $item.Source -PathType Leaf)) {
                throw "Product artifact is missing: $($consumer.id) -> $($item.Source)"
            }
            $target = Resolve-ConsumerPath -RepoRoot $repoRoot -RelativePath $item.Target
            $sourceHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $item.Source).Hash
            if ($null -ne $validation) {
                $validatedFile = @($validatedAssembly[0].files | Where-Object target -eq $item.Target)
                if ($validatedFile.Count -ne 1 -or $validatedFile[0].sha256 -ne $sourceHash) {
                    throw "Product artifact changed after validation: $($item.Target)"
                }
            }
            $operation = [pscustomobject]@{
                Consumer = [string]$consumer.id
                Kind = [string]$item.Kind
                Source = [string]$item.Source
                SourceHash = $sourceHash
                Target = $target
                Stage = "$target.publish-$transactionId.tmp"
                Backup = "$target.publish-$transactionId.bak"
                Existed = Test-Path -LiteralPath $target -PathType Leaf
                Committed = $false
            }
            $operations.Add($operation)

            Copy-Item -LiteralPath $operation.Source -Destination $operation.Stage -Force
            $stageHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $operation.Stage).Hash
            if ($operation.SourceHash -ne $stageHash) {
                throw "Staged package hash mismatch: $target"
            }
        }
    }

    $packageOperations = $operations.ToArray()
    $publishManifest = [ordered]@{
        schemaVersion = 2
        productScope = $Product
        parentFullTransaction = $boundary
        transactionId = $transactionId
        configuration = $Configuration
        sharedSha256 = $sharedHash
        inputFingerprint = $inputSnapshot.fingerprint
        validation = $validation
        consumers = @($packageOperations | Group-Object Consumer | ForEach-Object {
            [ordered]@{
                id = $_.Name
                files = @($_.Group | ForEach-Object {
                    [ordered]@{
                        kind = $_.Kind
                        target = Get-RepositoryRelativePath -RepoRoot $repoRoot -Path $_.Target
                        sha256 = $_.SourceHash
                    }
                })
            }
        })
    }

    foreach ($consumer in $publishManifest.consumers) {
        $prefix = [string]$consumer.id + '/'
        $payload = @($inputSnapshot.files | Where-Object { ([string]$_.path).StartsWith($prefix, [StringComparison]::Ordinal) } | ForEach-Object {
            [pscustomobject]@{ kind='payload'; target=[string]$_.path; sha256=[string]$_.sha256; bytes=[long]$_.bytes }
        })
        $consumer.files = @($consumer.files) + $payload
    }

    [System.IO.Directory]::CreateDirectory($artifactRoot) | Out-Null
    # Commit evidence with the DLLs; a failed publication restores the old package's evidence too.
    $evidence = @(@{ Source=$InputSnapshotPath; Name='build-input.json' })
    if ($null -ne $validation) { $evidence += @{ Source=$ValidationReceiptPath; Name='validation.json' } }
    foreach ($item in $evidence) {
        $target = Join-Path $artifactRoot $item.Name
        $operation = [pscustomobject]@{
            Consumer=''; Kind='evidence'; Source=$item.Source
            SourceHash=(Get-FileHash -LiteralPath $item.Source -Algorithm SHA256).Hash
            Target=$target; Stage="$target.publish-$transactionId.tmp"; Backup="$target.publish-$transactionId.bak"
            Existed=(Test-Path -LiteralPath $target -PathType Leaf); Committed=$false
        }
        $operations.Add($operation)
        Copy-Item -LiteralPath $operation.Source -Destination $operation.Stage -Force
        if ((Get-FileHash -LiteralPath $operation.Stage).Hash -ne $operation.SourceHash) { throw 'Staged evidence hash mismatch.' }
    }
    $manifestOperation = [pscustomobject]@{
        Consumer = ""
        Kind = "manifest"
        Source = ""
        SourceHash = ""
        Target = $manifestPath
        Stage = "$manifestPath.publish-$transactionId.tmp"
        Backup = "$manifestPath.publish-$transactionId.bak"
        Existed = Test-Path -LiteralPath $manifestPath -PathType Leaf
        Committed = $false
    }
    $operations.Add($manifestOperation)
    $manifestJson = $publishManifest | ConvertTo-Json -Depth 8
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText(
        $manifestOperation.Stage,
        $manifestJson + [System.Environment]::NewLine,
        $utf8NoBom)
    $manifestOperation.SourceHash = `
        (Get-FileHash -Algorithm SHA256 -LiteralPath $manifestOperation.Stage).Hash

    foreach ($operation in $operations) {
        try {
            if ($operation.Existed) {
                [System.IO.File]::Replace($operation.Stage, $operation.Target, $operation.Backup, $true)
            }
            else {
                [System.IO.File]::Move($operation.Stage, $operation.Target)
            }
            $operation.Committed = $true
        }
        catch {
            throw "Publish commit failed: $($operation.Target): $($_.Exception.Message)"
        }
    }

    foreach ($operation in $operations) {
        $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $operation.Target).Hash
        if ($actual -ne $operation.SourceHash) {
            throw "Published artifact hash mismatch: $($operation.Target)"
        }
    }
    foreach ($protected in $protectedPackages) {
        if ((Get-FileHash -LiteralPath $protected.path -Algorithm SHA256).Hash -ne $protected.sha256) {
            throw "An unselected product artifact changed during publication: $($protected.path)"
        }
    }
    $transactionCommitted = $true
}
catch {
    for ($index = $operations.Count - 1; $index -ge 0; $index--) {
        $operation = $operations[$index]
        if (-not $operation.Committed) {
            continue
        }
        try {
            if ($operation.Existed) {
                if (-not (Test-Path -LiteralPath $operation.Backup -PathType Leaf)) {
                    throw "Rollback backup is missing: $($operation.Backup)"
                }
                if (Test-Path -LiteralPath $operation.Target -PathType Leaf) {
                    [System.IO.File]::Replace(
                        $operation.Backup,
                        $operation.Target,
                        $operation.Stage,
                        $true)
                }
                else {
                    [System.IO.File]::Move($operation.Backup, $operation.Target)
                }
            }
            elseif (-not $operation.Existed -and (Test-Path -LiteralPath $operation.Target -PathType Leaf)) {
                Remove-Item -LiteralPath $operation.Target -Force
            }
            $operation.Committed = $false
        }
        catch {
            Write-Warning "Publish rollback failed: $($operation.Target): $($_.Exception.Message)"
        }
    }
    throw
}
finally {
    foreach ($operation in $operations) {
        if (Test-Path -LiteralPath $operation.Stage -PathType Leaf) {
            Remove-Item -LiteralPath $operation.Stage -Force
        }
        if (($transactionCommitted -or -not $operation.Committed) `
            -and (Test-Path -LiteralPath $operation.Backup -PathType Leaf)) {
            Remove-Item -LiteralPath $operation.Backup -Force
        }
    }
}

Write-Host "Product consumer package transaction committed: $transactionId"
Write-Host "Aura.Shared.dll SHA256: $sharedHash"
Write-Host "Publish manifest: $manifestPath"

} finally { $releaseMutex.ReleaseMutex(); $releaseMutex.Dispose() }
