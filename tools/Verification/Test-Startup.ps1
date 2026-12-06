[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')][string]$Configuration = 'Debug',
    [string]$DotNet = 'D:/ThirdLibrary/dotnet/8.0.428/dotnet.exe',
    [string]$Mono = (Join-Path $PSScriptRoot 'Invoke-UnityMono.ps1'),
    [string]$GameManagedDir,
    [ValidateNotNullOrEmpty()][string[]]$Scenario
)
$ErrorActionPreference='Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
if (-not $GameManagedDir) { $GameManagedDir = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) "Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/Managed" }
$GameManagedDir = (Resolve-Path -LiteralPath $GameManagedDir).Path
$cases = @('original-handshake','single-terrias','single-auratools','dual','dual-reverse','reload','host-reject','versions','incompatible','restart','native-tables','native-latched','failed-highest','subset-after-update','subset-higher-changed','subset-native-dependent','subset-module-dependent','subset-tampered','subset-native-table-changed','subset-strict-existing','damaged-auratools','damaged-terrias','missing-resource','runtime','packaging')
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
function New-ModuleTemplate([string]$Product, [string]$Compiler) {
    # Full product startup needs Unity. Preserve the genuine Entry, shared images, module IDs,
    # dependencies, capability lists and every resource. Replace only the business implementations.
    $original = Join-Path $root "dist/$Product"
    $template = [IO.Directory]::CreateDirectory((Join-Path $testRoot "fixtures/$Product")).FullName
    $manifest = Get-Content -LiteralPath (Join-Path $original 'CorePackage.json') -Raw | ConvertFrom-Json -AsHashtable
    $productRows = @($manifest.files | Where-Object role -ceq 'product')
    if ($productRows.Count -ne 1 -or @($manifest.modules | Where-Object id -ceq 'Runtime').Count -ne 1) {
        throw "Expected an unambiguous runtime assembly and Runtime module for $Product"
    }
    $image = $productRows[0]
    $output = Join-Path $template "$Product.Runtime.dll"
    $references = @(
        ('/reference:' + (Join-Path $GameManagedDir 'mscorlib.dll'))
        ('/reference:' + (Join-Path $GameManagedDir 'netstandard.dll'))
        ('/reference:' + (Join-Path $original 'Runtime/Aura.Core.Api.dll'))
    )
    & $DotNet $Compiler /noconfig /nologo /nostdlib+ /deterministic+ /target:library "/out:$output" @references (Join-Path $root 'src/tests/Packaging/StartupRuntimeFixture.cs')
    if ($LASTEXITCODE -ne 0) { throw "Failed to build startup module fixture for $Product" }
    foreach ($module in $manifest.modules) {
        if ($module.assembly -cne $image.path) { throw "Unexpected product assembly for $Product/$($module.id)" }
        $module.entryType = 'Stage01PackageFixtures.StartupModule'
    }
    $image.size = (Get-Item -LiteralPath $output).Length
    $image.sha256 = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText((Join-Path $template 'CorePackage.json'), ($manifest | ConvertTo-Json -Depth 24))
    Write-Output "Prepared $Product lifecycle fixture for $($manifest.modules.Count) original module declarations."
}
try {
    foreach($key in $settings.Keys) {
        $old[$key] = [Environment]::GetEnvironmentVariable($key,'Process')
        [Environment]::SetEnvironmentVariable($key,$settings[$key],'Process')
    }
    Build-Fixture 'src/tests/Functional/Startup/Aura.Stage01.Tests.csproj' $Configuration @()
    $originalCases = @('packaging','original-handshake')
    $needsModules = @($Scenario | Where-Object { $_ -notin $originalCases }).Count -gt 0
    if ($needsModules) {
        $sdk = & (Join-Path $PSScriptRoot 'Get-VerificationSdk.ps1') -DotNet $DotNet
        $compiler = Join-Path $sdk.Directory 'Roslyn/bincore/csc.dll'
    }
    foreach ($product in 'Terrias','AuraTools') {
        & (Join-Path $PSScriptRoot 'Test-ModPackage.ps1') -PackageRoot (Join-Path $root "dist/$product") -GameManagedDir $GameManagedDir -DotNet $DotNet
        if ($needsModules) { New-ModuleTemplate $product $compiler }
    }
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
        foreach ($product in 'Terrias','AuraTools') {
            Copy-Item -LiteralPath (Join-Path $root "dist/$product") -Destination $sandbox -Recurse
            if ($test -notin $originalCases) {
                $template = Join-Path $testRoot "fixtures/$product"
                Copy-Item -LiteralPath (Join-Path $template 'CorePackage.json') -Destination (Join-Path $sandbox "$product/CorePackage.json") -Force
                Copy-Item -LiteralPath (Join-Path $template "$product.Runtime.dll") -Destination (Join-Path $sandbox "$product/Runtime/$product.Runtime.dll") -Force
            }
        }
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
                & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $runner $test $sandbox *> $evidence
                if($LASTEXITCODE -ne 0){throw "Mono exit $LASTEXITCODE"}
                if ($test -eq 'native-latched') {
                    & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $runner 'native-reopened' $sandbox *>> $evidence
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
