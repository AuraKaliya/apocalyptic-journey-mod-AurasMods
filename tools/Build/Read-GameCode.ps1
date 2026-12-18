#requires -Version 7.2
[CmdletBinding()]
param(
    [string]$SteamApps=(Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Steam/steamapps'),
    [string]$Tool='D:/Tools/ILSpyCmd/9.1.0.7988/ilspycmd.exe',
    [string]$DotNetRoot=$env:DOTNET_ROOT,
    [ValidateRange(1,8)][int]$Workers=3,
    [switch]$VerifyOnly
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
$manifest=Get-Content -Raw -LiteralPath (Join-Path $SteamApps 'appmanifest_3709430.acf')
if($manifest -notmatch '"buildid"\s+"([0-9]+)"'){throw 'Cannot identify the Steam build'}
$build=$Matches[1]
$player=Join-Path $SteamApps "common/Witch's Apocalyptic Journey"
$unity=(Get-Item -LiteralPath (Join-Path $player 'UnityPlayer.dll')).VersionInfo.ProductVersion
$managed=(Resolve-Path -LiteralPath (Join-Path $player "Witch's Apocalyptic Journey_Data/Managed")).Path
$out=Join-Path $root "开发参考资料/反编译/$build"
$previous=Join-Path $out '清单.json'
$main=@('Witch','Witch.Core','AllScripts','Assembly-CSharp')
if($VerifyOnly){
    $record=Get-Content -Raw -LiteralPath $previous | ConvertFrom-Json
    $files=Get-ChildItem -LiteralPath $managed -Filter '*.dll' -File
    if($record.steamBuild -ne $build -or $record.unity -ne $unity -or
       (Compare-Object @($files.Name) @($record.assemblies.assembly))){throw 'Host assembly set or version changed'}
    foreach($id in $main){if($files.BaseName -notcontains $id){throw "Missing host assembly $id"}}
    foreach($row in $record.assemblies){
        $id=[IO.Path]::GetFileNameWithoutExtension($row.assembly)
        $folder=if($main -contains $id){"游戏程序集/$id"}else{"随附程序集/$id"}
        $target=Join-Path $out $folder
        if($row.exit -or $row.output -ne $folder -or !$row.cs -or
            (Get-FileHash -LiteralPath (Join-Path $managed $row.assembly)).Hash -ne $row.sha256 -or
            !(Get-ChildItem -LiteralPath $target -Filter '*.csproj' -File) -or
            (Get-ChildItem -LiteralPath $target -Filter '*.cs' -File -Recurse).Count -ne $row.cs){
            throw "Incomplete or outdated reference for $id"
        }
        if($main -contains $id -and ($row.ilFile -ne "中间语言/$id/$id.il" -or
            !(Get-Item -LiteralPath "$out/中间语言/$id/$id.il").Length)){throw "Missing IL for $id"}
    }
    "Verified Steam $build, $($files.Count) assemblies and $($main.Count) IL files"
    return
}
if(Test-Path -LiteralPath $previous){throw "Reference already exists. Keep the recorded inputs at $previous"}
$saved=@{}
foreach($name in 'DOTNET_ROOT','DOTNET_CLI_HOME','TEMP','TMP'){$saved[$name]=[Environment]::GetEnvironmentVariable($name,'Process')}
try {
if(!$DotNetRoot){$DotNetRoot='D:/ThirdLibrary/dotnet/8.0.428'}
$env:DOTNET_ROOT=$DotNetRoot
$env:DOTNET_CLI_HOME=[IO.Directory]::CreateDirectory("$root/build/.dotnet").FullName
$env:TEMP=[IO.Directory]::CreateDirectory("$root/build/.tmp").FullName
$env:TMP=$env:TEMP
$version=(& $Tool --version | Select-Object -First 1)
if($LASTEXITCODE){throw 'ILSpyCmd not available'}
$inputs=Get-ChildItem -LiteralPath $managed -Filter '*.dll' -File |
    Sort-Object @{Expression={$main -notcontains $_.BaseName}},Name
foreach($id in $main){if($inputs.BaseName -notcontains $id){throw "Missing host assembly $id"}}
$hashes=@{}
foreach($f in $inputs){$hashes[$f.Name]=(Get-FileHash -LiteralPath $f.FullName).Hash}
$rows=$inputs | ForEach-Object -Parallel {
    $ErrorActionPreference='Stop'
    $bin=$_.FullName
    $id=$_.BaseName
    $isGame=$using:main -contains $id
    $folder=if($isGame){"游戏程序集/$id"}else{"随附程序集/$id"}
    $target=Join-Path $using:out $folder
    $hash=(Get-FileHash -LiteralPath $bin).Hash.ToLowerInvariant()
    $toolPath=$using:Tool
    & $toolPath --disable-updatecheck -p -o $target -r $using:managed $bin | Out-Null
    $result=[ordered]@{assembly=$_.Name;sha256=$hash;output=$folder;exit=$LASTEXITCODE
        cs=(Get-ChildItem -LiteralPath $target -Filter '*.cs' -Recurse -File).Count
        project=[bool](Get-ChildItem -LiteralPath $target -Filter '*.csproj' -File)}
    if($isGame){
        $ild=Join-Path $using:out "中间语言/$id"
        & $toolPath --disable-updatecheck -il -o $ild -r $using:managed $bin | Out-Null
        if($LASTEXITCODE -or !(Test-Path -LiteralPath "$ild/$id.il")){throw "Failed IL for $id"}
        $result.ilFile="中间语言/$id/$id.il"
    }
    if((Get-FileHash -LiteralPath $bin).Hash -ne $hash){throw "Input changed during extraction $id"}
    [pscustomobject]$result
} -ThrottleLimit $Workers
$invalid=@($rows | Where-Object {$_.exit -or !$_.project -or !$_.cs})
if($invalid.Count -or $rows.Count -ne $inputs.Count){throw "Incomplete extraction $($rows.Count)/$($inputs.Count) $($invalid.assembly)"}
$final=Get-ChildItem -LiteralPath $managed -Filter '*.dll' -File
if((Compare-Object @($inputs.Name) @($final.Name)) -or (Get-Content -Raw -LiteralPath (Join-Path $SteamApps 'appmanifest_3709430.acf')) -notmatch ('"buildid"\s+"'+$build+'"')){
    throw 'Game build or assembly list changed during extraction'
}
foreach($row in $rows){
    if($hashes[$row.assembly] -ne $row.sha256 -or (Get-FileHash -LiteralPath (Join-Path $managed $row.assembly)).Hash -ne $row.sha256){
        throw "Assembly changed during extraction $($row.assembly)"
    }
}
[ordered]@{steamBuild=$build;unity=$unity;tool=$version;assemblies=@($rows | Sort-Object assembly)} |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $previous -Encoding utf8NoBOM
$total=($rows | Measure-Object cs -Sum).Sum
@"
# 托管代码 · Steam 构建 $build

$unity · $version

$($rows.Count) 个程序集，$total 个 C# 文件。各 DLL 的 SHA-256、导出工程和源码数量见清单.json。四个游戏程序集附完整 IL，用于复核反编译器未能还原的指令。工程用于本机查阅，未编译为游戏或 MOD，不随包分发。
"@ | Set-Content -LiteralPath "$out/阅读说明.md" -Encoding utf8NoBOM
"Read $($rows.Count) assemblies, $total source files. $previous"
} finally {
    foreach($name in $saved.Keys){[Environment]::SetEnvironmentVariable($name,$saved[$name],'Process')}
}
