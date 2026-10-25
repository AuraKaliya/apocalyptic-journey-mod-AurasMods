$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $PSScriptRoot 'modules/AuraGameFixtureLifecycle.psm1') -Force
$work=Join-Path $repo ('output/fixture-lifecycle/'+[Guid]::NewGuid().ToString('N'))
$root=Join-Path $work 'fixtures'
$source=Join-Path $work 'original/Game_Data'
$wer=Join-Path $work 'wer'
$unity=Join-Path $work 'unity'
foreach($dir in @($source,$wer,$unity)){[IO.Directory]::CreateDirectory($dir)|Out-Null}
$original=Join-Path $source 'original.bin';[IO.File]::WriteAllText($original,'original game sentinel')
$originalHash=(Get-FileHash -LiteralPath $original).Hash
$count=0
function Check([bool]$Condition,[string]$Message){if(-not $Condition){throw $Message};$script:count++}
function Reject([scriptblock]$Action,[string]$Pattern){
    $message='';try{& $Action|Out-Null}catch{$message=$_.Exception.Message}
    Check ($message -match $Pattern) "Expected '$Pattern', received '$message'"
}
function New-Case([string]$Name,[bool]$Auto=$true){
    $path=Join-Path $root ([Guid]::NewGuid().ToString('N').Substring(0,12))
    $report=Join-Path $work "reports/$Name"
    Initialize-AuraGameFixture $path $root $report $source $repo $Auto
    return @{Fixture=$path;FixtureRoot=$root;ReportDirectory=$report;GameDataDirectory=$source;CrashDumpRoot=$wer;UnityCrashRoot=$unity}
}
$case=New-Case 'success'
$data=Join-Path $case.Fixture 'Game_Data'
New-Item -ItemType HardLink -Path (Join-Path $data 'linked.bin') -Target $original|Out-Null
$logs=Join-Path $data 'ModsData/AuraShared/Logs/Tool';[IO.Directory]::CreateDirectory($logs)|Out-Null
[IO.File]::WriteAllText((Join-Path $logs 'test.log'),'preserved log')
[IO.File]::WriteAllText((Join-Path $case.ReportDirectory 'report.json'),'report evidence')
[IO.File]::WriteAllText((Join-Path $case.ReportDirectory 'screen.png'),'screenshot evidence')
$dump=Join-Path $wer "Witch's Apocalyptic Journey.exe.123.dmp"
[IO.File]::WriteAllBytes($dump,[Text.Encoding]::Unicode.GetBytes($case.Fixture+"\Witch's Apocalyptic Journey.exe"))
$unrelated=Join-Path $wer "Witch's Apocalyptic Journey.exe.456.dmp"
[IO.File]::WriteAllBytes($unrelated,[Text.Encoding]::Unicode.GetBytes('D:\UnrelatedGame\Witch.exe'))
$crash=Join-Path $unity 'Crash_owned';[IO.Directory]::CreateDirectory($crash)|Out-Null
[IO.File]::WriteAllText((Join-Path $crash 'player.log'),$case.Fixture.Replace('\','/')+'/Game_Data/Managed')
[IO.File]::WriteAllText((Join-Path $crash 'crash.dmp'),'owned crash')
$result=Remove-AuraGameFixture @case
Check ($result.status -eq 'removed' -and -not(Test-Path -LiteralPath $case.Fixture)) 'Owned fixture should be removed.'
Check ((Get-FileHash -LiteralPath $original).Hash -eq $originalHash) 'Deleting a fixture hard link must preserve original bytes.'
Check ((Get-Content -LiteralPath (Join-Path $case.ReportDirectory 'report.json') -Raw) -eq 'report evidence') 'Report must survive cleanup.'
Check ((Get-Content -LiteralPath (Join-Path $case.ReportDirectory 'screen.png') -Raw) -eq 'screenshot evidence') 'Screenshot must survive cleanup.'
Check (Test-Path -LiteralPath (Join-Path $case.ReportDirectory 'fixture-logs/Tool/test.log')) 'Product logs must be archived before removal.'
Check ((-not(Test-Path -LiteralPath $dump)) -and (-not(Test-Path -LiteralPath $crash)) -and (Test-Path -LiteralPath $unrelated)) 'Only attributed crash outputs may be removed.'
Check (Test-Path -LiteralPath (Join-Path $case.ReportDirectory 'crash-logs/Crash_owned.log')) 'Crash text log must survive dump cleanup.'
Check ((Remove-AuraGameFixture @case).status -eq 'already-removed') 'Repeated cleanup must be harmless.'

$keep=New-Case 'keep' $false
Check ((Remove-AuraGameFixture @keep -KeepFixture).status -eq 'retained' -and (Test-Path -LiteralPath $keep.Fixture)) 'Explicit debug retention must be honored.'
$failure=New-Case 'failed-setup'
try{throw 'controlled setup failure'}catch{}finally{$null=Remove-AuraGameFixture @failure}
Check (-not(Test-Path -LiteralPath $failure.Fixture)) 'Failure teardown must remove a partially populated fixture.'
$hostCase=New-Case 'host';$peerCase=New-Case 'peer'
$null=Remove-AuraGameFixture @hostCase;$null=Remove-AuraGameFixture @peerCase
Check ((-not(Test-Path -LiteralPath $hostCase.Fixture)) -and (-not(Test-Path -LiteralPath $peerCase.Fixture))) 'Host and peer must each be reclaimed.'

$bad=New-Case 'ownership'
$m=Get-Content -LiteralPath (Join-Path $bad.Fixture 'acceptance-fixture.json') -Raw|ConvertFrom-Json
$m.gameData=$source;$m|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $bad.Fixture 'acceptance-fixture.json')
Reject {Remove-AuraGameFixture @bad} 'ownership'
Check (Test-Path -LiteralPath $original) 'Mismatched markers must not delete a protected source.'
$m.gameData=Join-Path $bad.Fixture 'Game_Data';$m|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $bad.Fixture 'acceptance-fixture.json')
Reject {Remove-AuraGameFixture -Fixture $source -FixtureRoot $root -ReportDirectory $bad.ReportDirectory -GameDataDirectory $source} 'direct child'
$null=Remove-AuraGameFixture @bad

