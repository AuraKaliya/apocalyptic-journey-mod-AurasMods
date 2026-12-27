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
$poses = @{
    Attack='B29FB760E8A9CCC3D175A86E45328E438AE9AD70F9DDA8A8D7A2EC176CAA73EC'
    Skill='5F55AB60BD557C28FFB47560FB37A0E82013F14677B24549901237D8438042F4'
    Defend='E20246C6F40B5EEA24A7FF7BA19DB45F0854F2E868B165298BEEC0CC8D5BF043'
    Hit='53BA6F8FD88F8ABB04686313556EE9993CB284F5A92EE2811A893F0C0B723819'
}
$sizes = @{Status='1024x924';Avatar='84x84';ChoiceIcon='192x192'}
foreach ($state in $poses.Keys) { $sizes[$state] = '384x384'; $sizes["Crown/$state"] = '384x384' }
if (!(Test-Path -LiteralPath (Join-Path $whiteSun 'Crown/Idle.bytes') -PathType Leaf)) { throw 'Missing WhiteSun crown animation' }
foreach ($n in 1..72) { $sizes[('Idle/{0:D3}' -f $n)] = '384x384' }
function Assert-RoleSprites([string]$Folder, [hashtable]$Dimensions, [hashtable]$Actions) {
    $images = foreach ($entry in $Dimensions.GetEnumerator()) {
        $file = Join-Path $Folder ($entry.Key + '.png')
        $png = [IO.File]::ReadAllBytes($file)
        $w = [Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($png,16))
        $h = [Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($png,20))
        if ($png[0] -ne 137 -or $png[25] -ne 6 -or "${w}x${h}" -ne $entry.Value) { throw "Invalid RGBA sprite $file" }
        $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
        if ($Actions.ContainsKey($entry.Key) -and $hash -ne $Actions[$entry.Key]) {
            throw "Unexpected pose in $file (SHA-256 $hash)"
        }
        $hash
    }
    if (($images | Sort-Object -Unique).Count -ne $Dimensions.Count) { throw "Duplicate sprite or frozen idle in $Folder" }
}
Assert-RoleSprites $whiteSun $sizes $poses
$starlake = Join-Path $release.Root 'Terrias/Resources/Characters/Loneer/Skins/Starlake'
$loneerSizes = $sizes.Clone()
foreach ($state in $poses.Keys) { $loneerSizes.Remove("Crown/$state") }
Assert-RoleSprites $starlake $loneerSizes @{
    Attack='8E320DE7825A64C8BD8FC82268157314A0CACE68235028A5A258DBD21DA96D3B'
    Skill='6E40858C0E7C69D0B969C896094FD48C9E16B7DF1720CC081DCD658531E27A88'
    Defend='AF188FFC52A1E68C44FC0D5705FE4AF1158743EDDF16D33F91FB1F31D60575F2'
    Hit='CA0A808D812E5525EA6AAA260C75B87B5708EC9B06708BB0626729F3C6156841'
}
foreach ($file in 'Clock.bytes','Live2D/Loneer.model3.json','Live2D/Loneer.moc3','Live2D/Loneer.cdi3.json',
        'Live2D/Textures/Texture00.png','Live2D/Layouts/GameEntry.json','Live2D/Poster.png','Live2D/Motions/StarlakeIdle.motion3.json') {
    if (!(Test-Path -LiteralPath (Join-Path $starlake $file) -PathType Leaf)) { throw "Missing Starlake asset $file" }
}
$invitation = Join-Path $release.Root 'Terrias/Resources/Characters/Olimya/Skins/Invitation'
$olimyaSizes = $loneerSizes.Clone()
foreach ($state in $poses.Keys) { $olimyaSizes["Butterflies/$state"] = '384x384' }
Assert-RoleSprites $invitation $olimyaSizes @{
    'Attack'='60CFC860E841C16BA3B3E55E09D494FB2F44CCB28D8ECACB8C720E6354027078'
    'Skill'='E4E2CB2E42D35FE00C448E3B9B5675B4F35887071FDF082247134FCABC8968CF'
    'Defend'='DC8DDB02BB747D035959EEF30142BE85F936A3BFC69068FFA0ED72621C36C188'
    'Hit'='4C43825EB3C009C54BCA2675EB60D04A59B2B5E91C0BA028554D5720164067DC'
    'Butterflies/Attack'='1BC0F1A20CAB77949E6E544C259DCE1C688169824A899373C4AF27891BD59282'
    'Butterflies/Skill'='F6F36A386B8662CFE12BE0AF71B2AD47C99369C0723C01508A4D9280279C3CEE'
    'Butterflies/Defend'='E0C7F452A4015E589F53E5248D4142C02928DB319556468861379D66A266F9C8'
    'Butterflies/Hit'='E5EB8AE12E2D036E295D79744008515BFA15DE42DA8FB833E1CF9A1E9C605692'
}
foreach ($file in 'Butterflies/Idle.bytes','Live2D/Olimya.model3.json','Live2D/Olimya.moc3','Live2D/Olimya.cdi3.json',
        'Live2D/Textures/Texture00.png','Live2D/Layouts/GameEntry.json','Live2D/Poster.png','Live2D/Motions/GoldenLetterIdle.motion3.json') {
    if (!(Test-Path -LiteralPath (Join-Path $invitation $file) -PathType Leaf)) { throw "Missing Invitation asset $file" }
}
$moonTide = Join-Path $release.Root 'Terrias/Resources/Characters/Columbina/Skins/MoonTide'
$columbinaSizes = $loneerSizes.Clone()
foreach ($state in $poses.Keys) { $columbinaSizes["Ripples/$state"] = '384x384' }
Assert-RoleSprites $moonTide $columbinaSizes @{
    'Attack'='B15D9C40ADCA8A4BAD6425D9433685A00E366790CBF042461EC7BABFE9E51F22'
    'Skill'='3DF42BBB955D65D6B82AE51F385920B6649B95C71761DB3F1C2CFD4DDE5CAF49'
    'Defend'='EB07F6D956AE2E81836A3BF16AFBC815DFD491C0C78DD41FBE10F8B2B3F87541'
    'Hit'='09C37A8D2C67EEDD56B02E5BEADECBA9AD182041DDAEF21E9E483E3713330656'
    'Ripples/Attack'='F386BC6EB49101FE9BF95B5C1ACFF26FB80ADAE214AB755E6A2A82A3DD300FC9'
    'Ripples/Skill'='A6BEA6399A94C2CD883F4C25200720B76C42799090C3C4C034A2C6A7FEA38224'
    'Ripples/Defend'='02CCA640A4D6485B53230B47C6EEB426C32DA08AA62A34460B3EF7785950C1AE'
    'Ripples/Hit'='680CD42DB12F405F155C5A2CF04310F03F49311BBF4532532E2F5DB4EC46E47C'
}
foreach ($file in 'Ripples/Idle.bytes','Live2D/Columbina-Scene.model3.json','Live2D/Columbina-Scene.moc3','Live2D/Columbina-Scene.cdi3.json',
        'Live2D/Textures/Texture00.png','Live2D/Layouts/GameEntry.json','Live2D/Poster.png','Live2D/Motions/MoonTideIdle.motion3.json') {
    if (!(Test-Path -LiteralPath (Join-Path $moonTide $file) -PathType Leaf)) { throw "Missing MoonTide asset $file" }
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
"PASS 5 pack entries, 4 locales, 2 fitted seals, Wuna portrait, 83 WhiteSun sprites and crown transition, 3 matching runtime assemblies"
"PASS Loneer portrait, 79 Starlake sprites and clock transition"
"PASS Olimya portrait, 83 Invitation sprites and butterfly transition"
"PASS Columbina portrait, 83 MoonTide sprites and ripple transition"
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
