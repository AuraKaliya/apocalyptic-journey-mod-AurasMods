param([Parameter(Mandatory)][string]$EvidenceDirectory,[Parameter(Mandatory)][string]$OutputDirectory,[string]$Configuration='Release')
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$evidence=(Resolve-Path -LiteralPath $EvidenceDirectory).Path
$publication=Get-Content -LiteralPath (Join-Path $repo "artifacts/shared-release/$Configuration/AuraToolsExp/shared-package-manifest.json") -Raw|ConvertFrom-Json
$receipt=Get-Content -LiteralPath (Join-Path $evidence 'probe-receipt.json') -Raw|ConvertFrom-Json
if($receipt.packageTransactionId -ne $publication.transactionId){throw 'The native evidence and selected candidate package differ.'}
$inputs=Get-Content -LiteralPath (Join-Path $repo "artifacts/shared-release/$Configuration/AuraToolsExp/build-input.json") -Raw|ConvertFrom-Json
if($inputs.fingerprint -ne $publication.inputFingerprint){throw 'The published source receipt differs.'}
$coreInputs=@($inputs.files|Where-Object { $_.path -like 'AuraToolsExp.BattleCore/*' -and $_.path -match '\.(cs|csproj|props|targets)$' })
if($coreInputs.Count -lt 1){throw 'No pure-core source identity was published.'}
foreach($file in $coreInputs){if((Get-FileHash -LiteralPath (Join-Path $repo $file.path)).Hash -ne $file.sha256){throw "Pure-core source changed since native publication: $($file.path)"}}
$currentCore=@(Get-ChildItem -LiteralPath (Join-Path $repo 'AuraToolsExp.BattleCore') -Recurse -File|Where-Object {$_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and $_.Extension -in @('.cs','.csproj','.props','.targets')}|ForEach-Object {$_.FullName.Substring($repo.Length+1).Replace('\','/')})
if(@(Compare-Object $currentCore @($coreInputs.path)).Count -ne 0){throw 'Pure-core source inventory changed since publication.'}
& dotnet build (Join-Path $repo 'tools/AuraToolsWorldProbe/AuraToolsWorldProbe.csproj') -c $Configuration --nologo
if($LASTEXITCODE -ne 0){throw 'Independent world comparison compilation failed.'}
& dotnet (Join-Path $repo "tools/AuraToolsWorldProbe/bin/$Configuration/net8.0/AuraToolsWorldProbe.dll") --batch $evidence $OutputDirectory
if($LASTEXITCODE -ne 0){throw "Independent world comparisons failed: $OutputDirectory"}
$result=Get-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Raw|ConvertFrom-Json
if(-not $result.success -or $result.trainingEligible -ne $false -or $result.nativeOutcomeInjected -ne $false -or @($result.cases).Count -ne 12){throw 'Incomplete independent world comparison receipt.'}
Write-Host 'Independent native world comparisons passed: 12 transitions.'
