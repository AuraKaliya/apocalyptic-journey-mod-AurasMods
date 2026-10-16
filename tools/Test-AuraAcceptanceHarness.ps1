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
Write-Host "Acceptance harness passed $count behavior checks."
