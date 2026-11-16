Set-StrictMode -Version Latest

# The native loader synchronizes Workshop subscriptions BEFORE ModInitialize.
# Its supported copy path preserves Enabled from a destination identified by
# .workshop-id. Seed disabled destinations in the owned fixture, then require an
# exact runtime allowlist. A newly downloaded subscription fails that allowlist;
# it can never silently become native evidence. No installed config is changed.
function Initialize-AuraToolsRuleIsolation {
    param([string]$FixtureData,[string]$SourceData,[string]$ReportDirectory)
    $fixture=[IO.Path]::GetFullPath($FixtureData).TrimEnd('\','/')
    $source=[IO.Path]::GetFullPath($SourceData).TrimEnd('\','/')
    $report=[IO.Path]::GetFullPath($ReportDirectory).TrimEnd('\','/')
    $mapping=Get-Content -LiteralPath (Join-Path (Split-Path -Parent $fixture) 'acceptance-fixture.json') -Raw|ConvertFrom-Json
    if($fixture -eq $source -or $mapping.gameData -ne $fixture -or $mapping.sourceGameData -ne $source -or $mapping.reportDirectory -ne $report){throw 'Rule isolation requires an owned fixture with matching source and report paths.'}
    $mods=Join-Path $fixture 'Mods'
    $allowed=@(Get-ChildItem -LiteralPath $mods -Directory|ForEach-Object {
        $config=Get-Content -LiteralPath (Join-Path $_.FullName 'ModConfig.json') -Raw|ConvertFrom-Json
        if(-not $config.Enabled){throw 'Only declared enabled inputs may precede rule isolation.'}
        [ordered]@{directory=$_.FullName;id=($config.ModName+'.'+$config.ModAuthor);files=@(
            Get-ChildItem -LiteralPath $_.FullName -File -Recurse|Sort-Object FullName|ForEach-Object {
                [ordered]@{path=$_.FullName;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash}
            })}
    })
    $ids=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $inputs=[Collections.Generic.List[object]]::new()
    $installedMods=Join-Path $source 'Mods'
    if(Test-Path -LiteralPath $installedMods){
        foreach($dir in Get-ChildItem -LiteralPath $installedMods -Directory){
            $marker=Join-Path $dir.FullName '.workshop-id'
            if(Test-Path -LiteralPath $marker){
                $id=[IO.File]::ReadAllText($marker).Trim()
                if($id -notmatch '^[1-9][0-9]*$'){throw 'Invalid installed Workshop identity.'}
                [void]$ids.Add($id)
                $inputs.Add([ordered]@{path=$marker;sha256=(Get-FileHash -LiteralPath $marker).Hash})
            }
        }
    }
    $steamApps=Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $source))
    $workshop=Join-Path $steamApps 'workshop/content/3709430'
    if(Test-Path -LiteralPath $workshop){
        foreach($dir in Get-ChildItem -LiteralPath $workshop -Directory){
            if($dir.Name -match '^[1-9][0-9]*$'){[void]$ids.Add($dir.Name)}
        }
    }
    foreach($id in @($ids|Sort-Object)){
        $target=Join-Path $mods ('DisabledWorkshop-'+$id)
        if(Test-Path -LiteralPath $target){throw 'Workshop isolation destination already exists.'}
        [IO.Directory]::CreateDirectory($target)|Out-Null
        [IO.File]::WriteAllText((Join-Path $target '.workshop-id'),$id)
        [ordered]@{ModName=('DisabledWorkshop-'+$id);ModAuthor='Aura acceptance';ModVersion='0';Enabled=$false;Dependencies=@()}|
            ConvertTo-Json|Set-Content -LiteralPath (Join-Path $target 'ModConfig.json') -Encoding UTF8
    }
    [ordered]@{schemaVersion=1;policy='native-preserved-disabled-workshop-plus-exact-runtime-allowlist';
        fixtureData=$fixture;sourceData=$source;allowedMods=$allowed;disabledWorkshopIds=@($ids|Sort-Object);
        sourceEvidence=$inputs.ToArray();nativeAssembliesModified=$false;unknownLoadedModPolicy='reject'}|
        ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $report 'mod-isolation-input.json') -Encoding UTF8
}
Export-ModuleMember -Function Initialize-AuraToolsRuleIsolation
