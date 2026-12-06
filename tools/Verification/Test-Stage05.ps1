[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [ValidateSet('rewards', 'rewards-recovery', 'shop', 'inventory', 'inventory-recovery')][ValidateNotNullOrEmpty()][string[]]$Scenario = @('rewards','rewards-recovery','shop','inventory','inventory-recovery'),
    [string]$DotNet = 'D:/ThirdLibrary/dotnet/8.0.428/dotnet.exe',
    [string]$Mono = (Join-Path $PSScriptRoot 'Invoke-UnityMono.ps1'),
    [string]$GameManagedDir
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
if (!$GameManagedDir) {
    $GameManagedDir = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) "Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/Managed"
}
$run = [IO.Directory]::CreateDirectory((Join-Path $repo ('build/verification/stage05/' + [guid]::NewGuid().ToString('N')))).FullName
$envs = @{ TEMP=(Join-Path $repo 'build/.tmp'); TMP=(Join-Path $repo 'build/.tmp'); DOTNET_CLI_HOME=(Join-Path $repo 'build/.dotnet'); NUGET_PACKAGES=(Join-Path $repo 'build/.nuget/packages'); MONO_PATH=$GameManagedDir }
$saved = @{}
try {
    foreach ($k in $envs.Keys) {
        $saved[$k] = [Environment]::GetEnvironmentVariable($k, 'Process')
        [Environment]::SetEnvironmentVariable($k, $envs[$k], 'Process')
    }
    & $DotNet build (Join-Path $repo 'src/tests/Functional/Stage05/Aura.Stage05.Tests.csproj') -c $Configuration --source (Join-Path $repo 'build/.nuget/local-feed') --nologo --disable-build-servers "-p:GameManagedDir=$GameManagedDir" '-p:NuGetAudit=false'
    if ($LASTEXITCODE) { throw 'Stage 05 tests did not build.' }
    $assembly = Join-Path $repo "build/bin/Aura.Stage05.Tests/$Configuration/netstandard2.1/Aura.Stage05.Tests.dll"
    $results = @(foreach ($group in $Scenario) {
        $log = Join-Path $run "$group.log"
        $state = Join-Path $run $group
        if ($group -eq 'inventory-recovery') {
            & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $assembly inventory-interrupt $state *> $log
            $code = $LASTEXITCODE
            if ($code -eq 86) {
                & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $assembly inventory-reopen $state *>> $log
                $code = $LASTEXITCODE
            } else { $code = 1 }
        } elseif ($group -eq 'rewards-recovery') {
            & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $assembly rewards-interrupt $state *> $log
            $code = $LASTEXITCODE
            if ($code -eq 0) {
                & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $assembly rewards-reopen $state *>> $log
                $code = $LASTEXITCODE
            }
        } else {
            & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $assembly $group $state *> $log
            $code = $LASTEXITCODE
        }
        if ($code) { Get-Content -LiteralPath $log -Tail 12 | Out-Host }
        Write-Host "$group -> $($code -eq 0)"
        [pscustomobject]@{ scenario=$group; passed=($code -eq 0); log=$log }
    })
    $results | ConvertTo-Json -AsArray | Set-Content -LiteralPath (Join-Path $run 'results.json') -Encoding utf8NoBOM
    if (@($results | Where-Object { !$_.passed }).Count) { throw "Stage 05 checks failed in $run" }
    "Passed $($results.Count) stage 05 groups. $run"
} finally {
    foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k], 'Process') }
}
