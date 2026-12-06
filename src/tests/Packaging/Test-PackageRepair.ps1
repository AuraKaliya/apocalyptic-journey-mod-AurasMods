[CmdletBinding()]
param([Parameter(Mandatory)][string]$FixtureRoot, [string]$GameManagedDir, [string]$DotNet)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$fixture = [IO.Directory]::CreateDirectory((Join-Path $FixtureRoot 'repair-checkout')).FullName
$product = 'Terrias'
$package = Join-Path $FixtureRoot $product
foreach ($folder in 'tools/Packaging','tools/Verification','src/Mods/Terrias/Package','src/Foundation/ThirdParty/Harmony','dist') {
    [void][IO.Directory]::CreateDirectory((Join-Path $fixture $folder))
}
foreach ($folder in 'tools/Packaging','tools/Verification','src/Mods/Terrias/Package','src/Foundation/ThirdParty/Harmony') {
    Get-ChildItem -LiteralPath (Join-Path $repo $folder) -File | Copy-Item -Destination (Join-Path $fixture $folder)
}
Copy-Item -LiteralPath $package -Recurse -Destination (Join-Path $fixture 'dist')
$manifest = Get-Content -LiteralPath (Join-Path $package 'CorePackage.json') -Raw | ConvertFrom-Json
$definition = Get-Content -LiteralPath (Join-Path $repo 'src/Mods/Terrias/Package/Product.json') -Raw | ConvertFrom-Json
foreach ($resource in $definition.resources) {
    $source = Join-Path $fixture $resource.source
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($source))
    Copy-Item -LiteralPath (Join-Path $package $resource.target) -Destination $source
}
foreach ($file in $manifest.files | Where-Object role -notin @('resource','dependency')) {
    $name = if ($file.role -eq 'entry') { "$product.Entry" } else { [IO.Path]::GetFileNameWithoutExtension($file.path) }
    $binaries = [IO.Directory]::CreateDirectory((Join-Path $fixture "build/bin/$name/Debug/netstandard2.1")).FullName
    Copy-Item -LiteralPath (Join-Path $package $file.path) -Destination (Join-Path $binaries "$name.dll")
}
$out = Join-Path $fixture 'dist/Terrias'
$missingFile = Join-Path $out 'Runtime/Terrias.Runtime.dll'
[IO.File]::Move($missingFile, (Join-Path $fixture 'intentionally-missing.dll'))
$pack = Join-Path $fixture 'tools/Packaging/Pack-Mod.ps1'
$runs = @(1..2 | ForEach-Object -Parallel {
    $ErrorActionPreference = 'Stop'
    & $using:pack -Product Terrias -GameManagedDir $using:GameManagedDir -DotNet $using:DotNet
} -ThrottleLimit 2)
if (@($runs | Where-Object { $_ -like 'Packed *' }).Count -ne 1 -or
    @($runs | Where-Object { $_ -like 'Up to date:*' }).Count -ne 1) { throw "Concurrent rebuild produced unexpected results: $runs" }
$verify = Join-Path $fixture 'tools/Verification/Test-ModPackage.ps1'
& $verify -PackageRoot $out -GameManagedDir $GameManagedDir -DotNet $DotNet
if ($IsWindows) {
    # Force a fresh write with the same inputs, including the UTF-8 product description.
    $desktop = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
    $options = @('-Product', $product)
    if ($GameManagedDir) { $options += @('-GameManagedDir', $GameManagedDir) }
    if ($DotNet) { $options += @('-DotNet', $DotNet) }
    $expected = Get-FileHash -LiteralPath (Join-Path $out 'CorePackage.json'), (Join-Path $out 'ModConfig.json')
    [IO.File]::Move($missingFile, (Join-Path $fixture 'missing-for-desktop-rebuild.dll'))
    & $desktop -NoLogo -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File $pack @options
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $missingFile -PathType Leaf)) { throw 'Windows PowerShell package repair failed.' }
    foreach ($file in $expected) {
        if ((Get-FileHash -LiteralPath $file.Path).Hash -cne $file.Hash) { throw "Package JSON differs between shells: $($file.Path)" }
    }
    Write-Output 'PASS Windows PowerShell 5.1 and PowerShell 7 write byte-identical package JSON'
}
$unknown = Join-Path $out 'player-owned.txt'
[IO.File]::WriteAllText($unknown, 'retain this file')
$rejected = $false
try { & $pack -Product $product -GameManagedDir $GameManagedDir -DotNet $DotNet }
catch { $rejected = $_.Exception.Message -like '*Unlisted package file*' }
if (-not $rejected -or [IO.File]::ReadAllText($unknown) -cne 'retain this file') { throw 'Unexpected content was replaced.' }
Write-Output 'PASS concurrent rebuild, recovery of recorded missing file and preservation of unknown file'
