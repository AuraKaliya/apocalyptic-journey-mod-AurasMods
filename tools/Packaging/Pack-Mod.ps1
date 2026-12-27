[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Terrias', 'AuraTools')][string]$Product,
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string]$GameManagedDir,
    [string]$DotNet
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
# Use the same Roslyn host even when the package is built by Windows PowerShell 5.1.
# Check before any up-to-date shortcut, build of tool dependencies or change to dist.
$audit = & pwsh -NoProfile -NonInteractive -File (Join-Path $root 'tools/Verification/Test-ContentOwnership.ps1') -Product $Product 2>&1
if ($LASTEXITCODE -ne 0) { throw "Content ownership check failed for $Product. $($audit -join [Environment]::NewLine)" }
Write-Verbose ($audit -join [Environment]::NewLine)
$testPackage = Join-Path $root 'tools/Verification/Test-ModPackage.ps1'
$verification = @{ ExpectedProduct=$Product; Quiet=$true }
if ($GameManagedDir) { $verification.GameManagedDir = $GameManagedDir }
if ($DotNet) { $verification.DotNet = $DotNet }
$productDir = Join-Path $root "src/Mods/$Product/Package"
$spec = Get-Content -LiteralPath (Join-Path $productDir 'Product.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$native = Get-Content -LiteralPath (Join-Path $productDir 'ModConfig.template.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if ($spec.productId -cne $Product -or $native.ModName -cne $Product) { throw "Unexpected product identity in $productDir" }
$native | Add-Member -NotePropertyName ModVersion -NotePropertyValue $spec.productVersion -Force
# The game rewrites the installation marker. Keep it out of the immutable release fingerprint.
$marker = Get-Item -LiteralPath (Join-Path $productDir '.workshop-id') -Force
if ($marker.PSIsContainer -or ($marker.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Invalid Workshop marker for $Product" }
$workshopId = [IO.File]::ReadAllText($marker.FullName)
$native | Add-Member -NotePropertyName PublishedFileId -NotePropertyValue $workshopId -Force

function Resolve-Child([string]$Parent, [string]$Relative) {
    if ([string]::IsNullOrWhiteSpace($Relative) -or [IO.Path]::IsPathRooted($Relative) -or $Relative -match '[:\\]|(^|/)(\.{0,2})(/|$)') { throw "Invalid relative path: $Relative" }
    $prefix = [IO.Path]::GetFullPath($Parent).TrimEnd('\','/') + [IO.Path]::DirectorySeparatorChar
    $full = [IO.Path]::GetFullPath([IO.Path]::Combine($prefix,$Relative))
    if (-not $full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { throw "Path escapes $Parent" }
    return $full
}

$inputs = [ordered]@{}
function Add-PackageFile([string]$Relative, [string]$Source, [string]$Role) {
    [void](Resolve-Child $root $Relative)
    if ($inputs.Contains($Relative) -or $Relative -in @('ModConfig.json','CorePackage.json','.workshop-id')) { throw "Duplicate entry: $Relative" }
    $item = Get-Item -LiteralPath $Source -ErrorAction Stop
    if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Expected regular file: $Source" }
    $inputs.Add($Relative, [pscustomobject]@{ Source=$item.FullName; Role=$Role; Size=$item.Length; Hash=(Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToLowerInvariant() })
}
$binaries = [ordered]@{ entry="$Product.Entry"; api='Aura.Core.Api'; foundation='Aura.Foundation'; core='Aura.Core'; product="$Product.Runtime" }
foreach ($role in $binaries.Keys) {
    $name = $binaries[$role]
    $dll = Join-Path $root "build/bin/$name/$Configuration/netstandard2.1/$name.dll"
    $target = if ($role -eq 'entry') { 'Scripts/Entry.dll' } else { "Runtime/$name.dll" }
    Add-PackageFile $target $dll $role
}
$harmony = Join-Path $root 'src/Foundation/ThirdParty/Harmony'
Add-PackageFile 'Runtime/0Harmony.dll' (Join-Path $harmony '0Harmony.dll') 'dependency'
Add-PackageFile 'Licenses/Harmony.txt' (Join-Path $harmony 'LICENSE.txt') 'resource'
if ($Product -ceq 'AuraTools') {
    & (Join-Path $root 'tools/Build/Build-TacticalAgent.ps1')
    Add-PackageFile 'Resources/TacticalAgent/Aura.TacticalAgent.exe' (Join-Path $root 'build/Agent/win-x64/Aura.TacticalAgent.exe') 'resource'
    Add-PackageFile 'Licenses/TacticalAgent.txt' (Join-Path $root 'build/Agent/win-x64/NOTICE.txt') 'resource'
    $verification.TacticalAgentHash=$inputs['Resources/TacticalAgent/Aura.TacticalAgent.exe'].Hash
}
foreach ($resource in $spec.resources) { Add-PackageFile $resource.target (Resolve-Child $root $resource.source) 'resource' }
$files = foreach ($relative in $inputs.Keys) {
    $item = $inputs[$relative]
    [ordered]@{ path=$relative; role=$item.Role; size=$item.Size; sha256=$item.Hash }
}
function Read-AssemblyVersion([string]$Name) {
    return [Reflection.AssemblyName]::GetAssemblyName($inputs["Runtime/$Name.dll"].Source).Version.ToString(3)
}
$manifest = [ordered]@{
    schemaVersion=$spec.schemaVersion; productId=$Product; productVersion=$spec.productVersion
    coreVersion=(Read-AssemblyVersion 'Aura.Core'); apiVersion=(Read-AssemblyVersion 'Aura.Core.Api'); requiredApi=$spec.requiredApi
    modules=@($spec.modules); files=@($files)
}
$dist = [IO.Directory]::CreateDirectory((Join-Path $root 'dist')).FullName
if ((Get-Item -LiteralPath $dist).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected output link: $dist" }
$destination = Resolve-Child $dist $Product
$nativeText = $native | ConvertTo-Json -Depth 16
$manifestText = $manifest | ConvertTo-Json -Depth 24
if ($PSEdition -eq 'Desktop') {
    # Windows PowerShell uses different indentation and empty arrays. Keep the same package bytes as pwsh.
    if (-not ('Newtonsoft.Json.Linq.JObject' -as [type])) {
        $sdk = & (Join-Path $root 'tools/Verification/Get-VerificationSdk.ps1') -DotNet $DotNet
        Add-Type -LiteralPath (Join-Path $sdk.ToolsDirectory 'Newtonsoft.Json.dll')
    }
    $nativeText = [Newtonsoft.Json.Linq.JObject]::Parse($nativeText).ToString()
    $manifestText = [Newtonsoft.Json.Linq.JObject]::Parse($manifestText).ToString()
}
function Remove-PackageStage([string]$Work, [string]$WorkName) {
    $cleanupDir = (Resolve-Path -LiteralPath $Work).Path
    if ($cleanupDir -ne (Resolve-Child $dist $WorkName) -or
        ((Get-Item -LiteralPath $cleanupDir).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        @(Get-ChildItem -Force -Recurse -LiteralPath $cleanupDir -Attributes ReparsePoint).Count) { throw "Unexpected staging path: $cleanupDir" }
    Add-Type -AssemblyName Microsoft.VisualBasic
    [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory($cleanupDir,'OnlyErrorDialogs','SendToRecycleBin','ThrowException')
    if (Test-Path -LiteralPath $cleanupDir) { throw "Staging directory retained: $cleanupDir" }
}
function Update-PackageFiles([string]$Staged, [string]$Previous) {
    # Explorer can keep child directories open even when it only shows dist.
    # Recheck ownership and plan all changes before touching the existing files.
    & $testPackage -PackageRoot $destination -AllowContentDrift @verification
    $old = Get-Content -LiteralPath (Join-Path $destination 'CorePackage.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $paths = [Collections.Generic.HashSet[string]]::new([string[]]$old.files.path, [StringComparer]::Ordinal)
    if (-not $paths.SetEquals([string[]]$inputs.Keys)) { throw 'Package layout changed. A directory swap is required.' }

    # Publish the manifest last. Check the actual bytes even if the old manifest matches.
    $changes = foreach ($relative in @($inputs.Keys) + '.workshop-id' + 'ModConfig.json' + 'CorePackage.json') {
        $source = Resolve-Child $Staged $relative
        $target = Resolve-Child $destination $relative
        if (-not [IO.File]::Exists($target)) { throw "Missing '$target'. A directory swap is required." }
        $hash = if ($inputs.Contains($relative)) { $inputs[$relative].Hash } else { (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash }
        if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $hash) {
            [pscustomobject]@{ Source=$source; Target=$target; Backup=(Resolve-Child $Previous $relative) }
        }
    }
    $undo = [Collections.Generic.Stack[object]]::new()
    $verified = $false
    $updateFailure = $null
    try {
        foreach ($change in $changes) {
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($change.Backup))
            $undo.Push($change)
            try { [IO.File]::Replace($change.Source, $change.Target, $change.Backup) }
            catch {
                $cause = $_.Exception.GetBaseException()
                throw [IO.IOException]::new("Cannot update '$($change.Target)'. $($cause.Message)", $cause)
            }
        }
        & $testPackage -PackageRoot $destination @verification
        $verified = $true
    } catch {
        $updateFailure = $_.Exception
        throw
    } finally {
        if (-not $verified) {
            $errors = foreach ($change in $undo) {
                if (-not [IO.File]::Exists($change.Backup)) { continue }
                try {
                    if ([IO.File]::Exists($change.Target)) { [IO.File]::Replace($change.Backup, $change.Target, $change.Source) }
                    else { [IO.File]::Move($change.Backup, $change.Target) }
                } catch { "Cannot restore '$($change.Target)'. $($_.Exception.GetBaseException().Message)" }
            }
            if ($errors) { throw [IO.IOException]::new("$($updateFailure.Message) $($errors -join ' ')", $updateFailure) }
        }
    }
}
function Publish-Package {
    if (Test-Path -LiteralPath $destination) {
        # Only replace a previously generated, fully accounted-for package. An unrelated directory is preserved.
        & $testPackage -PackageRoot $destination -AllowContentDrift @verification
        if ([IO.File]::ReadAllText((Join-Path $destination 'CorePackage.json')) -ceq $manifestText -and [IO.File]::ReadAllText((Join-Path $destination 'ModConfig.json')) -ceq $nativeText) {
            try {
                & $testPackage -PackageRoot $destination @verification
                Write-Output "Up to date: $destination"
                return
            } catch { Write-Verbose "Rebuilding previously generated files: $($_.Exception.Message)" }
        }
    }
    $workName = '.' + $Product + '-' + [Guid]::NewGuid().ToString('N')
    $work = Resolve-Child $dist $workName
    [void][IO.Directory]::CreateDirectory($work)
    $staged = Resolve-Child $work 'next'
    $previous = Resolve-Child $work 'previous'
    try {
        [void][IO.Directory]::CreateDirectory($staged)
        foreach ($relative in $inputs.Keys) {
            $out = Resolve-Child $staged $relative
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($out))
            [IO.File]::Copy($inputs[$relative].Source, $out)
        }
        [IO.File]::Copy($marker.FullName, (Join-Path $staged '.workshop-id'))
        $utf8 = [Text.UTF8Encoding]::new($false)
        [IO.File]::WriteAllText((Join-Path $staged 'ModConfig.json'), $nativeText, $utf8)
        [IO.File]::WriteAllText((Join-Path $staged 'CorePackage.json'), $manifestText, $utf8)
        & $testPackage -PackageRoot $staged @verification
    } catch {
        # The previous package has not been moved. Only this attempt's candidate exists here.
        $failure = $_.Exception
        try { Remove-PackageStage $work $workName }
        catch { throw [IO.IOException]::new("$($failure.Message) Candidate cleanup failed at '$work': $($_.Exception.Message)", $failure) }
        throw
    }
    if (Test-Path -LiteralPath $destination) {
        try { [IO.Directory]::Move($destination, $previous) }
        catch {
            $cause = $_.Exception.GetBaseException()
            if (-not (Test-Path -LiteralPath $destination) -or (Test-Path -LiteralPath $previous)) { throw }
            try {
                # Win32 access denied, sharing violation or lock violation.
                if (($cause.HResult -band 0xffff) -notin 5,32,33) { throw $cause }
                Update-PackageFiles $staged $previous
            } catch {
                $failure = $_.Exception
                if ((Test-Path -LiteralPath $previous) -and (Get-ChildItem -LiteralPath $previous -File -Recurse -Force)) {
                    throw [IO.IOException]::new("Rollback incomplete for '$destination'. Backups retained in '$previous'. $($failure.Message)", $failure)
                }
                Remove-PackageStage $work $workName
                throw [IO.IOException]::new("Cannot replace '$destination'. Close Explorer windows on '$dist' or programs using the package and check write access. $($failure.Message)", $failure)
            }
            Remove-PackageStage $work $workName
            Write-Output "Packed $Product -> $destination (updated files in place)"
            return
        }
    }
    try { [IO.Directory]::Move($staged, $destination) }
    catch {
        if ((Test-Path -LiteralPath $previous) -and -not (Test-Path -LiteralPath $destination)) { [IO.Directory]::Move($previous, $destination) }
        throw
    }
    Remove-PackageStage $work $workName
    Write-Output "Packed $Product -> $destination"
}

# Competing builds of the same product verify and replace the previous generation in order.
$locks = [IO.Directory]::CreateDirectory((Join-Path $root 'build/packaging/locks')).FullName
$lockFile = Join-Path $locks "$Product.lock"
$watch = [Diagnostics.Stopwatch]::StartNew()
while ($true) {
    try {
        $lease = [IO.File]::Open($lockFile, 'OpenOrCreate', 'ReadWrite', 'None')
        break
    } catch [IO.IOException] {
        if ($watch.Elapsed.TotalSeconds -ge 30) { throw }
        Start-Sleep -Milliseconds 100
    }
}
try { Publish-Package } finally { $lease.Dispose() }
