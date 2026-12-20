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
    $portrait = @('Wuna.model3.json','Wuna.moc3','Wuna.cdi3.json','Textures/Texture00.png','Textures/Texture01.png',
        'Layouts/GameEntry.json','Poster.png','Motions/FloatIdle.motion3.json' | Where-Object {
        Test-Path -LiteralPath (Join-Path $terrias "Resources/Characters/Wuna/Skins/WhiteSun/Live2D/$_") -PathType Leaf
    }).Count
    [pscustomobject]@{ Root=$Root; Versions=$versions; Hashes=$hashes; Cards=$cards; Texts=$texts; Seals=$seals; Portrait=$portrait }
}

$release = Read-ExperiencePackage (Resolve-Path -LiteralPath $PackageRoot).Path
$whiteSun = Join-Path $release.Root 'Terrias/Resources/Characters/Wuna/Skins/WhiteSun'
$sizes = @{Status='1024x924';Avatar='84x84';ChoiceIcon='192x192';Attack='384x384';Skill='384x384';Defend='384x384';Hit='384x384'}
foreach ($n in 1..72) { $sizes[('Idle/{0:D3}' -f $n)] = '384x384' }
$images = foreach ($entry in $sizes.GetEnumerator()) {
    $file = Join-Path $whiteSun ($entry.Key + '.png')
    $png = [IO.File]::ReadAllBytes($file)
    $w = [Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($png,16))
    $h = [Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($png,20))
    if ($png[0] -ne 137 -or $png[25] -ne 6 -or "${w}x${h}" -ne $entry.Value) { throw "Invalid WhiteSun RGBA sprite $file" }
    (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
}
if (($images | Sort-Object -Unique).Count -ne 79) { throw 'Unexpected duplicate WhiteSun sprite or frozen idle' }
if ((Get-FileHash -LiteralPath (Join-Path $whiteSun 'Attack.png')).Hash -ne '4AB83BA5038FFCF06DC8402BC0D1330017213ADFDE53BD2BE735C161CC83C1E5') {
    throw 'The WhiteSun attack does not match the approved K03 sprite.'
}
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
if ($release.Seals.Count -ne 2 -or $release.Portrait -ne 8) { throw 'Missing seal presentation or White Sun portrait' }
if (Test-Path -LiteralPath (Join-Path $release.Root 'Terrias/Resources/Characters/Wuna/Live2D/Default/Wuna.model3.json')) {
    throw 'Wuna still ships a default dynamic portrait'
}
if (!(Test-Path -LiteralPath (Join-Path $release.Root 'Terrias/ModResource/Images/CareerImage/WuNa.png') -PathType Leaf)) {
    throw 'Missing original Wuna career portrait'
}
"PASS Terrias $($release.Versions.Terrias), AuraTools $($release.Versions.AuraTools), Core $($release.Versions['Terrias.Core'])"
"PASS 5 pack entries, 4 locales, 2 fitted seals, Wuna portrait and 79 WhiteSun sprites, 3 matching runtime assemblies"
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
