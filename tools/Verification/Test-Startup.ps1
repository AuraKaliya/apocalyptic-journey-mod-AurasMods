[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')][string]$Configuration = 'Debug',
    [string]$DotNet = 'D:/ThirdLibrary/dotnet/8.0.428/dotnet.exe',
    [string]$Mono = 'D:/Unity/6000.0.46f1/Editor/Data/MonoBleedingEdge/bin/mono.exe',
    [string]$GameManagedDir,
    [string[]]$Scenario
)
$ErrorActionPreference='Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
if (-not $GameManagedDir) { $GameManagedDir = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) "Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/Managed" }
$GameManagedDir = (Resolve-Path -LiteralPath $GameManagedDir).Path
$cases = @('single-terrias','single-auratools','dual','dual-reverse','reload','host-reject','versions','incompatible','restart','native-tables','native-latched','failed-highest','subset-after-update','subset-higher-changed','subset-native-dependent','subset-module-dependent','subset-tampered','subset-native-table-changed','subset-strict-existing','damaged-auratools','damaged-terrias','runtime','packaging')
if (-not $Scenario) { $Scenario = $cases }
foreach ($name in $Scenario) { if ($name -notin $cases) { throw "Unknown scenario $name" } }
$testRoot = [IO.Directory]::CreateDirectory((Join-Path $root ('build/verification/startup/' + [Guid]::NewGuid().ToString('N')))).FullName
$cache = [IO.Directory]::CreateDirectory((Join-Path $root 'build/.nuget/local-feed')).FullName
$settings = @{
    TEMP=(Join-Path $root 'build/.tmp'); TMP=(Join-Path $root 'build/.tmp')
    DOTNET_CLI_HOME=(Join-Path $root 'build/.dotnet'); NUGET_PACKAGES=(Join-Path $root 'build/.nuget/packages')
    MONO_PATH=$GameManagedDir
}
$old = @{}
$results = [Collections.Generic.List[object]]::new()
function Build-Fixture([string]$Project, [string]$Config, [string[]]$Properties) {
    & $DotNet build (Join-Path $root $Project) --configuration $Config --source $cache --nologo --disable-build-servers "-p:GameManagedDir=$GameManagedDir" '-p:NuGetAudit=false' @Properties
    if ($LASTEXITCODE -ne 0) { throw "Fixture build failed ($LASTEXITCODE): $Project" }
}
try {
    foreach($key in $settings.Keys) {
        $old[$key] = [Environment]::GetEnvironmentVariable($key,'Process')
        [Environment]::SetEnvironmentVariable($key,$settings[$key],'Process')
    }
    Build-Fixture 'src/tests/Functional/Startup/Aura.Stage01.Tests.csproj' $Configuration @()
    $versionCases = @('versions','incompatible','restart','failed-highest','damaged-auratools','damaged-terrias','subset-after-update','subset-higher-changed','subset-native-dependent','subset-module-dependent','subset-tampered','subset-native-table-changed','subset-strict-existing')
    $needsVersion = @($Scenario | Where-Object {$_ -in $versionCases}).Count -gt 0
    if ($needsVersion) {
        $baseVersion=[Reflection.AssemblyName]::GetAssemblyName((Join-Path $root 'dist/Terrias/Runtime/Aura.Core.dll')).Version
        $higherVersion=[Version]::new($baseVersion.Major,$baseVersion.Minor,$baseVersion.Build+1)
        Build-Fixture 'src/Core/Aura.Core.csproj' 'Stage01VersionFixture' @("-p:AssemblyVersion=$higherVersion.0","-p:FileVersion=$higherVersion.0","-p:Version=$higherVersion")
    }
    $runner = Join-Path $root "build/bin/Aura.Stage01.Tests/$Configuration/netstandard2.1/Aura.Stage01.Tests.dll"
    foreach ($test in $Scenario) {
        $sandbox = [IO.Directory]::CreateDirectory((Join-Path $testRoot $test)).FullName
        foreach($product in 'Terrias','AuraTools'){Copy-Item -LiteralPath (Join-Path $root "dist/$product") -Destination $sandbox -Recurse}
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $success = $false
        $evidence = Join-Path $sandbox 'result.log'
        try {
            if($test -eq 'packaging') {
                & (Join-Path $root 'src/tests/Packaging/Test-PackageRepair.ps1') -FixtureRoot $sandbox -GameManagedDir $GameManagedDir -DotNet $DotNet *> $evidence
                & (Join-Path $root 'src/tests/Packaging/Test-Stage01Packages.ps1') -FixtureRoot $sandbox -GameManagedDir $GameManagedDir -DotNet $DotNet *>> $evidence
            } else {
                if($test -in $versionCases) {
                    $higher=[IO.Directory]::CreateDirectory((Join-Path $sandbox 'Higher')).FullName
                    foreach($name in 'Aura.Core.Api','Aura.Foundation','Aura.Core'){
                        Copy-Item -LiteralPath (Join-Path $root "build/bin/$name/Stage01VersionFixture/netstandard2.1/$name.dll") -Destination $higher
                    }
                }
                & $Mono $runner $test $sandbox *> $evidence
                if($LASTEXITCODE -ne 0){throw "Mono exit $LASTEXITCODE"}
                if ($test -eq 'native-latched') {
                    & $Mono $runner 'native-reopened' $sandbox *>> $evidence
                    if($LASTEXITCODE -ne 0){throw "Reopened Mono exit $LASTEXITCODE"}
                }
            }
            $success = $true
        } catch {
            Add-Content -LiteralPath $evidence -Value $_.Exception.Message
        }
        $results.Add([pscustomobject]@{scenario=$test; passed=$success; elapsedMs=$watch.ElapsedMilliseconds; log=$evidence})
        Write-Output "$test -> $success ($evidence)"
        if(-not $success){Get-Content -LiteralPath $evidence -Tail 12}
    }
    $report = Join-Path $testRoot 'results.json'
    $results | ConvertTo-Json -Depth 6 -AsArray | Set-Content -LiteralPath $report -Encoding utf8NoBOM
    if(@($results | Where-Object {-not $_.passed}).Count){throw "Startup checks failed; see $report"}
    Write-Output "All $($results.Count) checks passed. $report"
} finally {
    foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key,$old[$key],'Process') }
}
