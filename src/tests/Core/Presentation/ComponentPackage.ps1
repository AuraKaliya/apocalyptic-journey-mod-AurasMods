#requires -Version 7.2
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../../../..").Path
$common="$root/src/resource/Core/GUI"
$project="$root/src/resource/UnityProject"
$manifest=Get-Content -Raw -LiteralPath "$common/Manifests/Common.json" | ConvertFrom-Json
$generated=Get-Content -Raw -LiteralPath "$root/src/Core/GUI/Rendering/CommonBindings.g.cs"
if($manifest.schema -ne 1 -or $manifest.owner -cne 'Core' -or $manifest.bundle -cne 'core-common.bundle'){
    throw 'Unexpected component owner, schema or bundle name.'
}
$ids=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$paths=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$requiredSlots=@{
    SearchBox='Field','Frame','Focus','Viewport','Value','Hint','Icon','Clear'
    InputField='Field','Frame','Focus','Viewport','Value','Hint'
    Tab='Label','Frame','Focus','Icon'; Segment='Label','Frame','Focus'
    Switch='Track','Travel','Handle','Gem','Focus','Busy'
    ToggleButton='Check','Checkmark','Empty','Focus','Label'
    Heading='Background','Emblem','Label'; Section='Emblem','Label'
}
$total=0
foreach($part in $manifest.components){
    $id=$part.id
    if($id -cnotmatch '^[A-Z][a-zA-Z0-9]*$' -or !$ids.Add($id) -or !$paths.Add($part.asset) -or
        $part.asset -cnotmatch "^Assets/Core/GUI/Common/[A-Z][a-zA-Z0-9]*/Prefabs/$id\.prefab$"){
        throw "Invalid component name or duplicate: $id"
    }
    $file=Get-Item -LiteralPath "$project/$($part.asset)"
    if(!$file.Length -or !(Test-Path -LiteralPath "$file.meta") -or !$generated.Contains('string Asset = "'+$part.asset+'";')){
        throw "Missing prefab, metadata or binding: $id"
    }
    $slots=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($slot in $part.slots){
        if(!$slots.Add($slot.name) -or $slot.name -cnotmatch '^[A-Z][a-zA-Z0-9]*$' -or
            $slot.path -cmatch '(^/|//|/$|\\|\.\.)' -or $slot.type -cnotmatch '^[A-Z][a-zA-Z0-9_]*$'){
            throw "Invalid $id slot $($slot.name)"
        }
        $total++
    }
    foreach($name in $requiredSlots[$id]){
        if(!$slots.Contains($name)){throw "Missing $id control slot $name"}
    }
    if(!$slots.Contains('Root') -or !$slots.Contains('Size')){throw "Missing layout slot in $id"}
}
$expected='Label','Row','Column','Scroll','TextButton','ToggleButton','InputField','ConfirmDialog','ChoiceDialog','Switch','Tab','Segment','SearchBox','Heading','Section'
if(!$ids.SetEquals([string[]]$expected)){throw 'Component library coverage mismatch'}
foreach($item in Get-ChildItem -LiteralPath "$project/Assets/Core/GUI/Common" -Recurse -Filter '*.prefab'){
    $asset=[IO.Path]::GetRelativePath($project,$item.FullName).Replace('\','/')
    if(!$paths.Contains($asset)){throw "Undeclared common prefab $asset"}
}
# Hash LF-normalized editor sources in manifest order, including layout-only changes.
$sources=@("$common/Manifests/Common.json")+@($manifest.components | ForEach-Object {"$project/$($_.asset)"})
$text=($sources | ForEach-Object {[IO.File]::ReadAllText($_).Replace("`r`n","`n")}) -join "`0"
$sourceHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($text))).ToLowerInvariant()
if(!$generated.Contains("Manifest and prefabs SHA-256 (LF): $sourceHash")){throw 'Rebuild common components after a manifest or prefab change'}
$hash=(Get-FileHash -LiteralPath "$common/Bundles/$($manifest.bundle)" -Algorithm SHA256).Hash.ToLowerInvariant()
if(!$generated.Contains('BundleSha256 = "'+$hash+'";')){throw 'Common bundle differs from its generated binding'}
$address="Resources/GUI/$($manifest.bundle)"
foreach($product in 'Terrias','AuraTools'){
    $package="$root/dist/$product"
    $index=Get-Content -Raw -LiteralPath "$package/CorePackage.json" | ConvertFrom-Json
    $entry=@($index.files | Where-Object path -CEQ $address)
    if($entry.Count -ne 1 -or $entry[0].role -cne 'resource' -or $entry[0].sha256 -ne $hash -or
        (Get-FileHash -LiteralPath "$package/$address" -Algorithm SHA256).Hash -ne $hash){
        throw "$product must include the pinned common bundle exactly once"
    }
    foreach($asset in Get-ChildItem -LiteralPath "$package/Resources/GUI" -Recurse -File){
        if($asset.Extension -in '.meta','.prefab','.unity','.cs','.psd' -or $asset.Name -in 'Common.json','CorePresets.png','CoreCommon.png','CoreDialogs.png','CoreSettings.png'){
            throw "Source or preview in $product package: $asset"
        }
    }
}
Write-Output "$($ids.Count) templates, $total typed slots and matching resource digests in both products."
