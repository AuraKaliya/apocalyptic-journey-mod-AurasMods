param(
    [Parameter(Mandatory)][string]$GameDataDirectory,
    [Alias('Product')][ValidateSet('All','AuraToolsExp')][string]$ProductScope='All',
    [ValidateSet('all','battle-action','battle-adventure','ordinary-combat-release','ordinary-combat-evergreen','ordinary-combat-card-3','rule-audit-native','rule-audit-effective','battle-end','battle-vitals','battle-targets','battle-buff','battle-numbers','battle-difficulty','battle-primitives','battle-blessing','battle-form','battle-popularity','battle-capture','chosen-partner','chosen-both','chosen-both-network','chosen-mixed-network','random-role','random-role-network','localization','localization-solar','localization-endless','toolbox','workshop','archive','skins','masquerade','spirit','content','roles-wuna','roles-loneer','roles-columbina','roles-olimya','settings','mode-solar','mode-endless','replay','replay-legacy','tools-runtime','rewards-feast','solar-bosses','starter-matrix','starter-default','normal-campaign','solar-campaign','solar-campaign-key','endless-campaign','solar-legacy-settlement','dimensional-mechanics','spirit-management')][string]$Scenario='all',
    [string]$OutputDirectory='',
    [ValidateSet('full','singleplayer')][string]$Scope='full',
    [string]$Configuration='Release',
    [string]$FixtureRoot='',
    [string]$HistoricalRecordDirectory='',
    [switch]$KeepFixture
)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$gameData=(Resolve-Path -LiteralPath $GameDataDirectory).Path.TrimEnd('\','/')
$gameRoot=Split-Path -Parent $gameData
$exeName="Witch's Apocalyptic Journey.exe"
if(-not(Test-Path -LiteralPath (Join-Path $gameRoot $exeName))){throw 'Game executable is missing.'}
if(@(Get-Process -Name "Witch's Apocalyptic Journey" -ErrorAction SilentlyContinue).Count){throw 'Exit the running game before isolated acceptance.'}
foreach($file in @('Witch.dll','Witch.Core.dll','AllScripts.dll','Unity.TextMeshPro.dll')){
    if((Get-FileHash -LiteralPath (Join-Path $repo "Managed/$file")).Hash -ne (Get-FileHash -LiteralPath (Join-Path $gameData "Managed/$file")).Hash){throw "Host/reference mismatch: $file. Refresh and review the Managed snapshot before testing."}
}
& (Join-Path $PSScriptRoot 'Test-SharedDllPackaging.ps1') -Configuration $Configuration -Product $ProductScope
$manifestRoot="artifacts/shared-release/$Configuration"
if($ProductScope -eq 'AuraToolsExp'){$manifestRoot+='/AuraToolsExp'}
$manifest=Get-Content -LiteralPath (Join-Path $repo "$manifestRoot/shared-package-manifest.json") -Raw|ConvertFrom-Json
$catalog=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'game-acceptance-scenarios.json') -Raw|ConvertFrom-Json
$selected=@($catalog.scenarios|Where-Object {$Scenario -eq 'all' -or $_.id -eq $Scenario})
$selected=@($selected|Where-Object {
    $scopeValue=if('productScope' -in $_.PSObject.Properties.Name){[string]$_.productScope}else{'All'}
    $scopeValue -eq $ProductScope
})
if($Scope -eq 'singleplayer'){$selected=@($selected|Where-Object {'parallelPeers' -notin $_.PSObject.Properties.Name})}
if($selected.Count -eq 0){throw 'No scenarios match the requested scope.'}
if([string]::IsNullOrWhiteSpace($OutputDirectory)){$OutputDirectory=Join-Path $repo ('output/game-acceptance/'+(Get-Date -Format 'yyyyMMdd-HHmmss'))}
$output=[IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($output)|Out-Null
Import-Module (Join-Path $PSScriptRoot 'modules/AuraGameAcceptance.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'modules/AuraGameFixtureLifecycle.psm1') -Force
if($ProductScope -eq 'AuraToolsExp'){Import-Module (Join-Path $PSScriptRoot 'modules/AuraToolsRuleIsolation.psm1') -Force}
$registryPath="HKCU:/Software/MeowAlive/Witch's Apocalyptic Journey"
$registry=@{}
if(Test-Path -LiteralPath $registryPath){
    $key=Get-Item -LiteralPath $registryPath
    foreach($name in $key.GetValueNames()){$registry[$name]=@{value=$key.GetValue($name);kind=$key.GetValueKind($name)}}
}
if([string]::IsNullOrWhiteSpace($FixtureRoot)){$FixtureRoot=Join-Path ([IO.Path]::GetPathRoot($gameData)) 'AuraAcceptance'}
$FixtureRoot=[IO.Path]::GetFullPath($FixtureRoot)
foreach($recovered in @(Remove-AuraAbandonedGameFixtures $FixtureRoot $gameData $repo)){
    Write-Host "Recovered interrupted acceptance fixture: $($recovered.fixture)"
}
$results=New-Object 'System.Collections.Generic.List[object]'
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class AuraAcceptanceHardLink {
    [DllImport("Kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    public static extern bool CreateHardLink(string target, string source, IntPtr reserved);
}
'@
function Copy-NativeFile([string]$Source,[string]$Target){
    if([IO.Path]::GetPathRoot($Source) -eq [IO.Path]::GetPathRoot($Target)){
        if(-not [AuraAcceptanceHardLink]::CreateHardLink(('\\?\'+[IO.Path]::GetFullPath($Target)),('\\?\'+[IO.Path]::GetFullPath($Source)),[IntPtr]::Zero)){
            throw "Native fixture link failed ($([Runtime.InteropServices.Marshal]::GetLastWin32Error())): $Source -> $Target"
        }
    }else{Copy-Item -LiteralPath $Source -Destination $Target}
}
function Copy-NativeTree([string]$Source,[string]$Target){
    [IO.Directory]::CreateDirectory($Target)|Out-Null
    foreach($entry in Get-ChildItem -LiteralPath $Source -Force){
        if(($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw "Unsupported native reparse point: $($entry.FullName)"}
        $next=Join-Path $Target $entry.Name
        if($entry.PSIsContainer){Copy-NativeTree $entry.FullName $next}
        else{Copy-NativeFile $entry.FullName $next}
    }
}
foreach($case in $selected){
    $nativeBaseline=$case.id -eq 'rule-audit-native'
    $caseConsumers=@($manifest.consumers|Where-Object {-not $nativeBaseline})
    $caseRoot=Join-Path $output $case.id
    if(Test-Path -LiteralPath $caseRoot){throw "Evidence directory already exists: $caseRoot"}
    [IO.Directory]::CreateDirectory($caseRoot)|Out-Null
    $fixture=Join-Path $FixtureRoot ([Guid]::NewGuid().ToString('N').Substring(0,12))
    if(Test-Path -LiteralPath $fixture){throw 'Fixture identity collision.'}
    $fixtureData=Join-Path $fixture (Split-Path -Leaf $gameData)
    $entry=[ordered]@{id=$case.id;why=$case.why;status='running';output=$caseRoot;fixture=$fixture;message='';cleanup=@()}
    $process=$null;$peerProcess=$null;$peerFixture=$null;$peerOutput=$null
    try{
        Initialize-AuraGameFixture $fixture $FixtureRoot $caseRoot $gameData $repo (-not $KeepFixture)
        foreach($file in Get-ChildItem -LiteralPath $gameRoot -File|Where-Object {$_.Extension -in @('.exe','.dll')}){
            Copy-NativeFile $file.FullName (Join-Path $fixture $file.Name)
        }
        [IO.File]::WriteAllText((Join-Path $fixture 'steam_appid.txt'),'3709430')
        foreach($name in @('MonoBleedingEdge','D3D12')){if(Test-Path -LiteralPath (Join-Path $gameRoot $name)){Copy-NativeTree (Join-Path $gameRoot $name) (Join-Path $fixture $name)}}
        foreach($native in Get-ChildItem -LiteralPath $gameData -Force|Where-Object {$_.Name -notin @('Mods','ModsData')}){
            $target=Join-Path $fixtureData $native.Name
            if($native.PSIsContainer){Copy-NativeTree $native.FullName $target}else{Copy-NativeFile $native.FullName $target}
        }
        $mods=Join-Path $fixtureData 'Mods';[IO.Directory]::CreateDirectory($mods)|Out-Null
        foreach($product in $caseConsumers){
            foreach($file in $product.files){
                $source=Join-Path $repo $file.target
                if((Get-FileHash -LiteralPath $source).Hash -ne $file.sha256){throw "Published input changed: $($file.target)"}
                $target=[IO.Path]::GetFullPath((Join-Path $mods $file.target))
                if(-not $target.StartsWith($mods+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Package path escaped the fixture.'}
                [IO.Directory]::CreateDirectory((Split-Path -Parent $target))|Out-Null
                Copy-Item -LiteralPath $source -Destination $target
                if((Get-FileHash -LiteralPath $target).Hash -ne $file.sha256){throw 'Fixture package hash mismatch.'}
            }
        }
        $probeInputs=@(Get-AuraGameProbeInputs $repo @($case.project))
        $probeInputs|ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $caseRoot 'probe-inputs.json') -Encoding UTF8
        $probeInputSignature=$probeInputs|ConvertTo-Json -Depth 4 -Compress
        & dotnet build (Join-Path $repo $case.project) -c $Configuration /v:quiet -p:BuildProjectReferences=false
        if($LASTEXITCODE -ne 0){throw 'Native probe compilation failed.'}
        if((@(Get-AuraGameProbeInputs $repo @($case.project))|ConvertTo-Json -Depth 4 -Compress) -ne $probeInputSignature){throw 'Probe inputs changed during compilation; rerun with frozen inputs.'}
        $probe=Join-Path $mods ('Acceptance-'+$case.id);[IO.Directory]::CreateDirectory((Join-Path $probe 'Scripts'))|Out-Null
        $probeDependencies=@();if(-not $nativeBaseline){$probeDependencies=@('AuraToolsExp.Aura')}
        [ordered]@{ModName=('AuraAcceptance-'+$case.id);ModVersion='0.0.1';ModAuthor='Local acceptance';ModDescription=$case.why;IconPath='';Enabled=$true;Dependencies=$probeDependencies;MustSame=$false}|
            ConvertTo-Json|Set-Content -LiteralPath (Join-Path $probe 'ModConfig.json') -Encoding UTF8
        $dll=Join-Path (Split-Path -Parent (Join-Path $repo $case.project)) "bin/$Configuration/net472/$($case.assembly).dll"
        Copy-Item -LiteralPath $dll -Destination (Join-Path $probe 'Scripts/Entry.dll')
        if($ProductScope -eq 'AuraToolsExp'){Initialize-AuraToolsRuleIsolation $fixtureData $gameData $caseRoot}
        [ordered]@{assemblySha256=(Get-FileHash -LiteralPath $dll).Hash;packageTransactionId=$manifest.transactionId;inputs=$probeInputs}|
            ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $caseRoot 'probe-receipt.json') -Encoding UTF8
        if($case.id -eq 'replay-legacy'){
            if(-not $HistoricalRecordDirectory -or -not(Test-Path -LiteralPath (Join-Path $HistoricalRecordDirectory 'MatchRecords.sqlite3'))){throw 'A historical record directory is required for native legacy replay acceptance.'}
            $historicalSource=(Resolve-Path -LiteralPath $HistoricalRecordDirectory).Path
            $historicalTarget=Join-Path $fixtureData 'ModsData/AuraShared/Data/Owners/AuraToolsExp/MatchRecords'
            [IO.Directory]::CreateDirectory($historicalTarget)|Out-Null
            foreach($historicalEntry in Get-ChildItem -LiteralPath $historicalSource){Copy-Item -LiteralPath $historicalEntry.FullName -Destination $historicalTarget -Recurse}
            [ordered]@{sourceDirectory=$historicalSource;databaseSha256=(Get-FileHash -LiteralPath (Join-Path $historicalSource 'MatchRecords.sqlite3')).Hash}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $caseRoot 'historical-source.json') -Encoding UTF8
        }
        $peerArguments=@()
        if('parallelPeers' -in $case.PSObject.Properties.Name){
            if([int]$case.parallelPeers -ne 2){throw 'Only a host and one peer are supported by this acceptance runner.'}
            $peerOutput=Join-Path $caseRoot 'peer'
            [IO.Directory]::CreateDirectory($peerOutput)|Out-Null
            $peerFixture=Join-Path $FixtureRoot ([Guid]::NewGuid().ToString('N').Substring(0,12))
            if(Test-Path -LiteralPath $peerFixture){throw 'Peer fixture identity collision.'}
            $peerData=Join-Path $peerFixture (Split-Path -Leaf $gameData)
            Initialize-AuraGameFixture $peerFixture $FixtureRoot $peerOutput $gameData $repo (-not $KeepFixture)
            foreach($native in Get-ChildItem -LiteralPath $fixture -Force|Where-Object {$_.Name -ne (Split-Path -Leaf $fixtureData) -and $_.Name -ne 'acceptance-fixture.json'}){
                $target=Join-Path $peerFixture $native.Name
                if($native.PSIsContainer){Copy-NativeTree $native.FullName $target}else{Copy-NativeFile $native.FullName $target}
            }
            foreach($native in Get-ChildItem -LiteralPath $fixtureData -Force|Where-Object {$_.Name -notin @('Mods','ModsData')}){
                $target=Join-Path $peerData $native.Name
                if($native.PSIsContainer){Copy-NativeTree $native.FullName $target}else{Copy-NativeFile $native.FullName $target}
            }
            Copy-Item -LiteralPath $mods -Destination (Join-Path $peerData 'Mods') -Recurse
            Copy-Item -LiteralPath (Join-Path $caseRoot 'probe-receipt.json') -Destination (Join-Path $peerOutput 'probe-receipt.json')
            $networkPort=Get-Random -Minimum 20000 -Maximum 40000
            & python (Join-Path $PSScriptRoot 'GameAcceptance/PrepareParallelFixture.py') $fixtureData $gameData
            if($LASTEXITCODE -ne 0){throw 'Host parallel-launch fixture preparation failed.'}
            & python (Join-Path $PSScriptRoot 'GameAcceptance/PrepareParallelFixture.py') $peerData $gameData
            if($LASTEXITCODE -ne 0){throw 'Client parallel-launch fixture preparation failed.'}
            $peerArguments=@(('-aura-peer-root='+$caseRoot),('-aura-network-port='+$networkPort))
            $clientArguments=@('-screen-fullscreen','0','-screen-width','1600','-screen-height','900','-force-d3d11',('-'+$case.argument+'='+$peerOutput),'-aura-peer=client')+$peerArguments+@('-logFile',(Join-Path $peerOutput 'player.log'))
            $peerProcess=Start-Process -FilePath (Join-Path $peerFixture $exeName) -ArgumentList (($clientArguments|ForEach-Object{'"'+$_+'"'}) -join ' ') -WorkingDirectory $peerFixture -WindowStyle Hidden -PassThru
            Write-Host "Network peer: pid=$($peerProcess.Id), evidence=$peerOutput"
        }
        $launchCount=1
        if('launchCount' -in $case.PSObject.Properties.Name){$launchCount=[int]$case.launchCount}
        if($launchCount -notin @(1,2)){throw 'Unsupported game acceptance launch count.'}
        for($launchIndex=0;$launchIndex -lt $launchCount;$launchIndex++){
        $logName=$(if($launchIndex -eq 0){'player.log'}else{'player-restart.log'})
        $arguments=@('-screen-fullscreen','0','-screen-width','1600','-screen-height','900','-force-d3d11',("-"+$case.argument+'='+$caseRoot),('-aura-acceptance-scope='+$Scope),('-aura-probe-launch='+$launchIndex),'-logFile',(Join-Path $caseRoot $logName))
        $arguments+=$peerArguments
        $process=Start-Process -FilePath (Join-Path $fixture $exeName) -ArgumentList (($arguments|ForEach-Object{'"'+$_+'"'}) -join ' ') -WorkingDirectory $fixture -WindowStyle Hidden -PassThru
        Write-Host "Game scenario $($case.id): pid=$($process.Id), evidence=$caseRoot"
        $deadline=[DateTime]::UtcNow.AddSeconds($case.timeoutSeconds)
        while(-not $process.WaitForExit(1000)){if([DateTime]::UtcNow -ge $deadline){throw 'Game scenario timed out.'}}
        $report=Get-Content -LiteralPath (Join-Path $caseRoot 'report.json') -Raw|ConvertFrom-Json
        $environment=Get-Content -LiteralPath (Join-Path $caseRoot 'environment-final.json') -Raw|ConvertFrom-Json
        $initialEnvironment=Get-Content -LiteralPath (Join-Path $caseRoot 'environment.json') -Raw|ConvertFrom-Json
        if((Get-AuraAcceptanceProfileDigest $initialEnvironment.originalProfile) -ne $initialEnvironment.originalDigest){throw 'User profile changed by the end of the game process.'}
        Assert-AuraGameProbeReport $case.id $report
        if($case.id -eq 'battle-action'){
            & (Join-Path $PSScriptRoot 'Test-AuraToolsWorldBatch.ps1') -EvidenceDirectory $caseRoot -OutputDirectory (Join-Path $caseRoot 'independent') -Configuration $Configuration
        }
        if($case.id -eq 'replay'){
            & (Join-Path $PSScriptRoot 'Test-AuraReplayExportContent.ps1') -EvidenceDirectory $caseRoot
        }
        if($process.ExitCode -ne 0){throw 'Game process exited unsuccessfully.'}
        if(-not $environment.isolated -or -not $environment.userProfileUnchanged -or @($environment.unhandledExceptions).Count){throw 'Isolation or unhandled-exception gate failed.'}
        if($ProductScope -eq 'AuraToolsExp'){
            $isolation=Get-Content -LiteralPath (Join-Path $caseRoot 'mod-isolation-result.json') -Raw|ConvertFrom-Json
            if(-not $isolation.passed){throw 'Native rule evidence contains undeclared MOD inputs.'}
            if($initialEnvironment.profileSeed -ne 'empty'){throw 'AuraToolsExp rule acceptance requires an empty profile with explicit scenario setup.'}
        }
        foreach($product in $caseConsumers){
            $loaded=@($environment.products|Where-Object id -eq $product.id)
            $expected=($product.files|Where-Object kind -eq 'entry').sha256
            if($loaded.Count -ne 1 -or -not $loaded[0].ready -or $loaded[0].sha256 -ne $expected -or
                -not $loaded[0].path.StartsWith($fixtureData+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){
                throw "Product was not initialized from the published fixture: $($product.id)"
            }
        }
        foreach($runtime in @($caseConsumers.files|Where-Object {$_.kind -in @('shared','runtime')}|Group-Object {Split-Path -Leaf $_.target})){
            $name=[IO.Path]::GetFileNameWithoutExtension($runtime.Name)
            $loaded=@($environment.runtimes|Where-Object name -eq $name)
            if($loaded.Count -ne 1 -or $loaded[0].sha256 -ne $runtime.Group[0].sha256 -or
                -not $loaded[0].path.StartsWith($fixtureData+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){
                throw "Runtime was not loaded from the published fixture: $name"
            }
        }
        foreach($evidenceName in @('report','environment','environment-final')){
            Copy-Item -LiteralPath (Join-Path $caseRoot ($evidenceName+'.json')) -Destination (Join-Path $caseRoot ($evidenceName+'-launch-'+$launchIndex+'.json'))
        }
        }
        if($launchCount -eq 2 -and -not $report.details.restartedProcess){throw 'Missing real game restart postcondition.'}
        if($peerProcess){
            while(-not $peerProcess.WaitForExit(1000)){if([DateTime]::UtcNow -ge $deadline){throw 'Network peer timed out.'}}
            $peerReport=Get-Content -LiteralPath (Join-Path $peerOutput 'report.json') -Raw|ConvertFrom-Json
            Assert-AuraGameProbeReport $case.id $peerReport
            $peerEnvironment=Get-Content -LiteralPath (Join-Path $peerOutput 'environment-final.json') -Raw|ConvertFrom-Json
            $peerInitial=Get-Content -LiteralPath (Join-Path $peerOutput 'environment.json') -Raw|ConvertFrom-Json
            if($peerProcess.ExitCode -ne 0 -or -not $peerEnvironment.isolated -or -not $peerEnvironment.userProfileUnchanged -or @($peerEnvironment.unhandledExceptions).Count){throw 'Network peer process/isolation/exception gate failed.'}
            if((Get-AuraAcceptanceProfileDigest $peerInitial.originalProfile) -ne $peerInitial.originalDigest){throw 'User profile changed during peer acceptance.'}
            foreach($product in $manifest.consumers){
                $loaded=@($peerEnvironment.products|Where-Object id -eq $product.id)
                $expected=($product.files|Where-Object kind -eq 'entry').sha256
                if($loaded.Count -ne 1 -or -not $loaded[0].ready -or $loaded[0].sha256 -ne $expected -or
                    -not $loaded[0].path.StartsWith($peerData+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw "Network peer product mismatch: $($product.id)"}
            }
            foreach($runtime in @($manifest.consumers.files|Where-Object {$_.kind -in @('shared','runtime')}|Group-Object {Split-Path -Leaf $_.target})){
                $name=[IO.Path]::GetFileNameWithoutExtension($runtime.Name)
                $loaded=@($peerEnvironment.runtimes|Where-Object name -eq $name)
                if($loaded.Count -ne 1 -or $loaded[0].sha256 -ne $runtime.Group[0].sha256 -or
                    -not $loaded[0].path.StartsWith($peerData+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){
                    throw "Network peer runtime mismatch: $name"
                }
            }
        }
        $entry.status='passed'
    }catch{$entry.status='failed';$entry.message=$_.Exception.Message
        ($_|Out-String)+$_.ScriptStackTrace|Set-Content -LiteralPath (Join-Path $caseRoot 'harness-error.txt')
        Write-Warning "$($case.id): $($entry.message)"}
    finally{
        $cleanupErrors=[Collections.Generic.List[string]]::new()
        foreach($ownedProcess in @($process,$peerProcess)){
            try{if($ownedProcess -and -not $ownedProcess.HasExited){$ownedProcess.Kill();$ownedProcess.WaitForExit()}}
            catch{$cleanupErrors.Add($_.Exception.Message)}
        }
        # Unity persists window dimensions in PlayerPrefs even for an isolated data directory.
        # Restore the exact captured values after our owned process exits.
        try{if(Test-Path -LiteralPath $registryPath){
            $key=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("Software\\MeowAlive\\Witch's Apocalyptic Journey",$true)
            foreach($name in $key.GetValueNames()){if(-not $registry.ContainsKey($name)){$key.DeleteValue($name)}}
            foreach($name in $registry.Keys){$key.SetValue($name,$registry[$name].value,$registry[$name].kind)}
            $key.Close()
        }}catch{$cleanupErrors.Add($_.Exception.Message)}
        $ownedFixtures=@(@{path=$fixture;report=$caseRoot})
        if($peerFixture){$ownedFixtures+=@{path=$peerFixture;report=$peerOutput}}
        foreach($owned in $ownedFixtures){
            try{
                $receipt=Remove-AuraGameFixture -Fixture $owned.path -FixtureRoot $FixtureRoot -ReportDirectory $owned.report -GameDataDirectory $gameData -KeepFixture:$KeepFixture
                $entry.cleanup+=@($receipt)
            }catch{$cleanupErrors.Add("$($owned.path): $($_.Exception.Message)")}
        }
        if($cleanupErrors.Count){
            $entry.status='failed'
            $entry.message+= '; teardown: '+($cleanupErrors -join '; ')
            Write-Warning $entry.message
        }
        $results.Add([pscustomobject]$entry)
        [ordered]@{schemaVersion=1;scenarios=$results.ToArray();success=@($results|Where-Object status -ne 'passed').Count -eq 0}|
            ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $output 'report.json') -Encoding UTF8
    }
}
if(@($results|Where-Object status -ne 'passed').Count){throw "Game acceptance failed: $output"}
Write-Host "All selected real-game scenarios passed: $output"
