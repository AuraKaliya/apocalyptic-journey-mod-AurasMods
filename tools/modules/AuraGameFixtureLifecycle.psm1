$ErrorActionPreference='Stop'

function Assert-AuraPlainPath {
    param([string]$Path)
    $cursor=[IO.Path]::GetFullPath($Path)
    while($cursor){
        if(Test-Path -LiteralPath $cursor){
            $item=Get-Item -LiteralPath $cursor -Force
            if(($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw "Reparse point is not an owned fixture path: $cursor"}
        }
        $parent=Split-Path -Parent $cursor
        if(-not $parent -or $parent -eq $cursor){break}
        $cursor=$parent
    }
}

function Assert-AuraFixturePaths {
    param([string]$Fixture,[string]$FixtureRoot,[string]$ReportDirectory,[string]$GameDataDirectory)
    $target=[IO.Path]::GetFullPath($Fixture).TrimEnd('\','/')
    $root=[IO.Path]::GetFullPath($FixtureRoot).TrimEnd('\','/')
    $report=[IO.Path]::GetFullPath($ReportDirectory).TrimEnd('\','/')
    $source=[IO.Path]::GetFullPath($GameDataDirectory).TrimEnd('\','/')
    $gameRoot=Split-Path -Parent $source
    if((Split-Path -Parent $target) -ne $root -or (Split-Path -Leaf $target) -notmatch '^[a-f0-9]{12}$'){
        throw 'Fixture must be a generated direct child of the configured fixture root.'
    }
    foreach($protected in @($report,$gameRoot)){
        if($target -eq $protected -or $protected.StartsWith($target+'\',[StringComparison]::OrdinalIgnoreCase) -or 
            $target.StartsWith($protected+'\',[StringComparison]::OrdinalIgnoreCase)){
            throw 'Fixture overlaps protected game or evidence paths.'
        }
    }
    foreach($path in @($target,$root,$report,$source)){Assert-AuraPlainPath $path}
    return [pscustomobject]@{fixture=$target;root=$root;report=$report;source=$source;data=(Join-Path $target (Split-Path -Leaf $source))}
}

function Initialize-AuraGameFixture {
    param([string]$Fixture,[string]$FixtureRoot,[string]$ReportDirectory,[string]$GameDataDirectory,
        [string]$RepositoryRoot,[bool]$AutoCleanup=$true)
    $paths=Assert-AuraFixturePaths $Fixture $FixtureRoot $ReportDirectory $GameDataDirectory
    if(Test-Path -LiteralPath $paths.fixture){throw 'Fixture identity collision.'}
    [IO.Directory]::CreateDirectory($paths.fixture)|Out-Null
    $mapping=[ordered]@{schemaVersion=2;reportDirectory=$paths.report;gameData=$paths.data;sourceGameData=$paths.source;
        repositoryRoot=[IO.Path]::GetFullPath($RepositoryRoot);createdUtc=[DateTime]::UtcNow.ToString('o');autoCleanup=$AutoCleanup;
        runnerPid=$PID;runnerStartedUtc=(Get-Process -Id $PID).StartTime.ToUniversalTime().ToString('o')}
    $mapping|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $paths.fixture 'acceptance-fixture.json') -Encoding UTF8
    [IO.Directory]::CreateDirectory($paths.data)|Out-Null
    [IO.Directory]::CreateDirectory($paths.report)|Out-Null
    $mapping|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $paths.report 'fixture.json') -Encoding UTF8
}

function Test-AuraDumpFixturePath {
    param([string]$Path,[string]$Fixture)
    # Windows minidumps contain the loaded executable's UTF-16 absolute path.
    # Stream the file so large WER dumps do not require another full memory copy.
    $needle=$Fixture.TrimEnd('\','/')+"\Witch's Apocalyptic Journey.exe"
    $stream=[IO.File]::Open($Path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try{
        $buffer=New-Object byte[] 1048576
        $tail=''
        while(($read=$stream.Read($buffer,0,$buffer.Length)) -gt 0){
            $text=$tail+[Text.Encoding]::Unicode.GetString($buffer,0,$read)
            if($text.IndexOf($needle,[StringComparison]::OrdinalIgnoreCase) -ge 0){return $true}
            $tail=$text.Substring([Math]::Max(0,$text.Length-$needle.Length))
        }
        return $false
    }finally{$stream.Dispose()}
}

function Remove-AuraFixtureCrashes {
    param([string]$Fixture,[string]$ReportDirectory,[string]$CrashDumpRoot,[string]$UnityCrashRoot)
    $removed=[Collections.Generic.List[string]]::new()
    if(Test-Path -LiteralPath $CrashDumpRoot){
        Assert-AuraPlainPath $CrashDumpRoot
        foreach($file in Get-ChildItem -LiteralPath $CrashDumpRoot -File -Filter "Witch's Apocalyptic Journey.exe.*.dmp"){
            Assert-AuraPlainPath $file.FullName
            if(Test-AuraDumpFixturePath $file.FullName $Fixture){
                # Exact root, leaf and embedded executable attribution, not just a reused PID.
                if((Split-Path -Parent (Resolve-Path -LiteralPath $file.FullName).Path) -ne [IO.Path]::GetFullPath($CrashDumpRoot).TrimEnd('\','/')){throw 'Dump escaped crash root.'}
                Remove-Item -LiteralPath $file.FullName -Force
                $removed.Add($file.FullName)
            }
        }
    }
    if(Test-Path -LiteralPath $UnityCrashRoot){
        Assert-AuraPlainPath $UnityCrashRoot
        foreach($dir in Get-ChildItem -LiteralPath $UnityCrashRoot -Directory -Filter 'Crash_*'){
            Assert-AuraPlainPath $dir.FullName
            $log=Join-Path $dir.FullName 'player.log'
            if(-not(Test-Path -LiteralPath $log)){continue}
            Assert-AuraPlainPath $log
            $needle=$Fixture.Replace('\','/').TrimEnd('/')+'/'
            if([IO.File]::ReadAllText($log).Replace('\','/').IndexOf($needle,[StringComparison]::OrdinalIgnoreCase) -lt 0){continue}
            if((Split-Path -Parent (Resolve-Path -LiteralPath $dir.FullName).Path) -ne [IO.Path]::GetFullPath($UnityCrashRoot).TrimEnd('\','/')){throw 'Crash directory escaped root.'}
            foreach($node in Get-ChildItem -LiteralPath $dir.FullName -Force -Recurse){
                if(($node.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'Crash directory contains a reparse point.'}
            }
            $archive=Join-Path $ReportDirectory 'crash-logs'
            Assert-AuraPlainPath $archive
            [IO.Directory]::CreateDirectory($archive)|Out-Null
            Copy-Item -LiteralPath $log -Destination (Join-Path $archive ($dir.Name+'.log'))
            Remove-Item -LiteralPath $dir.FullName -Recurse -Force
            $removed.Add($dir.FullName)
        }
    }
    return $removed.ToArray()
}

function Remove-AuraGameFixture {
    param([string]$Fixture,[string]$FixtureRoot,[string]$ReportDirectory,[string]$GameDataDirectory,[switch]$KeepFixture,
        [string]$CrashDumpRoot=(Join-Path $env:LOCALAPPDATA 'CrashDumps'),
        [string]$UnityCrashRoot=(Join-Path $env:TEMP "MeowAlive/Witch's Apocalyptic Journey/Crashes"))
    $paths=Assert-AuraFixturePaths $Fixture $FixtureRoot $ReportDirectory $GameDataDirectory
    if(-not(Test-Path -LiteralPath $paths.fixture)){return [pscustomobject]@{status='already-removed';fixture=$paths.fixture}}
    $marker=Join-Path $paths.fixture 'acceptance-fixture.json'
    $reverse=Join-Path $paths.report 'fixture.json'
    Assert-AuraPlainPath $marker; Assert-AuraPlainPath $reverse
    $mapping=Get-Content -LiteralPath $marker -Raw|ConvertFrom-Json
    $evidence=Get-Content -LiteralPath $reverse -Raw|ConvertFrom-Json
    if($mapping.gameData -ne $paths.data -or $mapping.reportDirectory -ne $paths.report -or 
            $evidence.gameData -ne $paths.data -or $evidence.reportDirectory -ne $paths.report -or 
            ($mapping.sourceGameData -and $mapping.sourceGameData -ne $paths.source)){
        throw 'Fixture ownership does not match its external evidence.'
    }
    $receipt=[ordered]@{fixture=$paths.fixture;status='failed';finishedUtc='';archivedLogs=0;removedCrashes=@();error=''}
    try{
        if($KeepFixture){$receipt.status='retained';$receipt.finishedUtc=[DateTime]::UtcNow.ToString('o');return [pscustomobject]$receipt}
        foreach($process in Get-CimInstance Win32_Process){
            if(($process.ExecutablePath -and $process.ExecutablePath.StartsWith($paths.fixture+'\',[StringComparison]::OrdinalIgnoreCase)) -or 
            (-not $process.ExecutablePath -and $process.Name -eq "Witch's Apocalyptic Journey.exe")){
                throw "Fixture has a live or unverifiable game process: $($process.ProcessId)"
            }
        }
        foreach($node in Get-ChildItem -LiteralPath $paths.fixture -Recurse -Force){
            if(($node.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'Fixture contains a reparse point; retaining it.'}
        }
        $logs=Join-Path $paths.data 'ModsData/AuraShared/Logs'
        if(Test-Path -LiteralPath $logs){
            $archive=Join-Path $paths.report 'fixture-logs'
            foreach($file in Get-ChildItem -LiteralPath $logs -Recurse -File -Filter '*.log'){
                $target=Join-Path $archive $file.FullName.Substring($logs.Length+1)
                Assert-AuraPlainPath $target
                [IO.Directory]::CreateDirectory((Split-Path -Parent $target))|Out-Null
                Copy-Item -LiteralPath $file.FullName -Destination $target
                $receipt.archivedLogs++
            }
        }
        $receipt.removedCrashes=@(Remove-AuraFixtureCrashes $paths.fixture $paths.report $CrashDumpRoot $UnityCrashRoot)
        # A second path check immediately precedes the only recursive fixture deletion.
        $null=Assert-AuraFixturePaths $paths.fixture $paths.root $paths.report $paths.source
        if((Resolve-Path -LiteralPath $paths.fixture).Path -ne $paths.fixture){throw 'Resolved fixture target changed.'}
        Remove-Item -LiteralPath $paths.fixture -Recurse -Force
        if(Test-Path -LiteralPath $paths.fixture){throw 'Fixture removal did not complete.'}
        $receipt.status='removed'
        $receipt.finishedUtc=[DateTime]::UtcNow.ToString('o')
        return [pscustomobject]$receipt
    }catch{$receipt.error=$_.Exception.Message;throw}
    finally{
        if(-not $receipt.finishedUtc){$receipt.finishedUtc=[DateTime]::UtcNow.ToString('o')}
        $receipt|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $paths.report 'fixture-cleanup.json') -Encoding UTF8
    }
}

function Remove-AuraAbandonedGameFixtures {
    param([string]$FixtureRoot,[string]$GameDataDirectory,[string]$RepositoryRoot)
    if(-not(Test-Path -LiteralPath $FixtureRoot)){return}
    Assert-AuraPlainPath $FixtureRoot
    foreach($dir in Get-ChildItem -LiteralPath $FixtureRoot -Directory){
        $marker=Join-Path $dir.FullName 'acceptance-fixture.json'
        Assert-AuraPlainPath $marker
        if(-not(Test-Path -LiteralPath $marker)){continue}
        $m=Get-Content -LiteralPath $marker -Raw|ConvertFrom-Json
        # Never sweep legacy fixtures or explicitly retained debugging copies.
        if($m.schemaVersion -ne 2 -or -not $m.autoCleanup -or $m.repositoryRoot -ne [IO.Path]::GetFullPath($RepositoryRoot) -or 
            $m.sourceGameData -ne [IO.Path]::GetFullPath($GameDataDirectory).TrimEnd('\','/')){continue}
        $runner=Get-Process -Id $m.runnerPid -ErrorAction SilentlyContinue
        # ConvertFrom-Json may already return DateTime; casting preserves its subsecond precision.
        if($runner -and $runner.StartTime.ToUniversalTime() -eq ([DateTime]$m.runnerStartedUtc).ToUniversalTime()){continue}
        Remove-AuraGameFixture -Fixture $dir.FullName -FixtureRoot $FixtureRoot -ReportDirectory $m.reportDirectory -GameDataDirectory $GameDataDirectory
    }
}

Export-ModuleMember -Function Initialize-AuraGameFixture,Remove-AuraGameFixture,Remove-AuraAbandonedGameFixtures
