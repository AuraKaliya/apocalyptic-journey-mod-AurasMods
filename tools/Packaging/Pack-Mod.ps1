[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Terrias', 'AuraTools')][string]$Product,
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string]$GameManagedDir,
    [string]$DotNet
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$verification = @{}
if ($GameManagedDir) { $verification.GameManagedDir = $GameManagedDir }
if ($DotNet) { $verification.DotNet = $DotNet }
$productDir = Join-Path $root "src/Mods/$Product/Package"
$spec = Get-Content -LiteralPath (Join-Path $productDir 'Product.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$native = Get-Content -LiteralPath (Join-Path $productDir 'ModConfig.template.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if ($spec.productId -cne $Product -or $native.ModName -cne $Product) { throw "Unexpected product identity in $productDir" }
$native | Add-Member -NotePropertyName ModVersion -NotePropertyValue $spec.productVersion -Force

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
    if ($inputs.Contains($Relative) -or $Relative -in @('ModConfig.json','CorePackage.json')) { throw "Duplicate entry: $Relative" }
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
function Publish-Package {
    if (Test-Path -LiteralPath $destination) {
        # Only replace a previously generated, fully accounted-for package. An unrelated directory is preserved.
        & (Join-Path $root 'tools/Verification/Test-ModPackage.ps1') -PackageRoot $destination -ExpectedProduct $Product -AllowContentDrift -Quiet @verification
        if ([IO.File]::ReadAllText((Join-Path $destination 'CorePackage.json')) -ceq $manifestText -and [IO.File]::ReadAllText((Join-Path $destination 'ModConfig.json')) -ceq $nativeText) {
            try {
                & (Join-Path $root 'tools/Verification/Test-ModPackage.ps1') -PackageRoot $destination -ExpectedProduct $Product -Quiet @verification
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
        $utf8 = [Text.UTF8Encoding]::new($false)
        [IO.File]::WriteAllText((Join-Path $staged 'ModConfig.json'), $nativeText, $utf8)
        [IO.File]::WriteAllText((Join-Path $staged 'CorePackage.json'), $manifestText, $utf8)
        & (Join-Path $root 'tools/Verification/Test-ModPackage.ps1') -PackageRoot $staged -ExpectedProduct $Product -Quiet @verification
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
            # Only discard our candidate if the old package is still in place.
            if ((Test-Path -LiteralPath $destination) -and -not (Test-Path -LiteralPath $previous)) {
                Remove-PackageStage $work $workName
            }
            throw [IO.IOException]::new("Cannot replace '$destination'. Close Explorer windows or programs using its subfolders and check write access. $($cause.Message)", $cause)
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
