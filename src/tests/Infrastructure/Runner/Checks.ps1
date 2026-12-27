param([string]$Sandbox)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath '.').Path
. ./tools/Test/Catalog.ps1
. ./tools/Test/Selection.ps1
. ./tools/Test/Execution.ps1
function Assert-Runner($value,$message){if(!$value){throw $message}}
function Assert-Rejection([scriptblock]$operation){
    try {& $operation} catch {return}
    throw "Expected rejection of $operation"
}
$cases=@(Get-TestCatalog)
Assert-TestCatalog $cases
# Evaluate all production and test inputs independently of the current diff.
$sources=@(foreach($dir in 'src/Core','src/Foundation','src/Mods','src/tests','src/resource/Terrias','src/resource/AuraTools'){
    $filter=if($dir.StartsWith('src/resource/')){'*.csv'}else{'*.cs'}
    foreach($f in Get-ChildItem -LiteralPath $dir -File -Recurse -Filter $filter){
        [IO.Path]::GetRelativePath($root,$f.FullName).Replace('\','/')
    }
})
$coverage=Select-TestCases $cases -Paths $sources -ByChange
Assert-Runner (!$coverage.Unmatched.Count) ("No automatic case for "+($coverage.Unmatched -join ', '))
foreach($pair in @{
    'src/Core/Hosting/RuntimeClock.cs'='scheduler,modes,wallets,projection,shop,cards,collection,workshop'
    'src/Core/Networking/Commands/NetworkReceiptPoll.cs'='actions,masquerade,modes,endless-abyss,shop'
    'src/Core/Adventure/Modes/NativeWriteReceipt.cs'='shop,solar-preparation,masquerade,collection,endless-abyss,modes'
    'src/Core/Combat/Careers/CareerPaidActions.cs'='cards,olimya'
    'src/Core/Companions/Intents/CompanionIntentExecution.cs'='projection,elements'
    'src/Mods/Terrias/Companions/ProjectionIntents.cs'='projection'
    'src/resource/Terrias/Data/CardPack/terrias.csv'='tables,rewards'
    'src/resource/Terrias/Text/RoleData/solar_memory.csv'='tables,solar-preparation'
}.GetEnumerator()){
    $single=Select-TestCases $cases -Paths $pair.Key -ByChange
    foreach($consumer in $pair.Value.Split(',')){
        Assert-Runner ($consumer -in $single.Selected.Name) "Missing $consumer for $($pair.Key)"
    }
}
Assert-Rejection {Assert-TestCatalog ($cases+$cases[0])}
# The change set lists deleted and added paths independently, even for a rename.
$renamed=Select-TestCases $cases -ByChange -Paths @('src/Core/Combat/Careers/CareerPaidFormer.cs','src/Core/Companions/Intents/CompanionIntentMoved.cs')
Assert-Runner (!$renamed.Unmatched.Count -and 'olimya' -in $renamed.Selected.Name -and 'cards' -in $renamed.Selected.Name -and
    'projection' -in $renamed.Selected.Name -and 'elements' -in $renamed.Selected.Name) 'A move lost the original or new consumer'
$deleted=Select-TestCases $cases -ByChange -Paths 'src/resource/Terrias/Text/RoleData/deleted.csv'
Assert-Runner ('tables' -in $deleted.Selected.Name -and 'content' -in $deleted.Selected.Name) 'Deleted text table did not recheck its pair'
Assert-Rejection {Select-TestCases $cases -Names 'absent'}
$one=Select-TestCases $cases -Paths 'src/Mods/Terrias/Roles/WunaSolar.cs' -ByChange
Assert-Runner ($one.Selected.Count -eq 2 -and 'wuna' -in $one.Selected.Name -and 'content-ownership' -in $one.Selected.Name) 'A single role leaked to unrelated tests'
$resources=@(foreach($product in 'Terrias','AuraTools'){
    (Get-Content -Raw -LiteralPath "src/Mods/$product/Package/Product.json" | ConvertFrom-Json).resources.source
})
$inputs=@($resources | Sort-Object -Unique)
$assets=Select-TestCases $cases -Paths $inputs -ByChange
foreach($name in 'content-ownership','release'){
    $hit=@(($assets.Selected | Where-Object Name -eq $name).Matches | Sort-Object -Unique)
    Assert-Runner ($hit.Count -eq $inputs.Count -and !(Compare-Object $inputs $hit)) "Declared resource missing from $name"
}
foreach ($path in 'src/Mods/Terrias/Package/Product.json','src/Mods/AuraTools/Package/Product.json',
    'src/Mods/AuraTools/Tools/Settings/Directory.json','src/resource/AuraTools/Resources/Media/Skins/removed.png',
    'src/resource/UnityProject/Assets/Terrias/GUI/New.cs','src/Core/Public/Content/New.cs','tools/Verification/ContentOwnership/Scan.cs',
    'src/Core/Public/Aura.Core.Api.csproj','src/Foundation/Aura.Foundation.csproj','tools/Knowledge/Books.targets'){
    $choice=Select-TestCases $cases -Paths $path -ByChange
    Assert-Runner ('content-ownership' -in $choice.Selected.Name) "Ownership not selected for $path"
}
foreach ($path in 'src/resource/AuraTools/Resources/Media/Skins/unknown.png','src/resource/Terrias/Resources/Nebula/new.png'){
    $choice=Select-TestCases $cases -Paths $path -ByChange
    Assert-Runner ('release' -in $choice.Selected.Name) "Unlisted delivery input missed by packaging $path"
}
$uncategorized='src/Mods/Terrias/Nebula/Example.cs'
$choice=Select-TestCases $cases -Paths $uncategorized -ByChange
Assert-Runner ('content-ownership' -in $choice.Selected.Name -and $uncategorized -in $choice.Unmatched) 'Architecture hid a missing consumer'
$api=Select-TestCases $cases -Paths 'src/Core/Public/Combat/Careers/CareerRules.cs' -ByChange
Assert-Runner ($api.Selected.Name -contains 'wuna' -and $api.Selected.Name -contains 'projection' -and $api.Selected.Name -notcontains 'shop') 'Career consumer selection'
$media=Select-TestCases $cases -Paths 'src/Core/Presentation/Media/Resources/MediaFile.cs' -ByChange
Assert-Runner ($media.Selected.Name -contains 'unity-resources' -and $media.Selected.Name -contains 'resource-lifetime') 'Resource lifetime must include the Editor probe in the plan'
$battle=Select-TestCases $cases -Paths 'src/Core/Presentation/Media/NativeCardDeparture.cs' -ByChange
Assert-Runner ($battle.Selected.Name -contains 'unity-resources' -and $battle.Selected.Name -contains 'views-and-input') 'Card exit needs both live Unity materials and offline scope checks'
$media=Select-TestCases $cases -Names 'unity-resources'
Assert-Runner ((Get-ProductionTargets @() $media.Selected) -contains 'src/Core/Aura.Core.csproj') 'The Editor probe must test the current Core build'
$common=Select-TestCases $cases -Paths 'src/resource/UnityProject/Assets/Editor/GUI/PresetGuide.cs' -ByChange
Assert-Runner ($common.Selected.Name -contains 'components' -and $common.Selected.Name -contains 'unity-components' -and
    $common.Selected.Name -notcontains 'unity') 'Component changes must select the correct Editor suite'
$market=Select-TestCases $cases -Paths 'src/resource/UnityProject/Assets/Core/GUI/MarketInventory.cs' -ByChange
Assert-Runner ($market.Selected.Name -contains 'shop' -and $market.Selected.Name -contains 'unity-studio') 'Market changes must include Play Mode selection and transaction checks'
$offline=Select-TestCases $cases -Paths 'src/resource/Core/GUI/Manifests/Common.json' -ByChange -Offline
Assert-Runner ($offline.Selected.Name -contains 'components' -and $offline.Selected.Name -notcontains 'unity-components') 'Offline component selection launched the Editor'
$none=Select-TestCases $cases -Paths 'src/UnknownFuture.cs' -ByChange
Assert-Runner (!$none.Selected.Count -and $none.Unmatched.Count -eq 1) 'No coverage must be visible'
$added=Select-TestCases $cases -Paths 'src/UnknownFuture.cs' -ByChange -Extra 'wallets'
Assert-Runner ($added.Selected.Count -eq 1 -and $added.Selected[0].Reason -eq 'Supplement') 'Review supplement'
Assert-Rejection {Assert-TestResult @{Code=0;Output='PASS wrong'} expected}
Assert-Rejection {Assert-TestResult @{Code=1;Output='PASS expected'} expected}
Assert-TestResult @{Code=73;Output=''} interrupt 73
Assert-TestResult @{Code=0;Output="other`nPASS expected`n"} expected
$token=Split-Path $Sandbox -Leaf
$parent=Split-Path $Sandbox -Parent
Assert-Rejection {Assert-TestDirectory $parent $parent $token}
Assert-Rejection {Assert-TestDirectory $parent $Sandbox '../'}
$null=Assert-TestDirectory $parent $Sandbox $token
$log=Join-Path $Sandbox 'timeout.log'
try{
    Invoke-TestProcess (Get-Process -Id $PID).Path @('-NoProfile','-Command','Start-Sleep -Seconds 12') $log 1
    throw 'Timeout was ignored'
} catch {if($_.Exception.Message -notlike 'Timeout after*'){throw}}
foreach ($c in $cases) {
    if($c.Runner -notin 'Manual','Special' -and !(Test-Path -LiteralPath (Get-RunnerProject $c.Runner))){throw "Missing project $($c.Runner)"}
}

foreach($script in Get-ChildItem 'tools/Test' -Filter '*.ps1'){
    $parseErrors=$null
    $null=[Management.Automation.Language.Parser]::ParseFile($script.FullName,[ref]$null,[ref]$parseErrors)
    if($parseErrors.Count){throw "Cannot parse $script $parseErrors"}
}
$filtered=Select-TestCases $cases -Paths 'src/Mods/Terrias/Roles/WunaSolar.cs' -ByChange -Product AuraTools -Extra wallets
Assert-Runner ($filtered.Unmatched.Count -eq 1 -and $filtered.Selected.Count -eq 1) 'Filtered cases cannot count as run'
$direct=@(Get-ProductionTargets @('src/Core/Public/Adventure/Modes/OrdinaryStart.cs') @())
Assert-Runner ($direct -contains 'src/Mods/AuraTools/AuraTools.Runtime.csproj') 'API consumer was not compiled'
foreach($name in 'records','workshop','diagnostics'){
    $consumer=Select-TestCases $cases -Names $name
    Assert-Runner ((Get-ProductionTargets @() $consumer.Selected) -contains 'src/Mods/AuraTools/AuraTools.Runtime.csproj') "Missing UI consumer for $name"
}
$plan=Select-TestCases $cases -Names 'custom-start'
$direct=@(Get-ProductionTargets @() $plan.Selected)
Assert-Runner ($direct.Count -eq 1 -and $direct[0] -like '*/AuraTools.Runtime.csproj') 'Unrelated product included'
$targets=@(Get-ProductionTargets @('Directory.Build.props') @())
Assert-Runner ($targets.Count -eq 1 -and $targets[0] -eq 'AuraMods.sln') 'Shared build input lost'
$file=Join-Path $Sandbox 'Sample.dll'
[IO.File]::WriteAllText($file,'new')
$expected=@{Sample=(Get-FileHash $file).Hash}
Assert-SharedBinaries $expected $Sandbox
[IO.File]::WriteAllText($file,'old')
Assert-Rejection {Assert-SharedBinaries $expected $Sandbox}
$wrong=Select-TestCases $cases -Scope 'Core.Unknown' -Extra 'wallets'
Assert-Runner ($wrong.PrimaryCount -eq 0 -and $wrong.Selected.Count -eq 1) 'A supplement disguised an empty scope'
$overlap=Select-TestCases $cases -Names 'wallets' -Extra 'wallets'
Assert-Runner ($overlap.PrimaryCount -eq 1 -and $overlap.Selected.Count -eq 1) 'Supplement must not shadow main selection'
foreach($path in 'src/Core/Public/Companions/Collection/CompanionRosterBootstrap.cs','src/resource/Terrias/Resources/Companions/spirit-training.json'){
    $picked=Select-TestCases $cases -Paths $path -ByChange
    Assert-Runner ($picked.Selected.Name -contains 'initial-roster') 'Initial grant input was missed'
}
$decision=Select-TestCases $cases -Paths 'src/Core/Hosting/Bootstrap/WorkshopStartupDecision.cs' -ByChange
Assert-Runner ($decision.Selected.Name -contains 'consistency') 'Workshop decision has no executed check'
$plan=& ./tools/Test/Test.ps1 -Plan -Scope Core.GUI -Json | ConvertFrom-Json
Assert-Runner (($plan.Selected | Where-Object Name -eq 'unity').Manual -and $plan.RunnerProjects.Count) 'Plan must show editor opt-in and runner projects'
Assert-Rejection {& ./tools/Test/Test.ps1 -Scope Core.Unknown -IncludeCase wallets}
$report=Join-Path $Sandbox 'prior.json'
foreach($status in 'Blocked','Failed'){
    $row=@{id='Architecture.dependencies';matches=@('Directory.Build.props');status=$status}
    @{configuration='Debug';inputs=@('Directory.Build.props');results=@($row)} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $report
    $retry=& ./tools/Test/Test.ps1 -Plan -Failed -Report $report -Json | ConvertFrom-Json
    Assert-Runner ($retry.BuildTargets -contains 'AuraMods.sln' -and $retry.Selected[0].Matches -contains 'Directory.Build.props') 'Lost build dependency on retry'
    Assert-Rejection {& ./tools/Test/Test.ps1 -Failed -Report $report -Product AuraTools -IncludeCase wallets}
}
. ./src/tests/Performance/Measure-Frames.ps1
$csv=Join-Path $Sandbox 'frames.csv'
@('Scene,Phase,Setup,FrameMs','Battle,Cold,Native,10','Battle,Cold,Both,10','Battle,Cold,Both,30','Battle,Warm,Both,6') | Set-Content -LiteralPath $csv
$samples=(Measure-FrameCapture $csv).Samples
Assert-Runner ($samples.Count -eq 3 -and $samples[1].MedianMs -eq 20 -and $samples[1].P95DeltaFromNativeMs -eq 20 -and $null -eq $samples[2].P95DeltaFromNativeMs) 'Bad frame statistics or phase mismatch'
Add-Content -LiteralPath $csv -Value 'Battle,Cold,Both,NaN'
Assert-Rejection {Measure-FrameCapture $csv}
