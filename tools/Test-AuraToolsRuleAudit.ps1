param([string]$Configuration='Release')
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
& dotnet run --project (Join-Path $PSScriptRoot 'AuraToolsRuleAudit/AuraToolsRuleAudit.csproj') -c $Configuration -- --self-test
if($LASTEXITCODE -ne 0){throw 'Rule audit behavioral checks failed.'}
Import-Module (Join-Path $PSScriptRoot 'modules/AuraToolsRuleIsolation.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'modules/AuraGameFixtureLifecycle.psm1') -Force
$testRoot=Join-Path $repo ('output/rule-audit-tests/'+[Guid]::NewGuid().ToString('N'))
$source=Join-Path $testRoot 'steamapps/common/Game/Game_Data'
$fixtures=Join-Path $testRoot 'fixtures'
$fixture=Join-Path $fixtures ([Guid]::NewGuid().ToString('N').Substring(0,12))
$report=Join-Path $testRoot 'evidence'
$sourceMod=Join-Path $source 'Mods/InstalledExtension'
[IO.Directory]::CreateDirectory($sourceMod)|Out-Null
[IO.File]::WriteAllText((Join-Path $sourceMod '.workshop-id'),'42')
[IO.File]::WriteAllText((Join-Path $sourceMod 'ModConfig.json'),'{"ModName":"InstalledExtension","ModAuthor":"User","Enabled":true}')
$original=(Get-FileHash -LiteralPath (Join-Path $sourceMod 'ModConfig.json')).Hash
foreach($id in @('42','99')){[IO.Directory]::CreateDirectory((Join-Path $testRoot "steamapps/workshop/content/3709430/$id"))|Out-Null}
Initialize-AuraGameFixture $fixture $fixtures $report $source $repo
$data=Join-Path $fixture 'Game_Data';$probe=Join-Path $data 'Mods/Audit'
[IO.Directory]::CreateDirectory($probe)|Out-Null
[IO.File]::WriteAllText((Join-Path $probe 'ModConfig.json'),'{"ModName":"Audit","ModAuthor":"Local","Enabled":true}')
$count=0
function Check([bool]$Condition,[string]$Reason){if(-not $Condition){throw $Reason};$script:count++}
try{
    Initialize-AuraToolsRuleIsolation $data $source $report
    $policy=Get-Content -LiteralPath (Join-Path $report 'mod-isolation-input.json') -Raw|ConvertFrom-Json
    Check (($policy.disabledWorkshopIds -join ',') -eq '42,99') 'Installed and cached subscriptions must be combined and deduplicated.'
    Check ($policy.allowedMods.Count -eq 1 -and $policy.allowedMods[0].id -eq 'Audit.Local') 'Disabled subscription stubs must not enter the allowed load set.'
    foreach($id in @('42','99')){
        $stub=Join-Path $data "Mods/DisabledWorkshop-$id"
        Check ((Get-Content -LiteralPath (Join-Path $stub '.workshop-id') -Raw).Trim() -eq $id) 'Native marker identity must bind the destination before synchronization.'
        Check ((Get-Content -LiteralPath (Join-Path $stub 'ModConfig.json') -Raw|ConvertFrom-Json).Enabled -eq $false) 'Native synchronization must find an existing disabled state.'
    }
    Check ((Get-FileHash -LiteralPath (Join-Path $sourceMod 'ModConfig.json')).Hash -eq $original) 'Installed user configuration was modified.'
    Check ($policy.unknownLoadedModPolicy -eq 'reject' -and $policy.nativeAssembliesModified -eq $false) 'Unknown modules cannot be accepted as native inputs.'
    $rejected=$false
    try{Initialize-AuraToolsRuleIsolation $data $source (Join-Path $testRoot 'wrong-evidence')}catch{$rejected=$true}
    Check $rejected 'Mismatched fixture ownership must reject before writes.'
    Check (-not(Test-Path -LiteralPath (Join-Path $testRoot 'wrong-evidence'))) 'Rejected ownership check created an unrelated output.'
}finally{
    $cleanup=Remove-AuraGameFixture -Fixture $fixture -FixtureRoot $fixtures -ReportDirectory $report -GameDataDirectory $source
    if($cleanup.status -ne 'removed'){throw 'Rule isolation test fixture did not clean up.'}
}
Write-Host "Rule fixture isolation passed $count behavior checks."
