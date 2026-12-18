#requires -Version 7.2
# Called by Read-GameAssets with the private, loopback-only AssetRipper endpoint.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateRange(1,65535)][int]$Port,
    [Parameter(Mandatory)][ValidatePattern('^[0-9]+$')][string]$Build
)
$ErrorActionPreference='Stop'
$base="http://127.0.0.1:$Port"
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
$folder=Join-Path $root "开发参考资料/资源解包/$Build/序列化对象"
if(Test-Path -LiteralPath "$folder/索引.json"){throw 'The object index already exists'}
$null=[IO.Directory]::CreateDirectory("$folder/Shader")
$null=[IO.Directory]::CreateDirectory("$folder/Texture2D")
$pending=[Collections.Generic.Queue[string]]::new()
$seen=[Collections.Generic.HashSet[string]]::new()
$pending.Enqueue([uri]::EscapeDataString('{"P":[]}'))
$assets=[Collections.Generic.List[object]]::new()
$index=[Collections.Generic.List[object]]::new()
function Read-AssetPage([string]$route,[string]$key){
    if($key -notmatch '^[A-Za-z0-9%_.-]+$'){throw 'Invalid AssetRipper object key'}
    (Invoke-WebRequest -Uri "$base/${route}?Path=$key" -MaximumRedirection 0 -TimeoutSec 120).Content
}
while($pending.Count){
    $path=$pending.Dequeue()
    if(!$seen.Add($path)){continue}
    $page=Read-AssetPage 'Bundles/View' $path
    foreach($link in [regex]::Matches($page,'href="/(Bundles|Collections)/View\?Path=([^"]+)"[^>]*>([^<]*)</a>')){
        $key=$link.Groups[2].Value
        if($link.Groups[1].Value -eq 'Bundles'){$pending.Enqueue($key);continue}
        if(!$seen.Add("collection/$key")){continue}
        $name=[Net.WebUtility]::HtmlDecode($link.Groups[3].Value)
        $list=Read-AssetPage 'Collections/View' $key
        foreach($row in [regex]::Matches($list,'<tr data-class="(Shader|Texture2D)"><td>-?[0-9]+</td><td>[^<]*</td><td><a href="/Assets/View\?Path=([^"]+)"[^>]*>([^<]*)</a>')){
            $type=$row.Groups[1].Value
            $title=[Net.WebUtility]::HtmlDecode($row.Groups[3].Value)
            if($type -eq 'Texture2D' -and $title -ne 'LiberationSans SDF Atlas'){continue}
            $assets.Add([pscustomobject]@{key=$row.Groups[2].Value;type=$type;title=$title;collection=$name})
        }
    }
}
foreach($asset in $assets){
    $key=$asset.key
    $path=[uri]::UnescapeDataString($key)|ConvertFrom-Json
    $object=Read-AssetPage 'Assets/Json' $key
    $stem=(@($path.C.B.P)+@($path.C.I,$path.D)) -join '-'
    if($stem -notmatch '^[0-9-]+$'){throw 'Unexpected object path'}
    $file="$($asset.type)/$stem.json.gz"
    $record=[ordered]@{type=$asset.type;name=$asset.title;collection=$asset.collection;objectPath=$path;file=$file}
    $decoded=$object|ConvertFrom-Json -AsHashtable -Depth 100
    if($asset.type -eq 'Shader'){
        $record.compressedBlobLength=[Convert]::FromBase64String([string]$decoded.m_CompressedBlob).Length
    }else{
        $record.width=$decoded.m_Width
        $record.height=$decoded.m_Height
        $record.bytes=[long]$decoded.m_StreamData.m_Size+[Convert]::FromBase64String([string]$decoded.m_ImageData).Length
    }
    $bytes=[Text.Encoding]::UTF8.GetBytes($object)
    $stream=[IO.File]::Create((Join-Path $folder $file))
    try{
        $zip=[IO.Compression.GZipStream]::new($stream,[IO.Compression.CompressionLevel]::Optimal)
        try{$zip.Write($bytes,0,$bytes.Length)}finally{$zip.Dispose()}
    }finally{$stream.Dispose()}
    $index.Add([pscustomobject]$record)
}
if(!($index | Where-Object type -eq 'Shader')){throw 'Missing shader payloads, verify the AssetRipper API'}
ConvertTo-Json -InputObject $index.ToArray() -Depth 10 | Set-Content -LiteralPath "$folder/索引.json" -Encoding utf8NoBOM
$index | Group-Object type | Select-Object Name,Count
