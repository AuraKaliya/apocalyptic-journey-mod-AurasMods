[CmdletBinding()]
param(
    [string]$PackageRoot = (Join-Path $PSScriptRoot '../../dist'),
    [string]$InstalledMods
)
$ErrorActionPreference = 'Stop'

# Verify the player-facing package. Never write into a game installation.
function Read-ExperiencePackage([string]$Root) {
    $versions = @{}
    $hashes = @{}
    foreach ($product in 'Terrias','AuraTools') {
        $folder = Join-Path $Root $product
        $manifest = Get-Content -LiteralPath (Join-Path $folder 'CorePackage.json') -Raw -Encoding UTF8 | ConvertFrom-Json
        $native = Get-Content -LiteralPath (Join-Path $folder 'ModConfig.json') -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($manifest.productId -cne $product -or $native.ModVersion -cne $manifest.productVersion) { throw "Inconsistent product metadata in $folder" }
        $versions[$product] = $manifest.productVersion
        $versions["$product.Core"] = $manifest.coreVersion
        $versions["$product.Api"] = $manifest.apiVersion
        foreach ($assembly in 'Aura.Core','Aura.Core.Api','Aura.Foundation') {
            $hashes["$product.$assembly"] = (Get-FileHash -LiteralPath (Join-Path $folder "Runtime/$assembly.dll") -Algorithm SHA256).Hash
        }
    }
    $terrias = Join-Path $Root 'Terrias'
    $pack = 'Terrias_terrias_cardpack_more_dimensions'
    $cards = @(foreach ($file in Get-ChildItem -LiteralPath (Join-Path $terrias 'Data/Card') -File -Filter '*.csv') {
        Import-Csv -LiteralPath $file.FullName -Encoding UTF8 | Where-Object { $_.PackBelong -ceq $pack } | ForEach-Object { "$($file.BaseName)/$($_.Id)" }
    })
    $texts = @(Import-Csv -LiteralPath (Join-Path $terrias 'Text/Card/terrias.csv') -Encoding UTF8)
    $seals = @(Import-Csv -LiteralPath (Join-Path $terrias 'Data/EnchTag/thousand_selves.csv') -Encoding UTF8 |
        Where-Object { $_.Id -cin 'ench_faces','ench_selves' -and $_.AuraIconFill -ceq '0.55' } | ForEach-Object Id | Sort-Object -Unique)
    $portrait = @('Wuna.model3.json','Wuna.moc3','Wuna.cdi3.json' | Where-Object {
        Test-Path -LiteralPath (Join-Path $terrias "Resources/Characters/Wuna/Live2D/Default/$_") -PathType Leaf
    }).Count
    [pscustomobject]@{ Root=$Root; Versions=$versions; Hashes=$hashes; Cards=$cards; Texts=$texts; Seals=$seals; Portrait=$portrait }
}

$release = Read-ExperiencePackage (Resolve-Path -LiteralPath $PackageRoot).Path
$names = [ordered]@{ fate_star='命星'; heart_change='心变'; spirit_ball='精灵球'; polymorph='百变'; witch_projection='拜托了' }
$expected = @($names.Keys | ForEach-Object { "terrias/$_" })
if ($release.Cards.Count -ne 5 -or (Compare-Object $expected $release.Cards -CaseSensitive)) { throw "Unexpected dimension pack membership $($release.Cards -join ', ')" }
foreach ($id in $names.Keys) {
    $matchesById = @($release.Texts | Where-Object { $_.Id -ceq $id })
    if ($matchesById.Count -ne 1 -or $matchesById[0].Name -cne $names[$id]) { throw "Wrong identity or title $id" }
    foreach ($column in 'Description','Description_en','Description_ja','Description_zh-Hant') {
        if ([string]::IsNullOrWhiteSpace($matchesById[0].$column)) { throw "Missing card text $id / $column" }
    }
}
foreach ($assembly in 'Aura.Core','Aura.Core.Api','Aura.Foundation') {
    if ($release.Hashes["Terrias.$assembly"] -cne $release.Hashes["AuraTools.$assembly"]) { throw "Runtime mismatch $assembly" }
}
if ($release.Seals.Count -ne 2 -or $release.Portrait -ne 3) { throw 'Missing seal presentation or Wuna portrait' }
"PASS Terrias $($release.Versions.Terrias), AuraTools $($release.Versions.AuraTools), Core $($release.Versions['Terrias.Core'])"
"PASS 5 pack entries, 4 locales, 2 fitted seals, Wuna portrait, 3 matching runtime assemblies"
if ($InstalledMods) {
    $live = Read-ExperiencePackage (Resolve-Path -LiteralPath $InstalledMods).Path
    "Observed install  Terrias $($live.Versions.Terrias), AuraTools $($live.Versions.AuraTools), bundled Core $($live.Versions['Terrias.Core']) / $($live.Versions['AuraTools.Core']), pack entries $($live.Cards.Count)"
    if ($live.Cards.Count -ne $expected.Count -or (Compare-Object $expected $live.Cards -CaseSensitive) -or
        @($release.Versions.Keys | Where-Object { $release.Versions[$_] -cne $live.Versions[$_] }).Count -or
        @($release.Hashes.Keys | Where-Object { $release.Hashes[$_] -cne $live.Hashes[$_] }).Count) {
        throw 'Installed versions, pack membership or runtime binaries differ from dist. No files changed.'
    }
    foreach($product in 'Terrias','AuraTools'){
        $folder=Join-Path $live.Root $product
        $candidate=Join-Path $release.Root $product
        & (Join-Path $PSScriptRoot 'Test-ModPackage.ps1') -PackageRoot $folder -Quiet
        foreach($relative in 'CorePackage.json',"Runtime/$product.Runtime.dll"){
            if((Get-FileHash -LiteralPath (Join-Path $candidate $relative)).Hash -ne (Get-FileHash -LiteralPath (Join-Path $folder $relative)).Hash){
                throw "Installed package differs from dist: $product/$relative"
            }
        }
    }
    'PASS installed package resources, modules and manifests'
}
