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
$expected='Label','Row','Column','Scroll','TextButton','ToggleButton','InputField','ConfirmDialog','ChoiceDialog','Switch','Tab','Segment','SearchBox','Heading','Section','ControlTheme'
if(!$ids.SetEquals([string[]]$expected)){throw 'Component library coverage mismatch'}
$artFile="$common/Masters/Common/ArtSheet.json"
$sheet=[IO.File]::ReadAllText($artFile).Replace("`r`n","`n")
$cards=Get-Content "$common/Masters/ToolCards/ArtSheet.json" -Raw | ConvertFrom-Json
$cardParts=@($cards.parts | Where-Object owner -ceq 'Core')
$windowParts=@((Get-Content "$common/Masters/DetailWindows/ArtSheet.json" -Raw | ConvertFrom-Json).parts)
if(!$windowParts.Count -or ($windowParts | Where-Object owner -cne 'Core')){throw 'Missing Core detail art'}
$deckParts=@((Get-Content "$common/Masters/CardDisplay/Components.json" -Raw | ConvertFrom-Json).parts)
foreach($slot in 'DeckPaper','DeckCopper','DeckGold','DeckPrism','DeckSilver','DeckSmallCopper','DeckSmallGold','DeckSmallPrism','DeckSmallSilver','DeckRank1','DeckRank2','DeckRank3','DeckCost','DeckCount'){
    if($deckParts.id -cnotcontains $slot){throw "Missing card display layer $slot"}
}
$emblems=@($cards.parts | Where-Object owner -ceq 'AuraTools')
$rows=@(($cardParts+$windowParts+$deckParts) | ForEach-Object {"$($_.id)|$($_.file)|$($_.mode)|$($_.sha256)|$($_.width)x$($_.height)|$($_.design -join ',')|$($_.border -join ',')"})
$artHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($sheet+"`n"+($rows -join "`n")))).ToLowerInvariant()
if(!$generated.Contains("Control artwork SHA-256: $artHash")){throw 'Rebuild Common after changing the control art sheet'}
$art=$sheet|ConvertFrom-Json
$theme=$manifest.components|Where-Object id -CEQ 'ControlTheme'
$slots=@($theme.slots|Where-Object type -CEQ Image)
$parts=@($art.parts)+$cardParts+$windowParts+$deckParts
if($art.owner -cne 'Core' -or $art.theme -cne 'Common' -or ($slots.name -join ',') -cne ($parts.id -join ',')){throw 'Control theme slots do not match the art sheet'}
if($emblems.Count -eq 0 -or $emblems.Count+$cardParts.Count -ne $cards.parts.Count){throw 'Unexpected tool card art owner'}
$bindings=Get-Content "$root/src/Mods/AuraTools/Presentation/BundledGuiIcons.cs" -Raw
$emblemKeys=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach($part in $emblems){
    if($part.binding -cnotmatch '^AuraTools/Gui\.([a-z0-9-]+)$' -or $part.file -cne "Icons/$($part.id).png"){throw "Invalid tool emblem $($part.id)"}
    $key=$Matches[1]
    $asset="$project/Assets/AuraTools/GUI/Icons/$key.png"
    if(!$emblemKeys.Add($key) -or !(Test-Path "$asset.meta") -or !$bindings.Contains('("'+$key+'","'+$part.sha256+'")') -or (Test-Path "$root/dist/Terrias/Resources/GUI/Icons/$key.png")){throw "Invalid emblem registration $key"}
    foreach($file in "$root/src/resource/AuraTools/GUI/Sources/ToolCards/$($part.file)",$asset,"$root/dist/AuraTools/Resources/GUI/Icons/$key.png"){
        if((Get-FileHash -LiteralPath $file).Hash -ne $part.sha256){throw "Stale emblem $file"}
    }
}
foreach($part in $parts){
    if($part.file -cnotmatch '^[A-Z][A-Za-z]+/[A-Z][A-Za-z0-9]+\.png$' -or [IO.Path]::GetFileNameWithoutExtension($part.file) -cne $part.id){throw "Invalid control artwork $($part.id)"}
    $family=if($cardParts.id -ccontains $part.id){'ToolCards'}elseif($windowParts.id -ccontains $part.id){'DetailWindows'}elseif($deckParts.id -ccontains $part.id){'CardDisplay'}else{'Common'}
    $source="$common/Sources/$family/$($part.file)"
    $sprite="$project/Assets/Core/GUI/Common/$($part.file.Replace('/','/Sprites/'))"
    if(!(Test-Path -LiteralPath "$sprite.meta") -or (Get-FileHash -LiteralPath $source).Hash -ne $part.sha256 -or (Get-FileHash -LiteralPath $sprite).Hash -ne $part.sha256){
        throw "Missing or stale control artwork $($part.id)"
    }
}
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
        if($asset.Extension -in '.meta','.prefab','.unity','.cs','.psd','.svg' -or $asset.Name -in 'Common.json','ArtSheet.json','CorePresets.png','CoreCommon.png','CoreDialogs.png','CoreSettings.png'){
            throw "Source or preview in $product package: $asset"
        }
    }
}
Write-Output "$($ids.Count) templates, $total typed slots and matching resource digests in both products."
