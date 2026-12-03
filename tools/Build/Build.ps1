[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string]$GameManagedDir,
    [string]$DotNet
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
if (-not $DotNet) {
    $bundled = 'D:/ThirdLibrary/dotnet/8.0.428/dotnet.exe'
    $DotNet = if (Test-Path -LiteralPath $bundled) { $bundled } else { (Get-Command dotnet -ErrorAction Stop).Source }
}
if (-not $GameManagedDir) {
    $GameManagedDir = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) "Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/Managed"
}
$GameManagedDir = (Resolve-Path -LiteralPath $GameManagedDir).Path
if (-not (Test-Path -LiteralPath (Join-Path $GameManagedDir 'Witch.dll') -PathType Leaf)) { throw "Witch.dll not found in $GameManagedDir" }

$settings = @{
    DOTNET_CLI_HOME = Join-Path $root 'build/.dotnet'
    NUGET_PACKAGES = Join-Path $root 'build/.nuget/packages'
    NUGET_HTTP_CACHE_PATH = Join-Path $root 'build/.nuget-http'
    TEMP = Join-Path $root 'build/.tmp'
    TMP = Join-Path $root 'build/.tmp'
}
$saved = @{}
try {
    foreach ($key in $settings.Keys) {
        $saved[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
        [void][IO.Directory]::CreateDirectory($settings[$key])
        [Environment]::SetEnvironmentVariable($key, $settings[$key], 'Process')
    }
    # All third-party references in this phase ship with the game. The SDK supplies the targeting pack.
    $source = [IO.Directory]::CreateDirectory((Join-Path $root 'build/.nuget/local-feed')).FullName
    & $DotNet build (Join-Path $root 'AuraMods.sln') --configuration $Configuration --source $source --nologo --disable-build-servers "-p:GameManagedDir=$GameManagedDir" '-p:NuGetAudit=false'
    if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }
    foreach ($product in 'Terrias', 'AuraTools') {
        & (Join-Path $root 'tools/Packaging/Pack-Mod.ps1') -Product $product -Configuration $Configuration -GameManagedDir $GameManagedDir -DotNet $DotNet
        & (Join-Path $root 'tools/Verification/Test-ModPackage.ps1') -PackageRoot (Join-Path $root "dist/$product") -GameManagedDir $GameManagedDir -DotNet $DotNet
    }
} finally {
    foreach ($key in $saved.Keys) { [Environment]::SetEnvironmentVariable($key, $saved[$key], 'Process') }
}
