[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')][string]$Configuration='Release',
    [ValidateSet('nodes','events','modes','shared')][ValidateNotNullOrEmpty()][string[]]$Scenario=@('nodes','events','modes','shared'),
    [string]$DotNet='D:/ThirdLibrary/dotnet/8.0.428/dotnet.exe',
    [string]$Mono=(Join-Path $PSScriptRoot 'Invoke-UnityMono.ps1'),
    [string]$GameManagedDir
)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
if (!$GameManagedDir) { $GameManagedDir=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) "Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/Managed" }
$run=[IO.Directory]::CreateDirectory((Join-Path $repo ('build/verification/stage07/'+[guid]::NewGuid().ToString('N')))).FullName
$envs=@{ TEMP=(Join-Path $repo 'build/.tmp'); TMP=(Join-Path $repo 'build/.tmp'); DOTNET_CLI_HOME=(Join-Path $repo 'build/.dotnet'); NUGET_PACKAGES=(Join-Path $repo 'build/.nuget/packages'); MONO_PATH=$GameManagedDir }
$saved=@{}
try {
    foreach ($key in $envs.Keys) { $saved[$key]=[Environment]::GetEnvironmentVariable($key,'Process'); [Environment]::SetEnvironmentVariable($key,$envs[$key],'Process') }
    & $DotNet build (Join-Path $repo 'src/tests/Functional/Stage07/Aura.Stage07.Tests.csproj') -c $Configuration --source (Join-Path $repo 'build/.nuget/local-feed') --nologo --disable-build-servers "-p:GameManagedDir=$GameManagedDir" '-p:NuGetAudit=false'
    if ($LASTEXITCODE) { throw 'Stage 07 tests did not build.' }
    $assembly=Join-Path $repo "build/bin/Aura.Stage07.Tests/$Configuration/netstandard2.1/Aura.Stage07.Tests.dll"
    $results=@(foreach ($scenarioName in $Scenario) {
        $log=Join-Path $run "$scenarioName.log"
        & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $assembly $scenarioName (Join-Path $run $scenarioName) *> $log
        $passed=$LASTEXITCODE -eq 0
        if (!$passed) { Get-Content -LiteralPath $log -Tail 12 | Out-Host }
        Write-Host "$scenarioName -> $passed"
        [pscustomobject]@{scenario=$scenarioName;passed=$passed;log=$log}
    })
    $results | ConvertTo-Json -AsArray | Set-Content -LiteralPath (Join-Path $run 'results.json') -Encoding utf8NoBOM
    if (@($results|Where-Object {!$_.passed}).Count) { throw "Stage 07 checks failed in $run" }
    "Passed $($results.Count) stage 07 groups. $run"
} finally {
    foreach ($key in $saved.Keys) { [Environment]::SetEnvironmentVariable($key,$saved[$key],'Process') }
}
