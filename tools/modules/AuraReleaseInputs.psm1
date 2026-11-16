Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'SharedConsumerManifest.psm1')

function Get-AuraReleaseFiles {
    param([Parameter(Mandatory)][string]$RepoRoot)
    $root = [IO.Path]::GetFullPath($RepoRoot).TrimEnd('\','/')
    # Package DLLs are transaction outputs; their sources remain release inputs.
    $generatedFiles = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($consumer in @(Get-SharedConsumers -RepoRoot $root -Classification product -DefaultOnly)) {
        foreach ($artifact in @(Get-SharedConsumerPackageArtifacts -RepoRoot $root -Consumer $consumer -Configuration Release)) {
            [void]$generatedFiles.Add([string]$artifact.Target)
        }
    }
    $files = New-Object 'System.Collections.Generic.List[string]'
    $localRoots = @(Get-SharedConsumers -RepoRoot $root -Classification product -DefaultOnly | ForEach-Object {
        Get-SharedConsumerRuntimeDependencies $_ | Where-Object { Test-ConsumerLocalDependency $_ } | ForEach-Object {
            ([string]$_.projectPath).Replace('\','/').Split('/')[0]
        }
    })
    $roots = @(Get-ChildItem -LiteralPath $root -Directory | Where-Object {
        $_.Name -in @('Terrias','AuraToolsExp','Managed','tools') -or $_.Name -in $localRoots -or $_.Name -match '(?:Shared|SharedCore|SharedRuntime-Dev|-Dev|Tests)$'
    })
    foreach ($directory in $roots) {
        $directories = New-Object 'System.Collections.Generic.Stack[string]'
        $directories.Push($directory.FullName)
        while ($directories.Count -gt 0) {
          $currentDirectory = $directories.Pop()
          foreach ($child in Get-ChildItem -LiteralPath $currentDirectory -Directory) {
            if ($child.Name -in @('bin','obj','Library','Temp','Logs','node_modules','.git','UnderTest')) { continue }
            if ($child.FullName -match '[\\/]VisualAssets[\\/]UnityProject$') { continue }
            if (($child.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Release directory is a reparse point: $($child.FullName)" }
            $directories.Push($child.FullName)
          }
          foreach ($file in Get-ChildItem -LiteralPath $currentDirectory -File) {
            $relative = $file.FullName.Substring($root.Length + 1).Replace('\','/')
            if ($relative -match '/(?:bin|obj|Library|Temp|Logs|node_modules|\.git|UnderTest)/' -or $relative -match '/VisualAssets/UnityProject/') { continue }
            if ($relative -match '\.publish-[a-f0-9]+\.(tmp|bak)$' -or $generatedFiles.Contains($relative)) { continue }
            # Unity rewrites these ignored fixture outputs during tests, including on a clean checkout.
            # Keep fixture source, package manifest and ProjectVersion in the fingerprint.
            if ($relative -match '^AuraToolsExp.ReplayUnity.Tests/(?:Assets/Tests/NativeHudFixtures/|ProjectSettings/(?!ProjectVersion\.txt$)|Packages/packages-lock\.json$)' -or
                ($relative.StartsWith('AuraToolsExp.ReplayUnity.Tests/') -and $file.Extension -eq '.meta')) { continue }
            $package = $relative -match '^(Terrias|AuraToolsExp)/'
            if (-not $package -and $file.Extension -notin @('.cs','.csproj','.props','.targets','.ps1','.psm1','.json','.dll','.txt','.py','.yaml','.yml','.asmdef','.unity','.prefab','.asset','.meta','.csv')) { continue }
            if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Release input is a reparse point: $relative" }
            $files.Add($relative)
          }
        }
    }
    foreach ($name in @('Directory.Build.props','Directory.Build.targets','global.json','NuGet.config','AGENTS.md','tools/shared-consumers.json')) {
        if (Test-Path -LiteralPath (Join-Path $root $name) -PathType Leaf) { if (-not $files.Contains($name)) { $files.Add($name) } }
    }
    $files.Sort([StringComparer]::Ordinal)
    return $files.ToArray()
}

function Get-AuraInputFingerprint {
    param([Parameter(Mandatory)][object[]]$Files)
    $lines = @($Files | ForEach-Object { [string]$_.path + "`t" + [string]$_.sha256 })
    $hash = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($hash.ComputeHash([Text.Encoding]::UTF8.GetBytes(($lines -join "`n"))))).Replace('-','') }
    finally { $hash.Dispose() }
}

function New-AuraReleaseInputSnapshot {
    param([Parameter(Mandatory)][string]$RepoRoot, [Parameter(Mandatory)][string]$Path)
    $entries = @(foreach ($relative in Get-AuraReleaseFiles $RepoRoot) {
        $file = Join-Path $RepoRoot $relative
        [pscustomobject]@{ path=$relative; bytes=(Get-Item -LiteralPath $file).Length; sha256=(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash }
    })
    $snapshot = [ordered]@{ schemaVersion=1; createdUtc=[DateTime]::UtcNow.ToString('O'); fingerprint=(Get-AuraInputFingerprint $entries); files=$entries }
    [IO.Directory]::CreateDirectory((Split-Path -Parent ([IO.Path]::GetFullPath($Path)))) | Out-Null
    [IO.File]::WriteAllText([IO.Path]::GetFullPath($Path), ($snapshot | ConvertTo-Json -Depth 6), [Text.UTF8Encoding]::new($false))
    return [pscustomobject]$snapshot
}

function Assert-AuraReleaseInputSnapshot {
    param([Parameter(Mandatory)][string]$RepoRoot, [Parameter(Mandatory)][string]$Path)
    $snapshot = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
    $current = @(Get-AuraReleaseFiles $RepoRoot)
    $expected = @($snapshot.files | ForEach-Object { [string]$_.path })
    if (@(Compare-Object $current $expected).Count -gt 0) { throw 'Release input inventory changed. Rebuild and revalidate the current snapshot.' }
    foreach ($entry in $snapshot.files) {
        $pathOnDisk = Join-Path $RepoRoot ([string]$entry.path)
        if ((Get-FileHash -LiteralPath $pathOnDisk -Algorithm SHA256).Hash -ne $entry.sha256) {
            throw "Release input changed after the snapshot: $($entry.path)"
        }
    }
    if ((Get-AuraInputFingerprint @($snapshot.files)) -ne $snapshot.fingerprint) { throw 'Release snapshot fingerprint is invalid.' }
    return $snapshot
}

function Enter-AuraReleaseLock {
    param([Parameter(Mandatory)][string]$RepoRoot)
    $identity = Get-AuraInputFingerprint @([pscustomobject]@{path=[IO.Path]::GetFullPath($RepoRoot).ToLowerInvariant();sha256=''})
    $mutex = [Threading.Mutex]::new($false, ('Local\AuraRelease-' + $identity))
    try {
        try { $entered = $mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $entered = $true }
        if (-not $entered) { throw 'Another process owns this repository release/build transaction.' }
        return $mutex
    } catch { $mutex.Dispose(); throw }
}

function Assert-AuraToolsOnlyBoundary {
    param([Parameter(Mandatory)][string]$RepoRoot, [Parameter(Mandatory)][string]$Configuration)
    $baselineRoot = Join-Path $RepoRoot "artifacts/shared-release/$Configuration"
    $manifestPath = Join-Path $baselineRoot 'shared-package-manifest.json'
    $snapshotPath = Join-Path $baselineRoot 'build-input.json'
    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf) -or
        -not (Test-Path -LiteralPath $snapshotPath -PathType Leaf)) {
        throw 'AuraToolsExp-only publication requires a previous full publication baseline.'
    }
    $manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $snapshot = Get-Content -LiteralPath $snapshotPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($manifest.schemaVersion -ne 2 -or $snapshot.schemaVersion -ne 1 -or
        $manifest.inputFingerprint -ne $snapshot.fingerprint -or
        (Get-AuraInputFingerprint @($snapshot.files)) -ne $snapshot.fingerprint) {
        throw 'The full publication baseline has inconsistent input evidence.'
    }
    # These are unchanged dependencies, not participants in this transaction.
    $protectedPattern = '^(Terrias|Terrias-Dev|Managed|AuraSharedCore|AuraSharedRuntime-Dev|AuraSkinNative-Dev|AuraDirectorDetour-Dev|[^/]*Shared)/|^(Directory\.Build\.(props|targets)|global\.json|NuGet\.config)$'
    $expected = @($snapshot.files | Where-Object { [string]$_.path -match $protectedPattern })
    $actual = @(Get-AuraReleaseFiles $RepoRoot | Where-Object { $_ -match $protectedPattern })
    if (@(Compare-Object @($expected | ForEach-Object path) $actual).Count -gt 0) {
        throw 'Protected source inventory changed; cannot publish only AuraToolsExp.'
    }
    foreach ($entry in $expected) {
        if ((Get-FileHash -LiteralPath (Join-Path $RepoRoot $entry.path) -Algorithm SHA256).Hash -ne $entry.sha256) {
            throw "Protected source changed; cannot publish only AuraToolsExp: $($entry.path)"
        }
    }
    $shared = Join-Path $RepoRoot "AuraSharedRuntime-Dev/bin/$Configuration/net472/Aura.Shared.dll"
    if ((Get-FileHash -LiteralPath $shared -Algorithm SHA256).Hash -ne $manifest.sharedSha256) {
        throw 'The canonical shared DLL differs from the full publication baseline.'
    }
    foreach ($consumer in @(Get-SharedConsumers $RepoRoot -Classification product -DefaultOnly)) {
        $packagedShared = Join-Path $RepoRoot ($consumer.packagePath + '/Aura.Shared.dll')
        if ((Get-FileHash -LiteralPath $packagedShared -Algorithm SHA256).Hash -ne $manifest.sharedSha256) {
            throw "Packaged shared DLL identity changed: $($consumer.id)"
        }
    }
    $selected = @(Get-SharedConsumers $RepoRoot -Classification product -Id AuraToolsExp)[0]
    if ([string]$selected.packagePath -ne 'AuraToolsExp/Scripts' -or
        [string]$selected.projectPath -ne 'AuraToolsExp-Dev/AuraToolsExp.Dll.csproj') {
        throw 'AuraToolsExp-only publication requires the declared product-local project and package paths.'
    }
    $localFiles = @($selected.runtimeDependencies | Where-Object { Test-ConsumerLocalDependency $_ } | ForEach-Object files)
    foreach ($artifact in @(Get-SharedConsumerPackageArtifacts $RepoRoot $selected $Configuration | Where-Object { $_.kind -eq 'runtime' -and $localFiles -notcontains (Split-Path -Leaf $_.Target) })) {
        if ((Get-FileHash -LiteralPath $artifact.Source -Algorithm SHA256).Hash -ne
            (Get-FileHash -LiteralPath (Join-Path $RepoRoot $artifact.Target) -Algorithm SHA256).Hash) {
            throw "Shared runtime dependency differs from the current package: $($artifact.Target)"
        }
    }
    return [pscustomobject]@{ parentTransactionId=$manifest.transactionId; sharedSha256=$manifest.sharedSha256 }
}

Export-ModuleMember -Function Get-AuraReleaseFiles,Get-AuraInputFingerprint,New-AuraReleaseInputSnapshot,Assert-AuraReleaseInputSnapshot,Enter-AuraReleaseLock,Assert-AuraToolsOnlyBoundary
