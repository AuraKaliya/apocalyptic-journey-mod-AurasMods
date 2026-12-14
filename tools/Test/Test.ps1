#requires -Version 7.2
[CmdletBinding()]
param(
    [switch]$List,[switch]$Plan,[switch]$Changed,[string]$Base,[switch]$Snapshot,[string]$Since,
    [string]$FrameData,[string]$InstalledMods,[switch]$DesktopSession,
    [string]$Product,[string]$Scope,[string]$Type,[string[]]$Case,[string[]]$IncludeCase,
    [switch]$All,[switch]$Failed,[string]$Report,[switch]$Json,[switch]$Keep,
    [ValidateSet('Release','Debug')][string]$Configuration='Release',
    [ValidateRange(1,3600)][int]$Timeout=240,
    [string]$DotNet='D:/ThirdLibrary/dotnet/8.0.428/dotnet.exe',
    [string]$GameManagedDir,[string]$Mono=(Join-Path $PSScriptRoot '../Verification/Invoke-UnityMono.ps1')
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").ProviderPath
$pwsh=(Get-Process -Id $PID).Path
. "$PSScriptRoot/Catalog.ps1"
. "$PSScriptRoot/Selection.ps1"
. "$PSScriptRoot/Execution.ps1"
. "$PSScriptRoot/Fixtures.ps1"
$reports=Join-Path $root 'build/TestReports'
$runs=Join-Path $root 'build/TestRuns'
$previous=@{}
if($InstalledMods){
    $InstalledMods=(Resolve-Path -LiteralPath $InstalledMods).ProviderPath
    if(!(Test-Path -LiteralPath $InstalledMods -PathType Container)){throw 'Expected the installed Mods directory'}
    $IncludeCase=@($IncludeCase | Where-Object {$_})+@('experience')
}
if($FrameData){
    $FrameData=(Resolve-Path -LiteralPath $FrameData).ProviderPath
    $IncludeCase=@($IncludeCase | Where-Object {$_})+@('frame-time')
}
Push-Location -LiteralPath $root
try {
    $head=Invoke-TestGit rev-parse HEAD
    if($Case){$Case=@($Case -split ',')}
    if($IncludeCase){$IncludeCase=@($IncludeCase -split ',')}
    $token=[guid]::NewGuid().ToString('N').Substring(0,12)
    if ($Snapshot){
        $baseline=Get-ChangeSet $head $null
        $null=[IO.Directory]::CreateDirectory($reports)
        $file=Join-Path $reports "baseline-$token.json"
        $baseline | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $file -Encoding utf8NoBOM
        Write-Output $file
        return
    }
    if($IncludeCase -and !($Scope -or $Product -or $Type -or $Changed -or $Case -or $Base -or $Since -or $All -or $Failed)){
        $Case=$IncludeCase
        $IncludeCase=@()
    }
    if($Base -and $Since){throw 'Choose either -Since or -Base'}
    if($Base -or $Since){$Changed=$true}
    if($All -and ($Changed -or $Failed)){throw 'Choose one basis for selection'}
    if($Report -and !$Failed){throw '-Report requires -Failed'}
    $retryInputs=@()
    if($Failed){
        if($Case -or $Changed){throw 'Choose -Failed without -Case or -Changed'}
        if(!$Report){
            $Report=(Get-ChildItem -LiteralPath $reports -Filter 'run-*.json' -File | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).FullName
        }
        if(!$Report){throw 'No previous report'}
        $prior=Get-Content -LiteralPath $Report -Raw | ConvertFrom-Json
        if(!$PSBoundParameters.ContainsKey('Configuration')){
            if($prior.configuration -notin 'Release','Debug'){throw 'Invalid report configuration'}
            $Configuration=$prior.configuration
        }
        if(!$InstalledMods -and $prior.installedMods){
            $InstalledMods=(Resolve-Path -LiteralPath $prior.installedMods).ProviderPath
        }
        $retryInputs=@($prior.inputs | Where-Object {$_})
        $Case=@($prior.results | Where-Object {$_.status -in 'Failed','Blocked'} | ForEach-Object {$_.id})
        if(!$Case.Count){throw 'No failed cases in the selected report'}
    }
    if(!$List -and !$All -and !$Scope -and !$Case -and !$Type -and !$Product -and !$IncludeCase){$Changed=$true}
    $paths=@()
    if($Changed){
        $start=$null
        if($Since){
            $start=Get-Content -LiteralPath $Since -Raw | ConvertFrom-Json -AsHashtable
            if(!$start.base -or $null -eq $start.files){throw 'Invalid starting snapshot'}
            $Base=$start.base
        }
        if(!$Base){$Base=$head}
        $changes=Get-ChangeSet $Base $start.files
        $Base=$changes.base
        $paths=@($changes.files.Keys)
    }
    $selection=Select-TestCases -Catalog @(Get-TestCatalog) -Paths $paths -Names $Case -Extra $IncludeCase -Scope $Scope -Type $Type -Product $Product -ByChange:$Changed -Offline:$All
    $selected=$selection.Selected
    if($Failed){
        foreach($item in $selected){
            $old=$prior.results | Where-Object id -eq $item.Id | Select-Object -First 1
            if($old){
                $item.Matches=@($old.matches | Where-Object {$_})
                $item.Reason='Retry'
            }
        }
    }
    if($Changed -and ($Case -or $Scope -or $Product -or $Type)){
        $paths=@($selected | ForEach-Object {$_.Matches})
    }
    if($Failed -and $prior.results.status -notcontains 'Blocked'){
        $retryInputs=@($prior.results | Where-Object {$_.id -in $selected.Id} | ForEach-Object {$_.matches})
    }
    $buildInputs=@($paths+$retryInputs | Where-Object {$_} | Sort-Object -Unique)
    $targets=if($selected.Count){@(Get-ProductionTargets $buildInputs $selected)}
    $targets=@($targets | Where-Object {$_})
    $selection | Add-Member -NotePropertyName Configuration -NotePropertyValue $Configuration
    $selection | Add-Member -NotePropertyName InstalledMods -NotePropertyValue $InstalledMods
    $selection | Add-Member -NotePropertyName BuildTargets -NotePropertyValue $targets
    if(!$List){
        $explicit=@($Case)+@($IncludeCase)
        foreach($c in $selected){
            if($c.Fixture -eq 'Editor' -and $c.Name -notin $explicit -and $c.Id -notin $explicit){
                $c.Manual="显式指定 -Case $($c.Name) 后运行编辑器验证"
            }
        }
    }
    $projects=@(Get-RunnerProjects $selected)
    $selection | Add-Member -NotePropertyName RunnerProjects -NotePropertyValue $projects
    if($List -or $Plan){
        if($Json){$selection | ConvertTo-Json -Depth 6}
        else{
            if($InstalledMods -and 'experience' -in $selected.Name){"Read-only comparison $InstalledMods"}
            if($targets){"Build $($targets -join ', ')"}
            if($projects){"Test projects $($projects -join ', ')"}
            $selected | Format-Table Id,Type,Reason,Purpose,Manual -AutoSize
            foreach($c in $selected){ if($c.Matches.Count){"$($c.Id) <- $($c.Matches -join ', ')"} }
            if($selection.Unmatched.Count){Write-Warning "缺少对应自动测试 $($selection.Unmatched -join ', ')"}
            if(!$selection.PrimaryCount){Write-Warning '主筛选未匹配测试，补充项不能替代指定的测试。'}
        }
        return
    }
    if(!$selected.Count){throw "没有匹配的测试，未执行。$($selection.Unmatched -join ', ')"}
    if(!$selection.PrimaryCount -and ($Scope -or $Product -or $Type -or $Case -or $Failed)){
        throw '主筛选无匹配，请核对范围。补充项不能替代指定的测试。'
    }
    if(!$GameManagedDir){$GameManagedDir=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) "Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/Managed"}
    $null=[IO.Directory]::CreateDirectory($reports)
    $buildLog=Join-Path $reports "$token-build.log"
    $reportFile=Join-Path $reports "run-$token.json"
    $envs=@{TEMP='build/.tmp';TMP='build/.tmp';DOTNET_CLI_HOME='build/.dotnet';NUGET_PACKAGES='build/.nuget/packages';NUGET_HTTP_CACHE_PATH='build/.nuget-http'}
    foreach($k in $envs.Keys){
        $previous[$k]=[Environment]::GetEnvironmentVariable($k,'Process')
        [Environment]::SetEnvironmentVariable($k,[IO.Directory]::CreateDirectory((Join-Path $root $envs[$k])).FullName,'Process')
    }
    $previous['MONO_PATH']=$env:MONO_PATH
    $env:MONO_PATH=$GameManagedDir
    $null=[IO.Directory]::CreateDirectory("$root/build/.nuget/local-feed")
    $frames=$null
    if($FrameData){
        . "$root/src/tests/Performance/Measure-Frames.ps1"
        $frames=Measure-FrameCapture $FrameData
        $frames.Samples | Format-Table | Out-Host
    }
    $results=[Collections.Generic.List[object]]::new()
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $buildFailure=$null
    try {Prepare-TestInputs $selected}
    catch {$buildFailure=$_.Exception.Message}
    $buildTime=$watch.ElapsedMilliseconds
    foreach ($item in $selected) {
        $row=[ordered]@{id=$item.Id;type=$item.Type;purpose=$item.Purpose;reason=$item.Reason;matches=$item.Matches
            status='Pending';message=$item.Manual;setupMs=0;runMs=0;log=$null;sandbox=$null}
        $results.Add($row)
        if($buildFailure){$row.status='Blocked';$row.message=$buildFailure;continue}
        if($item.Manual){Write-Host "PENDING $($item.Id)";continue}
        $key=[guid]::NewGuid().ToString('N').Substring(0,12)
        $sandbox=Join-Path $runs $key
        $log=Join-Path $reports "$token-$($item.Name).log"
        $row.log=$log
        try {
            if(Test-Path -LiteralPath $sandbox){throw "Test directory already exists $sandbox"}
            $null=New-Item -ItemType Directory -Path $sandbox
            $row.sandbox=Assert-TestDirectory $runs $sandbox $key
            $watch.Restart()
            Prepare-TestFixture $item $sandbox | Out-Host
            $row.setupMs=$watch.ElapsedMilliseconds
            $watch.Restart()
            Invoke-TestSteps $item $sandbox $log
            $row.runMs=$watch.ElapsedMilliseconds
            if(!$Keep){Remove-TestRun $runs $sandbox $key;$row.sandbox=$null}
            $row.status='Passed'
        } catch {
            $row.status='Failed'
            $row.message=$_.Exception.Message
            Add-Content -LiteralPath $log -Value "$_ $($_.ScriptStackTrace)"
        }
        Write-Host "$($row.status) $($item.Id) $($row.message)"
    }
    $failedCount=@($results | Where-Object {$_.status -in 'Failed','Blocked'}).Count
    $pendingCount=@($results | Where-Object status -eq Pending).Count
    $status=if($failedCount){'Failed'}elseif(!$selection.PrimaryCount -or $pendingCount -or $selection.Unmatched.Count){'Incomplete'}else{'Passed'}
    [ordered]@{status=$status;head=$head;base=$Base;configuration=$Configuration;buildMs=$buildTime;buildLog=if(Test-Path -LiteralPath $buildLog){$buildLog}
        frames=$frames;installedMods=$InstalledMods;inputs=$buildInputs;buildTargets=$targets;runnerProjects=$projects;buildError=$buildFailure;unmatched=$selection.Unmatched;results=$results} |
        ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $reportFile -Encoding utf8NoBOM
    Write-Output "$status  $reportFile"
    if($failedCount){throw "$failedCount failed. $buildFailure"}
    if($status -eq 'Incomplete'){Write-Warning '存在待实机确认或未匹配的改动，详见报告。';exit 2}
} finally {
    foreach($k in $previous.Keys){[Environment]::SetEnvironmentVariable($k,$previous[$k],'Process')}
    Pop-Location
}
