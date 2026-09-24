param(
    [ValidateSet('fast','automated','game','comprehensive')][string]$Profile='comprehensive',
    [string[]]$CheckId=@(),
    [string]$GameDataDirectory='',
    [string]$UnityPath='D:/UnityFile/6000.0.46f1/Editor/Unity.exe',
    [string]$Configuration='Release',
    [string]$OutputDirectory='',
    [switch]$List
)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $PSScriptRoot 'modules/AuraAcceptanceCatalog.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'modules/AuraReleaseInputs.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'modules/SharedConsumerManifest.psm1') -Force
$plan=Get-AuraAcceptancePlan $repo (Join-Path $PSScriptRoot 'acceptance-catalog.json') $Profile $CheckId
if($List){$plan.Checks|Select-Object id,layer,why,@{n='Requires';e={$_.requires -join ','}}|Format-Table -Wrap;return}
if([string]::IsNullOrWhiteSpace($OutputDirectory)){$OutputDirectory=Join-Path $repo ('output/acceptance/'+(Get-Date -Format 'yyyyMMdd-HHmmss'))}
$output=[IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($output)|Out-Null
$results=New-Object 'System.Collections.Generic.List[object]';$statusById=@{}
$inputPath=Join-Path $output 'build-input.json'
$snapshot=New-AuraReleaseInputSnapshot $repo $inputPath
$started=[DateTime]::UtcNow
$manual=@($plan.Catalog.manual|ForEach-Object{[pscustomobject]@{id=$_.id;status='not-run';why=$_.why;requires=$_.requires;steps=$_.steps}})
$pwsh=(Get-Command pwsh -ErrorAction Stop).Source
function Save-Report([bool]$Completed){
    $report=[ordered]@{schemaVersion=1;profile=$Profile;startedUtc=$started.ToString('O');updatedUtc=[DateTime]::UtcNow.ToString('O');completed=$Completed;
        status=$(if($Completed){Get-AuraAcceptanceStatus $results.ToArray() $manual.Count}else{'running'});plannedChecks=@($plan.Checks.id);inputFingerprint=$snapshot.fingerprint;
        checks=$results.ToArray();manual=$manual;excluded=$plan.Catalog.excluded;gameData=$GameDataDirectory}
    $temporary=Join-Path $output 'report.pending.json';$path=Join-Path $output 'report.json'
    $report|ConvertTo-Json -Depth 14|Set-Content -LiteralPath $temporary -Encoding UTF8
    Move-Item -LiteralPath $temporary -Destination $path -Force
}
function Publish-Validated {
    $null=Assert-AuraReleaseInputSnapshot $repo $inputPath
    $assemblies=@(foreach($consumer in Get-SharedConsumers $repo -Classification product -DefaultOnly){
        $files=@(foreach($artifact in Get-SharedConsumerPackageArtifacts $repo $consumer $Configuration){[pscustomobject]@{target=$artifact.Target;sha256=(Get-FileHash -LiteralPath $artifact.Source).Hash}})
        [pscustomobject]@{id=$consumer.id;files=$files}
    })
    $receipt=Join-Path $output 'validation.json'
    [ordered]@{schemaVersion=2;success=$true;inputFingerprint=$snapshot.fingerprint;sharedSha256=(Get-FileHash -LiteralPath (Join-Path $repo "AuraSharedRuntime-Dev/bin/$Configuration/net472/Aura.Shared.dll")).Hash;
        completedUtc=[DateTime]::UtcNow.ToString('O');checks=$results.ToArray();assemblies=$assemblies;runtimeAcceptance='Actual-game checks run after publication; see report.json, including manual gaps.'}|
        ConvertTo-Json -Depth 12|Set-Content -LiteralPath $receipt -Encoding UTF8
    & (Join-Path $PSScriptRoot 'Publish-MainSharedConsumers.ps1') -Configuration $Configuration -InputSnapshotPath $inputPath -ValidationReceiptPath $receipt
    & (Join-Path $PSScriptRoot 'Test-SharedDllPackaging.ps1') -Configuration $Configuration
}
Save-Report $false
foreach($check in $plan.Checks){
    $entry=[ordered]@{id=$check.id;layer=$check.layer;why=$check.why;covers=$check.covers;status='running';startedUtc=[DateTime]::UtcNow.ToString('O');elapsedSeconds=0;log=($check.id+'.log');message=''}
    $timer=[Diagnostics.Stopwatch]::StartNew()
    $dependencies=@($check.requires|Where-Object {-not $statusById.ContainsKey($_) -or $statusById[$_] -ne 'passed'})
    if($dependencies.Count){$entry.status='blocked';$entry.message='Prerequisites did not pass: '+($dependencies -join ',')}
    else{
        Write-Host "[$($results.Count+1)/$($plan.Checks.Count)] $($check.id): $($check.why)"
        try{
            if($check.kind -eq 'internal'){Publish-Validated *>&1|Tee-Object -FilePath (Join-Path $output $entry.log)|Out-Host}
            else{
                $command=New-Object 'System.Collections.Generic.List[string]'
                $executable=$pwsh
                if($check.kind -eq 'dotnet'){$executable=(Get-Command dotnet).Source;foreach($value in @('run','--project',(Join-Path $repo $check.path),'-c',$Configuration)){$command.Add($value)}}
                elseif($check.kind -eq 'game'){
                    if([string]::IsNullOrWhiteSpace($GameDataDirectory)){throw 'A game installation is required; real-game acceptance cannot be substituted by fixtures.'}
                    foreach($value in @('-NoProfile','-File',(Join-Path $PSScriptRoot 'Test-AuraGame.ps1'),'-GameDataDirectory',$GameDataDirectory,'-Scenario',$check.path,'-Configuration',$Configuration,'-OutputDirectory',(Join-Path $output $check.id))){$command.Add($value)}
                }else{
                    foreach($value in @('-NoProfile','-File',(Join-Path $repo $check.path))){$command.Add($value)}
                    $scriptParameters=(Get-Command (Join-Path $repo $check.path)).Parameters
                    if($scriptParameters.ContainsKey('Configuration')){$command.Add('-Configuration');$command.Add($Configuration)}
                    foreach($argument in Convert-AuraAcceptanceArguments $check.arguments @{'$UnityPath'=$UnityPath;'$GameDataDirectory'=$GameDataDirectory}){$command.Add($argument)}
                    if($check.id -eq 'build'){$command.Add('-InputSnapshotPath');$command.Add($inputPath)}
                }
                & $executable @($command.ToArray()) *>&1|Tee-Object -FilePath (Join-Path $output $entry.log)|Out-Host
                if($LASTEXITCODE -ne 0){throw "Check process exited with code $LASTEXITCODE"}
            }
            $entry.status='passed'
        }catch{$entry.status='failed';$entry.message=$_.Exception.Message;Write-Warning "$($check.id): $($entry.message)"}
    }
    $timer.Stop();$entry.elapsedSeconds=[Math]::Round($timer.Elapsed.TotalSeconds,3)
    $results.Add([pscustomobject]$entry);$statusById[$check.id]=$entry.status;Save-Report $false
}
try {$null=Assert-AuraReleaseInputSnapshot $repo $inputPath}
catch {$results.Add([pscustomobject]@{id='input-consistency';status='failed';message=$_.Exception.Message})}
Save-Report $true
$latest=Join-Path $repo 'output/acceptance/latest.json'
[IO.Directory]::CreateDirectory((Split-Path -Parent $latest))|Out-Null
Copy-Item -LiteralPath (Join-Path $output 'report.json') -Destination $latest -Force
Write-Host "Acceptance report: $(Join-Path $output 'report.json')"
if(@($results|Where-Object status -ne 'passed').Count){throw 'Acceptance completed with failures or blocked checks; inspect the report.'}
Write-Host 'All selected automated checks passed. Manual coverage remains explicitly separate.'
