[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')][string]$Configuration='Release',
    [string]$DotNet='D:/ThirdLibrary/dotnet/8.0.428/dotnet.exe',
    [string]$Mono=(Join-Path $PSScriptRoot 'Invoke-UnityMono.ps1'),
    [string]$GameManagedDir,
    [ValidateSet('content','settings','views-and-input','packages','packages-reverse')][ValidateNotNullOrEmpty()][string[]]$Scenario=@('content','settings','views-and-input','packages','packages-reverse')
)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
if(-not $GameManagedDir){$GameManagedDir=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) "Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/Managed"}
$run=[IO.Directory]::CreateDirectory((Join-Path $repo ('build/verification/stage03/'+[guid]::NewGuid().ToString('N')))).FullName
$saved=@{}
$settings=@{TEMP=(Join-Path $repo 'build/.tmp');TMP=(Join-Path $repo 'build/.tmp');DOTNET_CLI_HOME=(Join-Path $repo 'build/.dotnet');NUGET_PACKAGES=(Join-Path $repo 'build/.nuget/packages');MONO_PATH=$GameManagedDir}
try{
    foreach($key in $settings.Keys){$saved[$key]=[Environment]::GetEnvironmentVariable($key,'Process');[Environment]::SetEnvironmentVariable($key,$settings[$key],'Process')}
    & $DotNet build (Join-Path $repo 'src/tests/Functional/Stage03/Aura.Stage03.Tests.csproj') -c $Configuration --source (Join-Path $repo 'build/.nuget/local-feed') --nologo --disable-build-servers "-p:GameManagedDir=$GameManagedDir" '-p:NuGetAudit=false'
    if($LASTEXITCODE -ne 0){throw 'Stage 03 tests did not build.'}
    $runner=Join-Path $repo "build/bin/Aura.Stage03.Tests/$Configuration/netstandard2.1/Aura.Stage03.Tests.dll"
    $atlas=Join-Path $run 'reference-packages'
    if('packages' -in $Scenario -or 'packages-reverse' -in $Scenario){
        & (Join-Path $repo 'src/tests/Fixtures/Stage03Content/Build-AtlasPackages.ps1') -OutputRoot $atlas -Configuration $Configuration -GameManagedDir $GameManagedDir
    }
    $results=@(foreach($test in $Scenario){
        $fixture=[IO.Directory]::CreateDirectory((Join-Path $run $test)).FullName
        if($test.StartsWith('packages')){
            foreach($name in 'Terrias','AuraTools'){Copy-Item -LiteralPath (Join-Path $repo "dist/$name") -Destination $fixture -Recurse}
            foreach($name in 'AtlasA','AtlasB'){Copy-Item -LiteralPath (Join-Path $atlas $name) -Destination $fixture -Recurse}
        }
        $log=Join-Path $run "$test.log"
        & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $runner $test $fixture *> $log
        $code=$LASTEXITCODE
        if($code -ne 0){Get-Content -LiteralPath $log -Tail 8 | Out-Host}
        Write-Host "$test -> $($code -eq 0) ($log)"
        [pscustomobject]@{scenario=$test;passed=($code -eq 0);log=$log}
    })
    $results|ConvertTo-Json -AsArray|Set-Content -LiteralPath (Join-Path $run 'results.json') -Encoding utf8NoBOM
    if(@($results|Where-Object {!$_.passed}).Count){throw "Stage 03 checks failed. $run"}
    Write-Output "All $($results.Count) checks passed. $run"
} finally {
    foreach($key in $saved.Keys){[Environment]::SetEnvironmentVariable($key,$saved[$key],'Process')}
}
