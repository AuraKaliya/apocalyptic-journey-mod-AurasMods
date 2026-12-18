#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName='Extract')]
param(
    [Parameter(ParameterSetName='Extract')]
    [Parameter(ParameterSetName='Index')]
    [Parameter(ParameterSetName='Verify')]
    [string]$SteamApps=(Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Steam/steamapps'),
    [string]$Tool='D:/Tools/AssetRipper/2.0.0/AssetRipper.GUI.Free.exe',
    [Parameter(ParameterSetName='Index')][switch]$IndexOnly,
    [Parameter(ParameterSetName='Verify')][switch]$VerifyOnly
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
$acf=Join-Path $SteamApps 'appmanifest_3709430.acf'
$manifest=Get-Content -Raw -LiteralPath $acf
if($manifest -notmatch '"buildid"\s+"([0-9]+)"'){throw 'Cannot identify the Steam build'}
$build=$Matches[1]
$player=(Resolve-Path -LiteralPath (Join-Path $SteamApps "common/Witch's Apocalyptic Journey")).Path
$unity=(Get-Item -LiteralPath (Join-Path $player 'UnityPlayer.dll')).VersionInfo.ProductVersion
$data=Join-Path $player "Witch's Apocalyptic Journey_Data"
$out=Join-Path $root "开发参考资料/资源解包/$build"
$export=Join-Path $out '导出'
$log=Join-Path $out '解包.log'
$assets=Join-Path $export 'ExportedProject/Assets'
$packed=Test-Path -LiteralPath "$data/data.unity3d" -PathType Leaf
function Read-GameInputHashes {
    $list=@(Get-ChildItem -LiteralPath $data -File | Where-Object { $_.Name -match '^(data\.unity3d|globalgamemanagers(\.assets)?|level\d+|.*\.(assets|resS|resource))$' })
    $list+=Get-ChildItem -LiteralPath "$data/StreamingAssets/aa" -File -Recurse | Where-Object { $_.Name -match '\.bundle$|^(settings\.json|catalog\.(hash|bin|json))$' }
    foreach($f in ($list|Sort-Object FullName)){
        [pscustomobject][ordered]@{path=[IO.Path]::GetRelativePath($data,$f.FullName);bytes=$f.Length;sha256=(Get-FileHash -LiteralPath $f.FullName).Hash.ToLowerInvariant()}
    }
}
$inputs=@(Read-GameInputHashes)
$before="$out/输入快照.json"
$previous="$out/解包清单.json"
$baseline=if(Test-Path -LiteralPath $before){$before}elseif(Test-Path -LiteralPath $previous){$previous}
if($VerifyOnly){$baseline=$previous}
if(($IndexOnly -or $VerifyOnly) -and $baseline){
    $record=Get-Content -LiteralPath $baseline -Raw | ConvertFrom-Json
    if($record.steamBuild -ne $build -or !$record.inputs -or (Compare-Object @($record.inputs) $inputs -Property path,bytes,sha256)){
        throw 'Source differs from the recorded extraction. Keep the existing export and its index.'
    }
}
if(!$IndexOnly -and !$VerifyOnly){
    if(Test-Path -LiteralPath $out){throw "Keep the existing reference at $out. Use -IndexOnly for a finished extraction."}
    $saved=@{}
    foreach($name in 'DOTNET_BUNDLE_EXTRACT_BASE_DIR','TEMP','TMP'){$saved[$name]=[Environment]::GetEnvironmentVariable($name,'Process')}
    try{
    $work=[IO.Directory]::CreateDirectory("$root/build").FullName
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR=[IO.Directory]::CreateDirectory("$work/.asset-ripper").FullName
    $env:TEMP=[IO.Directory]::CreateDirectory("$work/.tmp").FullName
    $env:TMP=$env:TEMP
    $null=[IO.Directory]::CreateDirectory($out)
    [ordered]@{steamBuild=$build;unity=$unity;inputs=$inputs} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $before -Encoding utf8NoBOM
    $listener=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    $listener.Start()
    $port=$listener.LocalEndpoint.Port
    $listener.Stop()
    $api="http://127.0.0.1:$port"
    $proc=Start-Process -FilePath $Tool -WorkingDirectory $work -WindowStyle Hidden -PassThru -ArgumentList @('--headless','--port',$port,'--log-path',('"'+$log+'"'))
    try {
        $ready=$false
        for($i=0;$i -lt 120 -and !$proc.HasExited;$i++){
            try{ $ready=(Invoke-WebRequest "$api/" -TimeoutSec 2).StatusCode -eq 200; if($ready){break} }catch{Start-Sleep -Milliseconds 500}
        }
        if(!$ready -or $proc.HasExited){throw "Cannot start AssetRipper. See $log"}
        # Pass the player folder. New builds have a UnityFS player bundle plus Addressables.
        $null=Invoke-WebRequest "$api/LoadFolder" -Method Post -Body @{path=$player} -TimeoutSec 1800
        if($proc.HasExited -or (Test-Path -LiteralPath $export)){throw 'Export must use a new destination'}
        $null=Invoke-WebRequest "$api/Export/UnityProject" -Method Post -Body @{path=$export} -TimeoutSec 3600
        & "$PSScriptRoot/Save-GameObjects.ps1" -Port $port -Build $build
    } finally {
        if(!$proc.HasExited){$proc.Kill();$proc.WaitForExit()}
        $proc.Dispose()
    }
    }finally{
        foreach($name in $saved.Keys){[Environment]::SetEnvironmentVariable($name,$saved[$name],'Process')}
    }
}
if(!$VerifyOnly -and (Compare-Object $inputs @(Read-GameInputHashes) -Property path,bytes,sha256)){
    throw 'Game changed during extraction or indexing'
}
if((Get-Content -Raw -LiteralPath $acf) -notmatch ('"buildid"\s+"'+$build+'"')){throw 'Steam build changed'}
$report=Get-Content -Raw -LiteralPath $log
if($report -notmatch 'Finished post-export' -or $report -match '\[Error\]|\[Fatal\]'){throw "Incomplete export. See $log"}
if($report -notmatch 'ExportProgress : \((\d+)/\1\)'){throw 'Missing final export count'}
$groups=[int]$Matches[1]
if($report -notmatch 'AssetRipper Version: ([\d.]+)'){throw 'Missing AssetRipper version'}
$toolVersion=$Matches[1]
if($packed -and !$report.Contains("Asset bundle 'data.unity3d'")){throw 'Player bundle missing from log'}
$bundles=@($inputs | Where-Object {$_.path.EndsWith('.bundle')})
foreach($file in $bundles){
    $id=[IO.Path]::GetFileNameWithoutExtension($file.path)
    if(!$report.Contains("Asset bundle '$id'")){throw "Missing Addressable $id"}
    if((Get-FileHash -LiteralPath (Join-Path $assets $file.path)).Hash -ne $file.sha256){throw "Mismatched bundle $id"}
}
foreach($name in 'DataConfigs/Data','DataConfigs/Text','GameResources','Scenes','Scripts','StreamingAssets/aa'){
    if(!(Test-Path -LiteralPath "$assets/$name")){throw "Missing $name"}
}
$files=Get-ChildItem -LiteralPath $assets -File -Recurse -Exclude '*.meta'
$issues=@(Get-Content -LiteralPath $log | Where-Object {$_ -match '\[Warning\]'})
if(!(Get-Item -LiteralPath "$export/AuxiliaryFiles/path_id_map.json").Length){throw 'Missing object mapping'}
$details="$out/序列化对象"
$objects=Get-Content -Raw -LiteralPath "$details/索引.json" | ConvertFrom-Json
if(!($objects|Where-Object type -eq 'Shader')){throw 'Missing shader index'}
if($report.Contains("Unable to convert 'LiberationSans SDF Atlas'") -and
    !($objects|Where-Object {$_.type -eq 'Texture2D' -and $_.name -eq 'LiberationSans SDF Atlas'})){
    throw 'Missing serialized font atlas'
}
$seen=[Collections.Generic.HashSet[string]]::new()
foreach($item in $objects){
    if($item.file -notmatch '^(Shader|Texture2D)/[0-9-]+\.json\.gz$' -or $Matches[1] -ne $item.type -or !$seen.Add($item.file)){
        throw "Invalid serialized object $($item.file)"
    }
    $file=[IO.File]::OpenRead((Join-Path $details $item.file))
    try{
        $zip=[IO.Compression.GZipStream]::new($file,[IO.Compression.CompressionMode]::Decompress)
        try{
            $doc=[Text.Json.JsonDocument]::Parse($zip)
            try{
                $value=$doc.RootElement
                if($item.type -eq 'Shader'){
                    if($value.GetProperty('m_CompressedBlob').GetBytesFromBase64().Length -ne $item.compressedBlobLength){throw "Truncated shader $($item.file)"}
                }elseif($value.GetProperty('m_Width').GetInt32() -ne $item.width -or $value.GetProperty('m_Height').GetInt32() -ne $item.height){
                    throw "Inconsistent atlas dimensions $($item.file)"
                }
            }finally{$doc.Dispose()}
        }finally{$zip.Dispose()}
    }finally{$file.Dispose()}
}
if($VerifyOnly){
    if($unity -ne $record.unity -or $packed -ne $record.packed -or $toolVersion -ne $record.assetRipper -or
       $files.Count -ne $record.files -or $groups -ne $record.groups -or $bundles.Count -ne $record.addressables -or
       $issues.Count -ne $record.warnings.Count){throw 'Export and recorded metadata differ'}
    "Verified Steam $build, $groups groups, $($bundles.Count) bundles, $($objects.Count) serialized objects"
    return
}
[ordered]@{steamBuild=$build;unity=$unity;assetRipper=$toolVersion;packed=$packed;addressables=$bundles.Count;groups=$groups
    files=$files.Count;inputs=$inputs;warnings=$issues;indexOnly=[bool]$IndexOnly;beforeSnapshot=(Test-Path -LiteralPath $before)} |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$out/解包清单.json" -Encoding utf8NoBOM
@"
# 宿主 $build 的本机只读参考

Unity $unity，AssetRipper $toolVersion。播放器打包 $packed，另核对 $($bundles.Count) 个 Addressables 包。
导出 $groups 组、$($files.Count) 个非 meta 文件。共 $($issues.Count) 行警告，详见解包清单和日志。

- 开始前输入快照存在 $(Test-Path -LiteralPath $before)。无快照时，哈希记录的是导出后核对的本机输入。
- 数据表、文本、预制体和原生素材在 导出/ExportedProject/Assets 下。
- 路径和对象号映射在 导出/AuxiliaryFiles/path_id_map.json。Shader 与字体序列化详情见 序列化对象/索引.json。
- 本地研究使用，不随 MOD 分发。磁盘含有 DLC 定义不能代表账号可以使用。
"@ | Set-Content -LiteralPath "$out/阅读说明.md" -Encoding utf8NoBOM
Get-Content -LiteralPath "$out/阅读说明.md"
