[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')][string]$Configuration = 'Release',
    [string]$DotNet = 'D:/ThirdLibrary/dotnet/8.0.428/dotnet.exe',
    [string]$Mono = (Join-Path $PSScriptRoot 'Invoke-UnityMono.ps1'),
    [string]$GameManagedDir,
    [ValidateNotNullOrEmpty()][string[]]$Scenario = @('state-and-scopes','random','registration','transactions','interrupt','recover','provider','provider-reverse','legacy-provider')
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
if (-not $GameManagedDir) {
    $GameManagedDir = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) "Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/Managed"
}
$run = [IO.Directory]::CreateDirectory((Join-Path $repo ("build/verification/stage02/" + [guid]::NewGuid().ToString('N')))).FullName
$results = [Collections.Generic.List[object]]::new()
$settings = @{
    DOTNET_CLI_HOME = (Join-Path $repo 'build/.dotnet'); NUGET_PACKAGES = (Join-Path $repo 'build/.nuget/packages')
    TEMP = (Join-Path $repo 'build/.tmp'); TMP = (Join-Path $repo 'build/.tmp'); MONO_PATH = $GameManagedDir
}
$previous = @{}
try {
    foreach ($key in $settings.Keys) {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key,'Process')
        [Environment]::SetEnvironmentVariable($key,$settings[$key],'Process')
    }
    & $DotNet build (Join-Path $repo 'src/tests/Functional/Stage02/Aura.Stage02.Tests.csproj') --configuration $Configuration --source (Join-Path $repo 'build/.nuget/local-feed') --nologo --disable-build-servers "-p:GameManagedDir=$GameManagedDir" '-p:NuGetAudit=false'
    if ($LASTEXITCODE -ne 0) { throw 'Stage 02 contract suite did not build.' }
    $runner = Join-Path $repo "build/bin/Aura.Stage02.Tests/$Configuration/netstandard2.1/Aura.Stage02.Tests.dll"
    $providerRoot = Join-Path $run 'reference-packages'
    if ('provider' -in $Scenario -or 'provider-reverse' -in $Scenario) {
        & (Join-Path $repo 'src/tests/Fixtures/Stage02Provider/Build-ProviderPackages.ps1') -OutputRoot $providerRoot -Configuration $Configuration
    }
    foreach ($test in $Scenario) {
        $fixtureName = if ($test -in 'interrupt','recover') { 'recovery-pair' } else { $test }
        $fixture = [IO.Directory]::CreateDirectory((Join-Path $run $fixtureName)).FullName
        if ($test -in 'provider','provider-reverse') {
            foreach ($name in 'Terrias','AuraTools') { Copy-Item -LiteralPath (Join-Path $repo "dist/$name") -Destination $fixture -Recurse }
            foreach ($name in 'StudyLedger','StudyObserver') { Copy-Item -LiteralPath (Join-Path $providerRoot $name) -Destination $fixture -Recurse }
        }
        if ($test -eq 'legacy-provider') {
            $oldProduct = Join-Path $repo 'build/verification/phase01-handtest/Terrias'
            if (-not (Test-Path -LiteralPath (Join-Path $oldProduct 'Runtime/Terrias.Runtime.dll'))) {
                $archive = Join-Path $run 'phase01.zip'
                & git -C $repo archive --format=zip --output=$archive d0c6996a -- Directory.Build.props AuraMods.sln src tools
                if ($LASTEXITCODE -ne 0) { throw 'Could not read the committed stage 01 sources.' }
                $oldProject = Join-Path $run 'phase01'
                Expand-Archive -LiteralPath $archive -DestinationPath $oldProject
                & (Join-Path $oldProject 'tools/Build/Build.ps1') -Configuration Release -DotNet $DotNet -GameManagedDir $GameManagedDir
                $oldProduct = Join-Path $oldProject 'dist/Terrias'
            }
            Copy-Item -LiteralPath $oldProduct -Destination $fixture -Recurse
            Copy-Item -LiteralPath (Join-Path $repo 'dist/AuraTools') -Destination $fixture -Recurse
        }
        $log = Join-Path $run "$test.log"
        & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $runner $test $fixture *> $log
        $code = $LASTEXITCODE
        $expected = if ($test -eq 'interrupt') { 73 } else { 0 }
        $passed = $code -eq $expected
        $results.Add([pscustomobject]@{scenario=$test; passed=$passed; exitCode=$code; log=$log})
        Write-Output "$test -> $passed ($code)"
        if (-not $passed) { Get-Content -LiteralPath $log -Tail 10 }
    }
    $results | ConvertTo-Json -AsArray | Set-Content -LiteralPath (Join-Path $run 'results.json') -Encoding utf8NoBOM
    if (@($results | Where-Object { -not $_.passed }).Count) { throw "Stage 02 checks failed, see $run" }
    Write-Output "All $($results.Count) stage 02 checks passed. $run"
} finally {
    foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key,$previous[$key],'Process') }
}
