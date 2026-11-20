$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $PSScriptRoot 'modules/AuraAcceptanceCatalog.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'modules/AuraGameAcceptance.psm1') -Force
$fixture=Join-Path $repo ('output/acceptance-harness/'+[Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($fixture)|Out-Null
$path=Join-Path $fixture 'catalog.json'
$count=0
function Check([bool]$Passed,[string]$Name){if(-not $Passed){throw $Name};$script:count++}
function Reject([scriptblock]$Action,[string]$Pattern){
    $message=''
    try{& $Action|Out-Null}catch{$message=$_.Exception.Message}
    Check ($message -match $Pattern) "Expected rejection '$Pattern', got '$message'."
}
function Write-Catalog($Value){$Value|ConvertTo-Json -Depth 10|Set-Content -LiteralPath $path}
function Step($Id,$Dependencies){@{id=$Id;layer='behavior';kind='internal';path='fixture';why='Observable fixture contract';covers=@('fixture');requires=@($Dependencies);profiles=@('fast')}}
$catalog=@{schemaVersion=1;checks=@((Step 'build' @()),(Step 'left' @('build')),(Step 'right' @('build')),(Step 'release' @('left','right')))}
Write-Catalog $catalog
$plan=Get-AuraAcceptancePlan $repo $path fast @('release')
Check (($plan.Checks.id -join ',') -eq 'build,left,right,release') 'Dependency closure must order prerequisites once.'
Reject {Get-AuraAcceptancePlan $repo $path fast @('typo')} 'Unknown acceptance'
$catalog.checks[0].requires=@('release');Write-Catalog $catalog
Reject {Get-AuraAcceptancePlan $repo $path fast} 'cycle'
$catalog.checks[0].requires=@('missing');Write-Catalog $catalog
Reject {Get-AuraAcceptancePlan $repo $path fast} 'Unknown prerequisite'
$catalog.checks[0].requires=@();$catalog.checks[0].why='';Write-Catalog $catalog
Reject {Get-AuraAcceptancePlan $repo $path fast} 'Missing why'
$catalog.checks[0].why='A real reason';$catalog.checks[0].kind='script';$catalog.checks[0].path='../outside.ps1';Write-Catalog $catalog
Reject {Get-AuraAcceptancePlan $repo $path fast} 'escapes workspace'
Check ((Get-AuraAcceptanceStatus @()) -eq 'incomplete') 'Zero tests cannot pass.'
Check ((Get-AuraAcceptanceStatus @(@{status='passed'}) 1) -eq 'automated-passed-manual-pending') 'Manual gaps cannot be reported passed.'
Check ((Get-AuraAcceptanceStatus @(@{status='passed'},@{status='blocked'})) -eq 'failed') 'Blocked prerequisites fail the report.'
Reject {Assert-AuraGameProbeReport toolbox ([pscustomobject]@{success=$true;expected=@();cases=@();exercised=@();renderedPixels=$true})} 'Empty'
Reject {Assert-AuraGameProbeReport toolbox ([pscustomobject]@{success=$true;expected=@('one','two');cases=@('one');exercised=@('one');renderedPixels=$true})} 'not exercised'
Reject {Assert-AuraGameProbeReport skins ([pscustomobject]@{success=$true;checks=@()})} 'empty'
Reject {Assert-AuraGameProbeReport skins ([pscustomobject]@{success=$true;checks=@('anything')})} 'required'
Reject {Assert-AuraGameProbeReport archive ([pscustomobject]@{success=$false})} 'failed'
Reject {Assert-AuraGameProbeReport localization ([pscustomobject]@{success=$true;checks=@()})} 'Missing localization'
Reject {Assert-AuraGameProbeReport localization-solar ([pscustomobject]@{success=$true;checks=@();details=[pscustomobject]@{localizationSurfaces=[pscustomobject]@{}}})} 'Missing localization evidence'
Reject {Assert-AuraGameProbeReport masquerade ([pscustomobject]@{success=$true;checks=@()})} 'Missing native masquerade'
Reject {Assert-AuraGameProbeReport spirit ([pscustomobject]@{success=$true;checks=@()})} 'Missing Spirit native evidence'
Reject {Assert-AuraGameProbeReport content ([pscustomobject]@{success=$true;scenario='content';checks=@();error=$null})} 'Empty'
Reject {Assert-AuraGameProbeReport replay ([pscustomobject]@{success=$true;scenario='replay';checks=@('real native battle seals a Ready replay document');error=$null})} 'Missing single-player'
$roleProof=@('native battle uses the selected role: wuna','native disk save reload retains the role: wuna','next native battle restores the role: wuna')
Assert-AuraGameProbeReport roles-wuna ([pscustomobject]@{success=$true;scenario='wuna';checks=$roleProof;error=$null})
Check $true 'Role postconditions must remain independent strings.'
Reject {Assert-AuraGameProbeReport roles-wuna ([pscustomobject]@{success=$true;scenario='wuna';checks=$roleProof[0..1];error=$null})} 'next native battle'
$arguments=Convert-AuraAcceptanceArguments ([pscustomobject]@{SkipBuild=$true;Disabled=$false;UnityPath='$UnityPath'}) @{'$UnityPath'='D:/Unity/Unity.exe'}
Check (($arguments -join '|') -eq '-SkipBuild|-UnityPath|D:/Unity/Unity.exe') 'Boolean switches must not be coerced into placeholder paths.'
Reject {Convert-AuraAcceptanceArguments ([pscustomobject]@{Path='$GameDataDirectory'}) @{}} 'unavailable'
$profileRoot=Join-Path $fixture 'profile'
[IO.Directory]::CreateDirectory($profileRoot)|Out-Null
$before=Get-AuraAcceptanceProfileDigest $profileRoot
[IO.File]::WriteAllText((Join-Path $profileRoot 'save.json'),'changed')
Check ((Get-AuraAcceptanceProfileDigest $profileRoot) -ne $before) 'Profile creation must be detected after process exit.'
$plan=Get-AuraAcceptancePlan $repo (Join-Path $PSScriptRoot 'acceptance-catalog.json') comprehensive
Check ($plan.Checks[-1].layer -eq 'game') 'Real-game checks must follow publish prerequisites.'
$probeDirectory=Join-Path $fixture 'tools/FixtureProbe'
[IO.Directory]::CreateDirectory($probeDirectory)|Out-Null
[IO.Directory]::CreateDirectory((Join-Path $fixture 'tools/GameAcceptance'))|Out-Null
$probeSource=Join-Path $probeDirectory 'Probe.cs'
[IO.File]::WriteAllText($probeSource,'first probe behavior')
[IO.File]::WriteAllText((Join-Path $probeDirectory 'FixtureProbe.csproj'),'<Project />')
$probeBefore=@(Get-AuraGameProbeInputs $fixture @('tools/FixtureProbe/FixtureProbe.csproj'))|ConvertTo-Json -Compress
[IO.Directory]::CreateDirectory((Join-Path $probeDirectory 'obj'))|Out-Null
[IO.File]::WriteAllText((Join-Path $probeDirectory 'obj/generated.cs'),'generated build output')
Check ((@(Get-AuraGameProbeInputs $fixture @('tools/FixtureProbe/FixtureProbe.csproj'))|ConvertTo-Json -Compress) -eq $probeBefore) 'Generated build files must not invalidate the frozen probe inputs.'
[IO.File]::WriteAllText($probeSource,'changed probe behavior')
Check ((@(Get-AuraGameProbeInputs $fixture @('tools/FixtureProbe/FixtureProbe.csproj'))|ConvertTo-Json -Compress) -ne $probeBefore) 'Probe source mutation must invalidate the batch input receipt.'
Reject {Assert-AuraGameProbeReport battle-capture ([pscustomobject]@{success=$true;checks=@();trainingEligible=$false})} 'Missing battle capture evidence'
Reject {Assert-AuraGameProbeReport battle-difficulty ([pscustomobject]@{success=$true;checks=@();trainingEligible=$false})} 'Missing difficulty rule evidence'
Reject {Assert-AuraGameProbeReport battle-vitals ([pscustomobject]@{success=$true;checks=@();trainingEligible=$false})} 'Missing native vital evidence'
Reject {Assert-AuraGameProbeReport battle-end ([pscustomobject]@{success=$true;checks=@();trainingEligible=$false})} 'Missing battle-end evidence'
$actionProof=[pscustomobject]@{success=$true;trainingEligible=$false;checks=@('AuraToolsExp only','native world inputs captured for independent external comparison','presentation RNG verification restores the native source state','captured Unity and Mono presentation random transitions match')+@('card_2','card_1','perceivecard_1','card_1-with-buff'|ForEach-Object {'native action and ready boundary captured: '+$_});
    details=[pscustomobject]@{nativeWorldTransitions=12;independentComparisonsDeferred=$true;nativePlayerLoopChecks=1;nativeContinuationQueueChecks=1;nativeDelayChecks=40;ownedAsyncRuleChecks=1;
        nativeTaskCompletionChecks=1;nativeWaitUntilChecks=1;nativeWhenAnyChecks=1;nativeTaskPoolChecks=1;nativeCancellationChecks=1}}
Assert-AuraGameProbeReport battle-action $actionProof
Check $true 'Native capture is accepted only as an oracle awaiting independent comparison.'
foreach($name in @('nativeTaskCompletionChecks','nativeWaitUntilChecks','nativeWhenAnyChecks','nativeTaskPoolChecks','nativeCancellationChecks')){
    $actionProof.details.$name=0
    Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'Incomplete native task ownership evidence'
    $actionProof.details.$name=1
}
$actionProof.details.nativeDelayChecks=36
Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'Incomplete native async'
$actionProof.details.nativeDelayChecks=40;$actionProof.details.nativeWorldTransitions=11
Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'Incomplete native transition'
$actionProof.details.nativeWorldTransitions=12;$actionProof.details.independentComparisonsDeferred=$false
Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'Incomplete native transition'
$actionProof.details.independentComparisonsDeferred=$true;$actionProof.trainingEligible=$true
Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'false qualification'
$ids=@('card_2','card_1','perceivecard_1','card_1-with-buff','intent-execute','intent-end-round','intent-update-cooldowns','intent-plan','state-NoAction','state-Default','lifecycle','enemy-death')
$worldProof=[pscustomobject]@{schemaVersion=1;kind='independent-world-comparison';success=$true;qualified=$false;trainingEligible=$false;nativeOutcomeInjected=$false;
    cases=@($ids|ForEach-Object {[pscustomobject]@{id=$_;success=$true;differences=0;geometryPassed=$true;restores=1;instructions=10;phases=2;sourceUnchanged=$true;boundary='Action'}})}
Assert-AuraWorldComparisonReport $worldProof
Check $true 'Independent comparison requires all 12 scoped transitions.'
foreach($id in $ids){
    $case=$worldProof.cases|Where-Object id -eq $id
    $case.differences=1;Reject {Assert-AuraWorldComparisonReport $worldProof} 'Incomplete independent evidence';$case.differences=0
}
foreach($field in @('restores','instructions','phases')){
    $worldProof.cases[0].$field=0;Reject {Assert-AuraWorldComparisonReport $worldProof} 'Incomplete independent evidence';$worldProof.cases[0].$field=1
}
foreach($field in @('geometryPassed','sourceUnchanged','success')){
    $worldProof.cases[0].$field=$false;Reject {Assert-AuraWorldComparisonReport $worldProof} 'Incomplete independent evidence';$worldProof.cases[0].$field=$true
}
$worldProof.cases[0].boundary='PostAction';Reject {Assert-AuraWorldComparisonReport $worldProof} 'Incomplete independent evidence';$worldProof.cases[0].boundary='Action'
$worldProof.cases[0].id='duplicate';Reject {Assert-AuraWorldComparisonReport $worldProof} 'Incomplete independent transition inventory';$worldProof.cases[0].id='card_2'
$worldProof.nativeOutcomeInjected=$true;Reject {Assert-AuraWorldComparisonReport $worldProof} 'false qualification';$worldProof.nativeOutcomeInjected=$false
$worldProof.trainingEligible=$true;Reject {Assert-AuraWorldComparisonReport $worldProof} 'false qualification';$worldProof.trainingEligible=$false
$worldProof.qualified=$true;Reject {Assert-AuraWorldComparisonReport $worldProof} 'false qualification';$worldProof.qualified=$false
$worldProof.success=$false;Reject {Assert-AuraWorldComparisonReport $worldProof} 'Incomplete independent comparison';$worldProof.success=$true
$ordinaryBoundaries=@('ordinary-retrieval-open','ordinary-retrieval-cancelled','ordinary-retrieval-confirmed',
    'ordinary-before-defence','ordinary-defence','ordinary-before-targeted-attack','ordinary-targeted-attack',
    'ordinary-before-first-turn-end','ordinary-next-player-turn','ordinary-first-death')
$ordinaryProof=[pscustomobject]@{schemaVersion=1;kind='independent-ordinary-combat-comparison';success=$true;qualified=$false;trainingEligible=$false;nativeOutcomeInjected=$false;
    cases=@('ordinary-complete','ordinary-handback','ordinary-defeat'|ForEach-Object {[pscustomobject]@{id=$_;success=$true;differences=0;sourceUnchanged=$true;
        boundary='BattleSettlement';restores=2;terminalDifferences=0;nativeMapReady=$true;
        boundaryComparisons=@($ordinaryBoundaries|ForEach-Object {[pscustomobject]@{id=$_;differences=0}});
        boundaryChecks=[pscustomobject]@{nativeHandWindowRejected=$true;nativeHandWindowRetainedOwnership=$true}}})}
Assert-AuraWorldComparisonReport $ordinaryProof
Check $true 'Ordinary comparison requires recorded victory, native handback and defeat.'
$ordinaryProof.cases[1].boundaryChecks.nativeHandWindowRetainedOwnership=$false
Reject {Assert-AuraWorldComparisonReport $ordinaryProof} 'native ownership'
$ordinaryProof.cases[1].boundaryChecks.nativeHandWindowRetainedOwnership=$true
$ordinaryProof.cases[0].boundaryComparisons[-1].differences=1
Reject {Assert-AuraWorldComparisonReport $ordinaryProof} 'independent ordinary comparison'
$ordinaryProof.cases[2].boundary='PostAction'
Reject {Assert-AuraWorldComparisonReport $ordinaryProof} 'independent ordinary comparison'
$ordinaryProof.cases[2].boundary='BattleSettlement'
$ordinaryProof.cases[0].boundaryComparisons[-1].differences=0
$evergreenProof=$ordinaryProof|ConvertTo-Json -Depth 10|ConvertFrom-Json
$evergreenProof|Add-Member NoteProperty ordinaryFixtureLevel 'level_10008'
$evergreenComplete=$evergreenProof.cases[0]
$evergreenComplete|Add-Member NoteProperty finalEnemyRemoved $true
$evergreenComplete.boundaryComparisons=@($evergreenComplete.boundaryComparisons|Where-Object id -ne 'ordinary-first-death')+
    @('ordinary-evergreen-applied','ordinary-evergreen-before-tick','ordinary-evergreen-after-tick'|ForEach-Object {[pscustomobject]@{id=$_;differences=0}})
$evergreenHandback=$evergreenProof.cases[1].boundaryChecks
$evergreenHandback|Add-Member NoteProperty unverifiedDeckRejected $true
$evergreenHandback|Add-Member NoteProperty unverifiedRosterRejected $true
Reject {Assert-AuraWorldComparisonReport $evergreenProof} 'transition inventory'
$expiry=[pscustomobject]@{id='ordinary-evergreen-expiry';success=$true;sourceUnchanged=$true;differences=0;boundary='Action';evergreenExpired=$true}
$evergreenProof.cases=@($evergreenProof.cases[0],$evergreenProof.cases[1],$expiry,$evergreenProof.cases[2])
Assert-AuraWorldComparisonReport $evergreenProof
Check $true 'Evergreen comparison accepts the observed application, tick and expiry.'
$expiry.evergreenExpired=$false
Reject {Assert-AuraWorldComparisonReport $evergreenProof} 'Missing evergreen expiry'
$drawProof=$ordinaryProof|ConvertTo-Json -Depth 10|ConvertFrom-Json
$drawProof|Add-Member NoteProperty ordinaryFixtureLevel 'level_10007'
$drawProof|Add-Member NoteProperty ordinaryFixtureVariant 'card-3'
$drawProof.cases[1].boundaryChecks|Add-Member NoteProperty unmodifiedDeckRejected $true
Reject {Assert-AuraWorldComparisonReport $drawProof} 'independent ordinary comparison'
$drawProof.cases[0].boundaryComparisons+=@('ordinary-before-draw-card','ordinary-after-draw-card'|ForEach-Object {[pscustomobject]@{id=$_;differences=0}})
Assert-AuraWorldComparisonReport $drawProof
Check $true 'Draw card comparison accepts the paired boundaries and rejects the unmodified deck.'
$drawProof.cases[1].boundaryChecks.unmodifiedDeckRejected=$false
Reject {Assert-AuraWorldComparisonReport $drawProof} 'unmodified ordinary deck'
$drawProof.ordinaryFixtureLevel='level_10008'
Reject {Assert-AuraWorldComparisonReport $drawProof} 'Unknown independent ordinary combat fixture variant'
$beforeJson=@(Get-AuraGameProbeInputs $fixture @('tools/FixtureProbe/FixtureProbe.csproj'))|ConvertTo-Json -Compress
[IO.File]::WriteAllText((Join-Path $probeDirectory 'roots.json'),'{}')
Check ((@(Get-AuraGameProbeInputs $fixture @('tools/FixtureProbe/FixtureProbe.csproj'))|ConvertTo-Json -Compress) -ne $beforeJson) 'Embedded root contracts must enter the probe source identity.'
Write-Host "Acceptance harness passed $count behavior checks."