$linked=New-Case 'junction'
$junction=Join-Path $linked.Fixture 'escape'
New-Item -ItemType Junction -Path $junction -Target $source|Out-Null
Reject {Remove-AuraGameFixture @linked} 'reparse'
Check ((Get-FileHash -LiteralPath $original).Hash -eq $originalHash) 'A rejected junction must leave its target untouched.'
if((Split-Path -Parent $junction) -ne $linked.Fixture){throw 'Test junction escaped its fixture.'}
Remove-Item -LiteralPath $junction -Force
$null=Remove-AuraGameFixture @linked

$live=New-Case 'live-process'
$exe=Join-Path $live.Fixture 'owned-ping.exe'
Copy-Item -LiteralPath (Join-Path $env:WINDIR 'System32/ping.exe') -Destination $exe
$process=Start-Process -FilePath $exe -ArgumentList @('-t','127.0.0.1') -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $work 'ping.log')
try{Reject {Remove-AuraGameFixture @live} 'live or unverifiable'}finally{if(-not $process.HasExited){$process.Kill();$process.WaitForExit()}}
$null=Remove-AuraGameFixture @live

$abandoned=New-Case 'abandoned'
$m=Get-Content -LiteralPath (Join-Path $abandoned.Fixture 'acceptance-fixture.json') -Raw|ConvertFrom-Json
$m.runnerPid=[int]::MaxValue;$m|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $abandoned.Fixture 'acceptance-fixture.json')
$activeRunner=New-Case 'active-runner'
$legacy=New-Case 'legacy'
@{gameData=(Join-Path $legacy.Fixture 'Game_Data');reportDirectory=$legacy.ReportDirectory}|ConvertTo-Json|
    Set-Content -LiteralPath (Join-Path $legacy.Fixture 'acceptance-fixture.json')
$recovered=@(Remove-AuraAbandonedGameFixtures $root $source $repo)
Check ($recovered.Count -eq 1 -and $recovered[0].fixture -eq $abandoned.Fixture) 'Recovery must reclaim only abandoned automatically managed fixtures.'
Check ((Test-Path -LiteralPath $activeRunner.Fixture) -and (Test-Path -LiteralPath $keep.Fixture) -and (Test-Path -LiteralPath $legacy.Fixture)) 'Active, explicitly retained and legacy fixtures must survive recovery.'
foreach($remaining in @($activeRunner,$keep,$legacy)){$null=Remove-AuraGameFixture @remaining}
Check ((Get-FileHash -LiteralPath $original).Hash -eq $originalHash) 'All lifecycle cases must preserve the source.'
[ordered]@{success=$true;checks=$count;evidence=$work}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $work 'summary.json')
Write-Host "Fixture lifecycle passed $count behavior checks. Evidence: $work"
