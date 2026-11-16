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
$actionProof=[pscustomobject]@{success=$true;trainingEligible=$false;checks=@('AuraToolsExp only','action prediction leaves the native source snapshot unchanged: card_1','action prediction leaves the native source snapshot unchanged: card_2',
    'independent card action reaches the next native decision state: card_1','independent card action reaches the next native decision state: card_2',
    'action path advances its own programs events commands and completion fences','presentation RNG verification restores the native source state','captured Unity and Mono presentation random transitions match','native State command uses reliable action transport',
    'live async capture retains continuation targets awaiter references and cancellation identities without executing them');
    details=[pscustomobject]@{independentActions=@('card_2','card_1','perceivecard_1','card_1-with-buff')|ForEach-Object {[pscustomobject]@{label=$_;differences=0;restores=1;renderGeometry=[pscustomobject]@{fields=6;maxPixelDelta=0.01;tolerancePixels=1}}};
        independentIntents=@('execute','end-round','update-cooldowns','plan')|ForEach-Object {[pscustomobject]@{operation=$_;differences=0;restores=1}};
        independentLifecycle=[pscustomobject]@{differences=0;restores=1;delayMilliseconds=200;pendingWork=0;sourceUnchanged=$true};
        independentEnemyDeath=[pscustomobject]@{differences=0;restores=1;pendingWork=0};
        nativePlayerLoopChecks=1;nativeContinuationQueueChecks=1;nativeDelayChecks=36;ownedAsyncRuleChecks=1;
        nativeTaskCompletionChecks=1;nativeWaitUntilChecks=1;nativeWhenAnyChecks=1;nativeTaskPoolChecks=1;nativeCancellationChecks=1;
        independentStateCommands=@('NoAction','Default')|ForEach-Object {[pscustomobject]@{state=$_;differences=0;restores=1}}}}
Assert-AuraGameProbeReport battle-action $actionProof
Check $true 'All four saved action and BUFF postconditions are required.'
foreach($name in @('nativeTaskCompletionChecks','nativeWaitUntilChecks','nativeWhenAnyChecks','nativeTaskPoolChecks','nativeCancellationChecks')){
    $actionProof.details.$name=0
    Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'Incomplete native task ownership evidence'
    $actionProof.details.$name=1
}
$actionProof.details.nativeDelayChecks=35
Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'Incomplete native async'
$actionProof.details.nativeDelayChecks=36;$actionProof.details.ownedAsyncRuleChecks=0
Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'Incomplete native async'
$actionProof.details.ownedAsyncRuleChecks=1
$actionProof.details.independentActions[2].differences=1
Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'Incomplete saved action'
$actionProof.details.independentActions[2].differences=0;$actionProof.details.independentActions[3].restores=0
Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'Incomplete saved action'
$actionProof.details.independentActions[3].restores=1;$actionProof.details.independentActions[3].label='card_1'
Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'Incomplete saved action'
$actionProof.details.independentActions[3].label='card_1-with-buff';$actionProof.trainingEligible=$true
Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'false full-rule qualification'
$actionProof.trainingEligible=$false;$actionProof.details.independentActions[0].renderGeometry.maxPixelDelta=2
Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'render-only geometry'
$actionProof.details.independentActions[0].renderGeometry.maxPixelDelta=0.01;$actionProof.details.independentIntents[2].differences=1
Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'Incomplete saved enemy'
$actionProof.details.independentIntents[3].restores=1;$actionProof.details.independentIntents[2].differences=0;$actionProof.details.independentLifecycle.pendingWork=1
Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'Incomplete saved resurrection'
$actionProof.details.independentLifecycle.pendingWork=0;$actionProof.details.independentEnemyDeath.differences=1
Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'Incomplete saved final-death'
$actionProof.details.independentIntents[2].differences=0;$actionProof.details.independentIntents[3].restores=0
Reject {Assert-AuraGameProbeReport battle-action $actionProof} 'Incomplete saved enemy'
Write-Host "Acceptance harness passed $count behavior checks."
