#requires -Version 7.4
[CmdletBinding()]
param(
    [ValidateSet('Draft','Create','Render','Verify',IgnoreCase=$false)][string]$Task='Draft',
    [ValidatePattern('^R[0-9]{2,4}$')][string]$Revision='R01',
    [ValidatePattern('^R[0-9]{2,4}$')][string]$FromRevision,
    [switch]$Browser,
    [string]$Library='D:\ThirdLibrary'
)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$work=Join-Path $repo 'build/AdventureAnimation/Wuna'
$classes=Join-Path $work 'classes'
$art=Join-Path $repo '相关资源工程/live2D制作/Wuna-Adventure'
$dest=if($Task -eq 'Draft'){Join-Path $work 'Draft'}else{Join-Path $art "动作审片/$Revision"}
$app=Join-Path $Library 'PSD2Live/3.11.0/app'
$jdk=Join-Path $Library 'Temurin/25.0.5.1+2/jdk-25.0.5.1+2/bin/java.exe'
$compiler=(Get-ChildItem -Path "$Library/Gradle/cache/caches/modules-2/files-2.1/org.jetbrains.kotlin/kotlin-compiler-embeddable/2.4.10/*/*.jar").FullName
$friend=(Get-ChildItem -LiteralPath $app -Filter 'psd2live-3.11.0-*.jar').FullName
$encoder=Join-Path $Library 'ffmpeg/ffmpeg-8.1-essentials_build/bin/ffmpeg.exe'
if($Task -in 'Create','Render' -and (Test-Path -LiteralPath $dest)){throw "审片目录已存在，保留修改并另选 -Revision。$dest"}
if($Task -eq 'Render'){
    if(!$FromRevision){throw '从已有工程渲染时须指定 -FromRevision 和新的 -Revision。'}
    $inputModel=Join-Path $art "动作审片/$FromRevision/model/Wuna.psd2live"
    if(!(Test-Path -LiteralPath $inputModel -PathType Leaf)){throw "缺少审片工程 $inputModel"}
}
if($Task -eq 'Verify' -and !(Test-Path -LiteralPath "$dest/model/Wuna.psd2live")){throw "缺少审片工程 $dest"}
$oldNodePath=$env:NODE_PATH
$oldTemp=$env:TEMP
$oldTmp=$env:TMP
try {
    [void][IO.Directory]::CreateDirectory($classes)
    $env:TEMP=$work
    $env:TMP=$work
    $modules=Join-Path $HOME '.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules'
    $env:NODE_PATH=(@($oldNodePath,$modules) | Where-Object {$_}) -join ';'
    & node -e "require('@napi-rs/canvas')"
    if($LASTEXITCODE){throw '请在 NODE_PATH 中指定 @napi-rs/canvas'}
    $opts=@('-XX:-UsePerfData','-Xmx6g','-Djava.awt.headless=true',"-Djava.io.tmpdir=$work","-Duser.home=$work",
        "-Dskiko.library.path=$app","-Dcompose.application.resources.dir=$app\resources",'-Dfile.encoding=UTF-8',
        '-Dstdout.encoding=UTF-8','-Dstderr.encoding=UTF-8','--enable-native-access=ALL-UNNAMED')
    $sources=@((Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.kt' | Sort-Object Name).FullName)
    $stamp=Join-Path $work 'inputs.sha256'
    $key=(Get-FileHash -LiteralPath ($sources+@($PSCommandPath,$friend,$compiler))).Hash -join ';'
    if(!(Test-Path -LiteralPath "$classes/StudioKt.class") -or !(Test-Path -LiteralPath $stamp) -or (Get-Content -LiteralPath $stamp -Raw).Trim() -ne $key){
        $deps=(Get-ChildItem -LiteralPath $app -Filter '*.jar').FullName -join ';'
        & $jdk @opts -cp "$compiler;$app\*" org.jetbrains.kotlin.cli.jvm.K2JVMCompiler -no-stdlib -no-reflect -jvm-target 21 "-Xfriend-paths=$friend" -cp $deps -d $classes @sources
        if($LASTEXITCODE){throw '动画工具编译失败'}
        Set-Content -LiteralPath $stamp -Value $key
    }
    if($Task -eq 'Render'){
        [void][IO.Directory]::CreateDirectory((Join-Path $dest 'model'))
        [IO.File]::Copy($inputModel,(Join-Path $dest 'model/Wuna.psd2live'),$false)
    }
    & $jdk @opts '-Djava.util.prefs.PreferencesFactory=BuildPreferences' -cp "$classes;$app\*" StudioKt $Task $art $dest $work $PSScriptRoot
    if($LASTEXITCODE){throw "动画工作台 $Task 执行失败"}
    & node (Join-Path $PSScriptRoot 'Review.cjs') $Task $dest $encoder
    if($LASTEXITCODE){throw '离线合成或回读失败'}
    if($Browser){
        & node (Join-Path $PSScriptRoot 'CheckReview.cjs') $dest $work
        if($LASTEXITCODE){throw '浏览器审片检查失败'}
    }
    Write-Output (Join-Path $dest 'index.html')
}finally{
    $env:NODE_PATH=$oldNodePath
    $env:TEMP=$oldTemp
    $env:TMP=$oldTmp
}
