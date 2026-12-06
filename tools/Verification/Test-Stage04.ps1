[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')][string]$Configuration='Release',
    [ValidateSet('workshop-install','actions','consistency')][ValidateNotNullOrEmpty()][string[]]$Scenario=@('workshop-install','actions','consistency'),
    [string]$DotNet='D:/ThirdLibrary/dotnet/8.0.428/dotnet.exe',
    [string]$Mono=(Join-Path $PSScriptRoot 'Invoke-UnityMono.ps1'),
    [string]$GameManagedDir
)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
if(!$GameManagedDir){$GameManagedDir=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) "Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/Managed"}
$run=[IO.Directory]::CreateDirectory((Join-Path $repo ('build/verification/stage04/'+[guid]::NewGuid().ToString('N')))).FullName
$saved=@{}
$environment=@{TEMP=(Join-Path $repo 'build/.tmp');TMP=(Join-Path $repo 'build/.tmp');DOTNET_CLI_HOME=(Join-Path $repo 'build/.dotnet');NUGET_PACKAGES=(Join-Path $repo 'build/.nuget/packages');MONO_PATH=$GameManagedDir}
try{
    foreach($key in $environment.Keys){$saved[$key]=[Environment]::GetEnvironmentVariable($key,'Process');[Environment]::SetEnvironmentVariable($key,$environment[$key],'Process')}
    & $DotNet build (Join-Path $repo 'src/tests/Functional/Stage04/Aura.Stage04.Tests.csproj') -c $Configuration --source (Join-Path $repo 'build/.nuget/local-feed') --nologo --disable-build-servers "-p:GameManagedDir=$GameManagedDir" '-p:NuGetAudit=false'
    if($LASTEXITCODE){throw 'Stage 04 tests did not build.'}
    $assembly=Join-Path $repo "build/bin/Aura.Stage04.Tests/$Configuration/netstandard2.1/Aura.Stage04.Tests.dll"
    $results=@(foreach($test in $Scenario){
        $log=Join-Path $run "$test.log"
        & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $assembly $test (Join-Path $run $test) (Join-Path $repo 'dist/Terrias') *> $log
        $code=$LASTEXITCODE
        if($test -eq 'workshop-install' -and $code -eq 0){
            $recovery=Join-Path $run 'separate-processes'
            & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $assembly workshop-before $recovery (Join-Path $repo 'dist/Terrias') *> (Join-Path $run 'workshop-before.log')
            if($LASTEXITCODE -ne 86){$code=1}
            else{
                & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $assembly workshop-reopen $recovery (Join-Path $repo 'dist/Terrias') *> (Join-Path $run 'workshop-reopen.log')
                $code=$LASTEXITCODE
                if($code -eq 0){
                    $fresh=Join-Path $run 'new-install'
                    & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $assembly workshop-before-new $fresh (Join-Path $repo 'dist/Terrias') *> (Join-Path $run 'workshop-before-new.log')
                    if($LASTEXITCODE -ne 86){$code=1}
                    else{
                        & (Join-Path $PSScriptRoot 'Invoke-VerificationCase.ps1') $Mono $assembly workshop-reopen-new $fresh (Join-Path $repo 'dist/Terrias') *> (Join-Path $run 'workshop-reopen-new.log')
                        $code=$LASTEXITCODE
                    }
                }
            }
        }
        if($code){Get-Content -LiteralPath $log -Tail 8 | Out-Host}
        Write-Host "$test -> $($code -eq 0)"
        [pscustomobject]@{scenario=$test;passed=($code -eq 0);log=$log}
    })
    $results|ConvertTo-Json -AsArray|Set-Content (Join-Path $run 'results.json') -Encoding utf8NoBOM
    if(@($results|Where-Object {!$_.passed}).Count){throw "Stage 04 checks failed: $run"}
    "Passed $($results.Count) stage 04 checks. $run"
}finally{foreach($key in $saved.Keys){[Environment]::SetEnvironmentVariable($key,$saved[$key],'Process')}}
