#requires -Version 7.4
[CmdletBinding()]
param([switch]$Reference)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../../..").Path
$art="$root/相关资源工程/live2D制作/Columbina"
if ($Reference) {
    & "$art/authoring/Cubism/Build.ps1" compile
    & "$art/authoring/Cubism/Build.ps1" reference
}
# Keep the P04 model manifest and all its relative paths byte-identical.
$source="$art/preview/Cubism/Columbina-Scene"
$target="$root/build/ColumbinaPortrait/publish/Skins/MoonTide/Live2D"
foreach($item in 'Columbina-Scene.model3.json','Columbina-Scene.moc3','Columbina-Scene.cdi3.json',
    'Textures/Texture00.png','Motions/MoonTideIdle.motion3.json','Poster.png'){
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName("$target/$item"))
    Copy-Item -LiteralPath "$source/$item" -Destination "$target/$item"
    if((Get-FileHash -LiteralPath "$source/$item").Hash -ne (Get-FileHash -LiteralPath "$target/$item").Hash){throw $item}
}
[void][IO.Directory]::CreateDirectory("$target/Layouts")
Copy-Item -LiteralPath "$PSScriptRoot/GameEntry.json" -Destination "$target/Layouts/GameEntry.json"
