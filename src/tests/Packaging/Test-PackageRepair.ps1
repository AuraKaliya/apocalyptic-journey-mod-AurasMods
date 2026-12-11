[CmdletBinding()]
param([Parameter(Mandatory)][string]$FixtureRoot, [string]$GameManagedDir, [string]$DotNet)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
# Windows PowerShell 5.1 copies the longest published card image through two nested package directories.
# Keep this generated checkout short even when the Git worktree itself is nested.
$fixture = [IO.Directory]::CreateDirectory((Join-Path $repo ('build/pf/' + [Guid]::NewGuid().ToString('N')))).FullName
Write-Output "Package repair fixture: $fixture"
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
$archive = $definition.resources | Where-Object target -ceq 'Resources/Archive/witches.json'
$archiveInput = Join-Path $fixture $archive.source
$sourceBytes = [IO.File]::ReadAllBytes($archiveInput)
$publishedHash = (Get-FileHash -LiteralPath (Join-Path $out $archive.target)).Hash
$publishedManifest = (Get-FileHash -LiteralPath (Join-Path $out 'CorePackage.json')).Hash
try {
    $crlf = [Text.Encoding]::UTF8.GetString($sourceBytes).Replace("`r`n","`n").Replace("`n","`r`n")
    [IO.File]::WriteAllText($archiveInput, $crlf, [Text.UTF8Encoding]::new($false))
    $rejected = $false
    try { & $pack -Product $product -GameManagedDir $GameManagedDir -DotNet $DotNet }
    catch {
        if ($_.Exception.Message -notlike '*Registered resource SHA-256 mismatch: Resources/Archive/witches.json*') { throw }
        $rejected = $true
    }
    if (-not $rejected -or (Get-FileHash -LiteralPath (Join-Path $out $archive.target)).Hash -cne $publishedHash -or
        (Get-FileHash -LiteralPath (Join-Path $out 'CorePackage.json')).Hash -cne $publishedManifest -or
        @(Get-ChildItem -LiteralPath (Join-Path $fixture 'dist') -Directory -Force -Filter '.Terrias-*').Count) {
        throw 'Rejected candidate did not preserve the release and clean its staging directory.'
    }
    Write-Output 'PASS rejected CRLF candidate retains the previous release and recycles only its staging directory'
} finally { [IO.File]::WriteAllBytes($archiveInput, $sourceBytes) }
$unknown = Join-Path $out 'player-owned.txt'
[IO.File]::WriteAllText($unknown, 'retain this file')
$rejected = $false
try { & $pack -Product $product -GameManagedDir $GameManagedDir -DotNet $DotNet }
catch { $rejected = $_.Exception.Message -like '*Unlisted package file*' }
if (-not $rejected -or [IO.File]::ReadAllText($unknown) -cne 'retain this file') { throw 'Unexpected content was replaced.' }
Write-Output 'PASS concurrent rebuild, recovery of recorded missing file and preservation of unknown file'
