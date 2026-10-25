param(
    [Parameter(Mandatory)][string]$GameDataDirectory,
    [string]$OutputDirectory = '',
    [string]$Configuration = 'Release',
    [string]$UnityPath = 'D:/UnityFile/6000.0.46f1/Editor/Unity.exe',
    [ValidateSet('all','automated','game')][string]$Phase = 'all',
    [string[]]$Scenario = @(),
    [string]$HistoricalRecordDirectory = '',
    [switch]$SkipBuild,
    [switch]$List
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $PSScriptRoot 'modules/AuraAcceptanceCatalog.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'modules/AuraGameAcceptance.psm1') -Force
$catalog = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'acceptance-catalog.json') -Raw | ConvertFrom-Json
$checks = @($catalog.checks | Where-Object {
    $_.kind -in @('script','dotnet') -and $_.id -notin @('build','network','rpc-authority')
})
$scenarios = @(Get-Content -LiteralPath (Join-Path $PSScriptRoot 'game-acceptance-scenarios.json') -Raw | ConvertFrom-Json).scenarios
$scenarios = @($scenarios | Where-Object { 'parallelPeers' -notin $_.PSObject.Properties.Name })
if ($Scenario.Count) {
    foreach ($id in $Scenario) { if ($id -notin $scenarios.id) { throw "Unknown real-game scenario: $id" } }
    $scenarios = @($scenarios | Where-Object { $_.id -in $Scenario })
}
if ($List) {
    if ($Phase -ne 'game') { $checks | Select-Object id,layer,why | Format-Table -Wrap }
    if ($Phase -ne 'automated') { $scenarios | Select-Object id,why | Format-Table -Wrap }
    return
}
if (-not $OutputDirectory) {
    $chinaTime = [TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTime]::UtcNow, 'China Standard Time')
    $OutputDirectory = Join-Path $repo ('output/singleplayer-acceptance/' + $chinaTime.ToString('yyyyMMdd-HHmmss'))
}
$output = [IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($output) | Out-Null
$results = [Collections.Generic.List[object]]::new()
$pwsh = (Get-Command pwsh -ErrorAction Stop).Source
$started = [DateTime]::UtcNow
function Save-SinglePlayerReport([bool]$Completed) {
    $report = [ordered]@{
        schemaVersion = 1; scope = 'singleplayer'; phase = $Phase; completed = $Completed
        startedUtc = $started.ToString('O'); updatedUtc = [DateTime]::UtcNow.ToString('O')
        gameData = $GameDataDirectory; checks = $results.ToArray()
        excluded = @('two-peer-authority','network','rpc-authority','mod-sync-operation','remote-lobby-operation','long-running-training','prototype-archive')
        status = $(if (-not $Completed) { 'running' } elseif (@($results | Where-Object status -ne 'passed').Count) { 'failed' } else { 'executed-checks-passed' })
        limitation = 'This receipt describes executed checks only. Feature and branch coverage must be read from individual real-game reports; component evidence does not imply a complete campaign.'
    }
    $report | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $output ('report-' + $Phase + '.json')) -Encoding UTF8
}
function Run-Check([string]$Id,[string]$Layer,[string]$Executable,[string[]]$Arguments) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $entry = [ordered]@{ id=$Id; layer=$Layer; status='running'; startedUtc=[DateTime]::UtcNow.ToString('O'); elapsedSeconds=0; log=($Id+'.log'); message='' }
    Write-Host "[$($results.Count + 1)] $Id"
    try {
        & $Executable @Arguments *>&1 | Tee-Object -FilePath (Join-Path $output $entry.log) | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "Check exited with code $LASTEXITCODE" }
        $entry.status = 'passed'
    } catch { $entry.status = 'failed'; $entry.message = $_.Exception.Message; Write-Warning "$Id : $($entry.message)" }
    $timer.Stop(); $entry.elapsedSeconds = [Math]::Round($timer.Elapsed.TotalSeconds,3)
    $results.Add([pscustomobject]$entry); Save-SinglePlayerReport $false
}
Save-SinglePlayerReport $false
if (-not $SkipBuild) {
    Run-Check 'build' 'build' $pwsh @('-NoProfile','-File',(Join-Path $PSScriptRoot 'Build-MainSharedConsumers.ps1'),'-Configuration',$Configuration)
    if ($results[-1].status -ne 'passed') { Save-SinglePlayerReport $true; throw 'Product build failed; no real-game tests started.' }
}
Copy-Item -LiteralPath (Join-Path $repo "artifacts/shared-release/$Configuration/shared-package-manifest.json") -Destination (Join-Path $output 'tested-package-manifest.json') -Force
if ($Phase -ne 'game') {
    foreach ($check in $checks) {
        if ($check.kind -eq 'dotnet') {
            Run-Check $check.id $check.layer (Get-Command dotnet).Source @('run','--project',(Join-Path $repo $check.path),'-c',$Configuration)
        } else {
            $arguments = @('-NoProfile','-File',(Join-Path $repo $check.path))
            if ((Get-Command (Join-Path $repo $check.path)).Parameters.ContainsKey('Configuration')) { $arguments += @('-Configuration',$Configuration) }
            $arguments += @(Convert-AuraAcceptanceArguments $check.arguments @{'$UnityPath'=$UnityPath;'$GameDataDirectory'=$GameDataDirectory})
            Run-Check $check.id $check.layer $pwsh $arguments
        }
    }
}
if ($Phase -ne 'automated') {
    $probeProjects=@($scenarios.project|Sort-Object -Unique)
    $probeInputs=@(Get-AuraGameProbeInputs $repo $probeProjects)
    $probeInputs|ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $output 'batch-probe-inputs.json') -Encoding UTF8
    $probeSignature=$probeInputs|ConvertTo-Json -Depth 4 -Compress
    foreach ($case in $scenarios) {
        if((@(Get-AuraGameProbeInputs $repo $probeProjects)|ConvertTo-Json -Depth 4 -Compress) -ne $probeSignature){
            Save-SinglePlayerReport $false
            throw 'Probe inputs changed during the batch; preserve its evidence and restart against frozen inputs.'
        }
        $caseArguments=@('-NoProfile','-File',(Join-Path $PSScriptRoot 'Test-AuraGame.ps1'),'-GameDataDirectory',$GameDataDirectory,'-Configuration',$Configuration,'-Scenario',$case.id,'-Scope','singleplayer','-OutputDirectory',(Join-Path $output ('game-'+$case.id)))
        if($case.id -eq 'replay-legacy'){$caseArguments+=@('-HistoricalRecordDirectory',$HistoricalRecordDirectory)}
        Run-Check ('game-'+$case.id) 'game' $pwsh $caseArguments
    }
}
Save-SinglePlayerReport $true
if (@($results | Where-Object status -ne 'passed').Count) { throw "Single-player acceptance has failures: $output" }
Write-Host "Executed single-player checks passed: $output"
