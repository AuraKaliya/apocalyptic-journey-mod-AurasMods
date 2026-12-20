#requires -Version 7.4
[CmdletBinding()]
param(
    [ValidatePattern('^R[0-9]{2,4}$',Options='None')][string]$Revision='R01',
    [string]$Library='D:\ThirdLibrary'
)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$art='相关资源工程/live2D制作/Wuna-Adventure'
$base="$art/动作审片/$Revision"
$out="$repo/$art/动作审片/Wuna-$Revision"
if((Test-Path -LiteralPath "$out.zip") -or (Test-Path -LiteralPath "$out.gif")){
    throw '保留已有文件，请检查动作审片目录。'
}
& "$PSScriptRoot/Build.ps1" -Task Verify -Revision $Revision -Library $Library
$manifest=Get-Content -LiteralPath "$repo/$base/Review.json" -Raw | ConvertFrom-Json -AsHashtable
$encoder=Join-Path $Library 'ffmpeg/ffmpeg-8.1-essentials_build/bin/ffmpeg.exe'
$oldNodePath=$env:NODE_PATH
$oldTemp=$env:TEMP
$oldTmp=$env:TMP
try{
    $env:TEMP="$repo/build/AdventureAnimation/Wuna"
    $env:TMP=$env:TEMP
    $modules=Join-Path $HOME '.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules'
    $env:NODE_PATH=(@($oldNodePath,$modules) | Where-Object {$_}) -join ';'
    & node "$PSScriptRoot/Preview.cjs" "$repo/$base" "$out.gif" $encoder
    if($LASTEXITCODE){throw '循环预览生成失败'}
}finally{
    $env:NODE_PATH=$oldNodePath
    $env:TEMP=$oldTemp
    $env:TMP=$oldTmp
}

# Only the reviewed files, paired authoring inputs and the offline scripts.
# Keep the same relative paths after unpacking, including Chinese names.
$entries=[ordered]@{}
foreach($name in $manifest.files.Keys){$entries["$base/$name"]="$repo/$base/$name"}
$entries["$base/Review.json"]="$repo/$base/Review.json"
foreach($name in @($manifest.tools.Keys)+@('README.md','CheckReview.cjs','Preview.cjs','Pack.ps1')){
    $entries["tools/AdventureAnimation/$name"]="$PSScriptRoot/$name"
}
foreach($ext in 'psd','psd2live'){
    $entries["$art/model/Wuna-Adventure-P02.$ext"]="$repo/$art/model/Wuna-Adventure-P02.$ext"
}
$entries["Wuna-$Revision.gif"]="$out.gif"
$start="<!doctype html><html lang='zh-CN'><meta charset='utf-8'><title>乌娜 · 冒险动作</title><meta http-equiv='refresh' content='0; url=$base/index.html'><a href='$base/index.html'>打开乌娜动作审片 $Revision</a></html>"
$zip=[IO.Compression.ZipFile]::Open("$out.zip",'Create',[Text.Encoding]::UTF8)
try{
    $writer=[IO.StreamWriter]::new($zip.CreateEntry('index.html').Open(),[Text.UTF8Encoding]::new($false))
    try{$writer.Write($start)}finally{$writer.Dispose()}
    foreach($key in $entries.Keys){
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$entries[$key],$key,'Fastest')
    }
}finally{$zip.Dispose()}
$zip=[IO.Compression.ZipFile]::OpenRead("$out.zip")
try{
    if($zip.Entries.Count -ne $entries.Count+1){throw '条目不完整'}
    foreach($entry in $zip.Entries){
        $stream=$entry.Open()
        try{$hash=(Get-FileHash -InputStream $stream).Hash}finally{$stream.Dispose()}
        $expected=if($entry.FullName -eq 'index.html'){
            [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($start)))
        }else{(Get-FileHash -LiteralPath $entries[$entry.FullName]).Hash}
        if($hash -ne $expected){throw "文件不同 $($entry.FullName)"}
    }
    Write-Output "$($zip.Entries.Count) 个文件已校验。$out.zip"
}finally{$zip.Dispose()}
