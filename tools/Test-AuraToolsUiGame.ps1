param([Parameter(Mandatory)][string]$GameDataDirectory)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$gameData=[IO.Path]::GetFullPath($GameDataDirectory).TrimEnd('\','/')
$gameRoot=Split-Path -Parent $gameData
$executable=Join-Path $gameRoot "Witch's Apocalyptic Journey.exe"
if(-not(Test-Path -LiteralPath $executable)){throw 'Game executable not found.'}
if(@(Get-CimInstance Win32_Process | Where-Object {$_.ExecutablePath -eq $executable}).Count -gt 0){throw 'The running game must exit before a separate UI acceptance session.'}
foreach($product in @('AuraToolsExp','Terrias')){foreach($file in @('Entry.dll','Aura.Shared.dll')){
    $source=Join-Path $repo "$product/Scripts/$file"
    $installed=Join-Path $gameData "Mods/$product/Scripts/$file"
    if((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $installed).Hash){throw "Install the validated matching package first: $product/$file"}
}}
$probeRoot=Join-Path $gameData 'Mods/AuraToolsUiProbe'
if(Test-Path -LiteralPath $probeRoot){throw 'A UI probe already exists; no existing files overwritten.'}
$output=Join-Path $repo ('output/toolbox-game/'+[Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($output)|Out-Null
$configRoot=Join-Path $gameData 'ModsData/AuraShared/Config/Owners/AuraToolsExp'
$savedConfigs=@{}
if(Test-Path -LiteralPath $configRoot){
    foreach($file in Get-ChildItem -LiteralPath $configRoot -Recurse -File){
        $savedConfigs[$file.FullName]=[IO.File]::ReadAllBytes($file.FullName)
    }
}
& dotnet build (Join-Path $PSScriptRoot 'AuraToolsUiGameProbe/AuraToolsUiGameProbe.csproj') -c Release /v:quiet
if($LASTEXITCODE -ne 0){throw 'UI probe compilation failed.'}
$process=$null
try {
    [IO.Directory]::CreateDirectory((Join-Path $probeRoot 'Scripts'))|Out-Null
    [ordered]@{ModName='AuraToolsUiProbe';ModVersion='0.0.1';ModAuthor='Local acceptance';ModDescription='Temporary production UI acceptance';IconPath='';Enabled=$true;Dependencies=@('AuraToolsExp.Aura');MustSame=$false}|
        ConvertTo-Json|Set-Content -LiteralPath (Join-Path $probeRoot 'ModConfig.json') -Encoding UTF8
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AuraToolsUiGameProbe/bin/Release/net472/AuraToolsUiProbe.dll') -Destination (Join-Path $probeRoot 'Scripts/Entry.dll')
    $arguments=@('-screen-fullscreen','0','-force-d3d11',"-aura-toolbox-probe=$output",'-logFile',(Join-Path $output 'player.log'))
    $process=Start-Process -FilePath $executable -ArgumentList (($arguments|ForEach-Object{'"'+$_+'"'}) -join ' ') -WorkingDirectory $gameRoot -WindowStyle Hidden -PassThru
    if(-not $process.WaitForExit(450000)){$process.Kill();throw "Production UI probe timed out: $output"}
    $reportPath=Join-Path $output 'report.json'
    if(-not(Test-Path -LiteralPath $reportPath)){throw "Game did not produce a UI report: $output"}
    $report=Get-Content -Raw -LiteralPath $reportPath|ConvertFrom-Json
    Copy-Item -LiteralPath $reportPath -Destination (Join-Path $repo 'output/toolbox-game/latest.json') -Force
    if(-not $report.success){throw "Production UI acceptance failed: $reportPath"}
    $missing=@($report.expected|Where-Object {$_ -notin $report.exercised})
    if($missing.Count -gt 0){throw "Uncovered production pages: $($missing -join ', ')"}
    Write-Host "Production UI acceptance: $(@($report.exercised).Count) module factories, $(@($report.cases).Count) captures; $reportPath"
} finally {
    if($process -and -not $process.HasExited){$process.Kill();$process.WaitForExit()}
    # Browsing some legacy pages normalizes configuration on close. Restore only this owner's config files.
    if(Test-Path -LiteralPath $configRoot){
        $configPrefix=[IO.Path]::GetFullPath($configRoot).TrimEnd('\')+'\'
        foreach($file in Get-ChildItem -LiteralPath $configRoot -Recurse -File){
            if(-not $file.FullName.StartsWith($configPrefix,[StringComparison]::OrdinalIgnoreCase)){throw 'Config restoration escaped its owner.'}
            if(-not $savedConfigs.ContainsKey($file.FullName)){Remove-Item -LiteralPath $file.FullName}
        }
    }
    foreach($entry in $savedConfigs.GetEnumerator()){
        [IO.Directory]::CreateDirectory((Split-Path -Parent $entry.Key))|Out-Null
        [IO.File]::WriteAllBytes($entry.Key,$entry.Value)
    }
    $resolved=[IO.Path]::GetFullPath($probeRoot)
    $expected=[IO.Path]::GetFullPath((Join-Path $gameData 'Mods/AuraToolsUiProbe'))
    if($resolved -ne $expected -or -not $resolved.StartsWith([IO.Path]::GetFullPath((Join-Path $gameData 'Mods'))+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe probe cleanup path.'}
    if(Test-Path -LiteralPath $resolved){Remove-Item -LiteralPath $resolved -Recurse -Force}
}
