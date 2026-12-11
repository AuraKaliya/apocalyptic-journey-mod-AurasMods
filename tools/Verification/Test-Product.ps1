[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')][string]$Configuration='Release',
    [ValidateSet('workshop','legacy-workshop','wallets','records','diagnostics')][ValidateNotNullOrEmpty()][string[]]$Scenario=@('workshop','legacy-workshop','wallets','records','diagnostics'),
    [string]$DotNet='D:/ThirdLibrary/dotnet/8.0.428/dotnet.exe',
    [string]$Mono=(Join-Path $PSScriptRoot 'Invoke-UnityMono.ps1'),
    [string]$GameManagedDir
)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
if (!$GameManagedDir) { $GameManagedDir=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) "Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/Managed" }
# Unity Mono 对深层回放原件的绝对路径有长度限制。
$run=[IO.Directory]::CreateDirectory((Join-Path $repo ('build/v/prod-'+[guid]::NewGuid().ToString('N').Substring(0,12)))).FullName
$envs=@{ TEMP=(Join-Path $repo 'build/.tmp'); TMP=(Join-Path $repo 'build/.tmp'); DOTNET_CLI_HOME=(Join-Path $repo 'build/.dotnet'); NUGET_PACKAGES=(Join-Path $repo 'build/.nuget/packages'); MONO_PATH=$GameManagedDir }
$saved=@{}
Push-Location -LiteralPath $repo
try {
    foreach ($key in $envs.Keys) { $saved[$key]=[Environment]::GetEnvironmentVariable($key,'Process'); [Environment]::SetEnvironmentVariable($key,$envs[$key],'Process') }
    & $DotNet build (Join-Path $repo 'src/tests/Functional/Product/Aura.Product.Tests.csproj') -c $Configuration --source (Join-Path $repo 'build/.nuget/local-feed') --nologo --disable-build-servers "-p:GameManagedDir=$GameManagedDir" '-p:NuGetAudit=false'
    if ($LASTEXITCODE) { throw 'Product tests did not build.' }
    $assembly=Join-Path $repo "build/bin/Aura.Product.Tests/$Configuration/netstandard2.1/Aura.Product.Tests.dll"
    $results=@(foreach ($scenarioName in $Scenario) {
        $log=Join-Path $run "$scenarioName.log"
        & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $assembly $scenarioName (Join-Path $run $scenarioName) *> $log
        $passed=$LASTEXITCODE -eq 0
        if (!$passed) { Get-Content -LiteralPath $log -Tail 12 | Out-Host }
        Write-Host "$scenarioName -> $passed"
        [pscustomobject]@{scenario=$scenarioName;passed=$passed;log=$log}
    })
    $results | ConvertTo-Json -AsArray | Set-Content -LiteralPath (Join-Path $run 'results.json') -Encoding utf8NoBOM
    if (@($results|Where-Object {!$_.passed}).Count) { throw "Product checks failed in $run" }
    "Passed $($results.Count) product groups. $run"
} finally {
    Pop-Location
    foreach ($key in $saved.Keys) { [Environment]::SetEnvironmentVariable($key,$saved[$key],'Process') }
}
