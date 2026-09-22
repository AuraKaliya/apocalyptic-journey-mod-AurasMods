param([Parameter(Mandatory)][string]$GameDataDirectory)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$gameData = (Resolve-Path -LiteralPath $GameDataDirectory).Path.TrimEnd('\','/')
$gameRoot = Split-Path -Parent $gameData
$exeName = "Witch's Apocalyptic Journey.exe"
if (-not (Test-Path -LiteralPath (Join-Path $gameRoot $exeName))) { throw 'Game executable is missing.' }
if (@(Get-Process -Name "Witch's Apocalyptic Journey" -ErrorAction SilentlyContinue).Count -gt 0) {
    throw 'Exit the game before running the isolated native acceptance fixture.'
}
$output = Join-Path $repo ('output/aag/' + [Guid]::NewGuid().ToString('N').Substring(0, 12))
$fixture = Join-Path $output 'game'
$fixtureData = Join-Path $fixture (Split-Path -Leaf $gameData)
[IO.Directory]::CreateDirectory($fixtureData) | Out-Null

function Copy-NativeTree([string]$Source, [string]$Target) {
    # Native engine/data are immutable inputs. Writable mods, registries, configs
    # and save data are independent copies, never hard links.
    [IO.Directory]::CreateDirectory($Target) | Out-Null
    foreach ($entry in Get-ChildItem -LiteralPath $Source -Force) {
        if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Unsupported native reparse point: $($entry.FullName)" }
        $next = Join-Path $Target $entry.Name
        if ($entry.PSIsContainer) { Copy-NativeTree $entry.FullName $next }
        else { New-Item -ItemType HardLink -Path $next -Target $entry.FullName | Out-Null }
    }
}
foreach ($entry in Get-ChildItem -LiteralPath $gameRoot -File) {
    if ($entry.Extension -notin @('.exe','.dll')) { continue }
    New-Item -ItemType HardLink -Path (Join-Path $fixture $entry.Name) -Target $entry.FullName | Out-Null
}
[IO.File]::WriteAllText((Join-Path $fixture 'steam_appid.txt'), '3709430')
foreach ($name in @('MonoBleedingEdge','D3D12')) {
    $source = Join-Path $gameRoot $name
    if (Test-Path -LiteralPath $source) { Copy-NativeTree $source (Join-Path $fixture $name) }
}
foreach ($entry in Get-ChildItem -LiteralPath $gameData -Force) {
    if ($entry.Name -in @('Mods','ModsData')) { continue }
    $target = Join-Path $fixtureData $entry.Name
    if ($entry.PSIsContainer) { Copy-NativeTree $entry.FullName $target }
    else { New-Item -ItemType HardLink -Path $target -Target $entry.FullName | Out-Null }
}
$mods = Join-Path $fixtureData 'Mods'
[IO.Directory]::CreateDirectory($mods) | Out-Null
foreach ($product in @('AuraToolsExp','Terrias')) {
    Copy-Item -LiteralPath (Join-Path $repo $product) -Destination (Join-Path $mods $product) -Recurse
}
$shared = Join-Path $fixtureData 'ModsData/AuraShared'
[IO.Directory]::CreateDirectory($shared) | Out-Null
foreach ($name in @('CG','Audio','Registries','_Registry','Config')) {
    $source = Join-Path $gameData ('ModsData/AuraShared/' + $name)
    if (Test-Path -LiteralPath $source) { Copy-Item -LiteralPath $source -Destination (Join-Path $shared $name) -Recurse }
}
$probe = Join-Path $mods 'AuraAdventureArchiveProbe'
[IO.Directory]::CreateDirectory((Join-Path $probe 'Scripts')) | Out-Null
& dotnet build (Join-Path $PSScriptRoot 'AdventureArchiveGameProbe/AdventureArchiveGameProbe.csproj') -c Release /v:quiet
if ($LASTEXITCODE -ne 0) { throw 'Native archive probe compilation failed.' }
[ordered]@{ModName='AuraAdventureArchiveProbe';ModVersion='0.0.1';ModAuthor='Local acceptance';ModDescription='Isolated native archive and resource validation';IconPath='';Enabled=$true;Dependencies=@('AuraToolsExp.Aura');MustSame=$false} |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $probe 'ModConfig.json') -Encoding UTF8
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AdventureArchiveGameProbe/bin/Release/net472/AuraAdventureArchiveProbe.dll') -Destination (Join-Path $probe 'Scripts/Entry.dll')
$arguments = @('-screen-fullscreen','0','-screen-width','1600','-screen-height','900','-force-d3d11',"-aura-archive-probe=$output",'-logFile',(Join-Path $output 'player.log'))
$process = Start-Process -FilePath (Join-Path $fixture $exeName) -ArgumentList (($arguments | ForEach-Object {'"'+$_+'"'}) -join ' ') -WorkingDirectory $fixture -WindowStyle Hidden -PassThru
try {
    $deadline = [DateTime]::UtcNow.AddSeconds(150)
    while (-not $process.WaitForExit(1000)) {
        if ([DateTime]::UtcNow -ge $deadline) { throw "Isolated game probe timed out: $output" }
    }
    $reportPath = Join-Path $output 'report.json'
    if (-not (Test-Path -LiteralPath $reportPath)) { throw "Game produced no report: $output" }
    $report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
    if (-not $report.success) { throw "Native archive acceptance failed: $($report.error); report=$reportPath" }
    Write-Host "Isolated native archive/CG acceptance passed: $(@($report.checks).Count) checks; $reportPath"
} finally {
    if (-not $process.HasExited) { $process.Kill(); $process.WaitForExit() }
}
