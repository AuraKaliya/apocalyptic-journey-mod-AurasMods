#requires -Version 7.4
[CmdletBinding()]
param(
    [ValidateSet('Pose','Body','Look','Film','Check','All')][string]$Task='All',
    [string]$Library='D:\ThirdLibrary',
    [string]$Model
)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath "$PSScriptRoot/../../..").Path
$art=Join-Path $repo '相关资源工程/live2D制作/Wuna-Adventure'
$work=Join-Path $repo 'build/AdventureAnimation/Wuna/Manifestation'
$classes=Join-Path $work 'classes'
if($Task -in 'Pose','Look'){$work=Join-Path $work 'Proof'}
$ff="$Library/ffmpeg/ffmpeg-8.1-essentials_build/bin/ffmpeg.exe"
$env:NODE_PATH=(@($env:NODE_PATH,"$HOME/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules") | Where-Object {$_}) -join ';'
[void][IO.Directory]::CreateDirectory($work)
$env:TEMP=$env:TMP=$work
if($Model){$Model=(Resolve-Path -LiteralPath $Model).Path}
Push-Location -LiteralPath $work
try{
    if($Task -in 'Pose','Body','All'){
        $app=Join-Path $Library 'PSD2Live/3.11.0/app'
        $java=Join-Path $Library 'Temurin/25.0.5.1+2/jdk-25.0.5.1+2/bin/java.exe'
        $compiler=(Get-ChildItem -Path "$Library/Gradle/cache/caches/modules-2/files-2.1/org.jetbrains.kotlin/kotlin-compiler-embeddable/2.4.10/*/*.jar").FullName
        $friend=(Get-ChildItem -LiteralPath $app -Filter 'psd2live-3.11.0-*.jar').FullName
        $opts=@('-XX:-UsePerfData','-Xmx5g','-Djava.awt.headless=true',"-Djava.io.tmpdir=$work","-Duser.home=$work",
            "-Dskiko.library.path=$app","-Dcompose.application.resources.dir=$app\resources",'-Dfile.encoding=UTF-8',
            '-Dstdout.encoding=UTF-8','-Dstderr.encoding=UTF-8','--enable-native-access=ALL-UNNAMED')
        $base=Split-Path -Parent $PSScriptRoot
        $sources=@('Studio.kt','Timeline.kt','PoseRig.kt','Frames.kt' | ForEach-Object { Join-Path $base $_ })+@("$PSScriptRoot/Solar.kt")
        $key=(Get-FileHash -LiteralPath ($sources+@($PSCommandPath,$friend,$compiler))).Hash -join ';'
        if(!(Test-Path -LiteralPath "$classes/SolarKt.class") -or !(Test-Path -LiteralPath 'inputs.sha256') -or
            (Get-Content -LiteralPath 'inputs.sha256' -Raw).Trim() -ne $key){
            [void][IO.Directory]::CreateDirectory($classes)
            $deps=(Get-ChildItem -LiteralPath $app -Filter '*.jar').FullName -join ';'
            & $java @opts -cp "$compiler;$app\*" org.jetbrains.kotlin.cli.jvm.K2JVMCompiler -no-stdlib -no-reflect -jvm-target 21 "-Xfriend-paths=$friend" -cp $deps -d $classes @sources
            if($LASTEXITCODE){throw '动作编译失败'}
            Set-Content -LiteralPath 'inputs.sha256' -Value $key
        }
        & $java @opts '-Djava.util.prefs.PreferencesFactory=BuildPreferences' -cp "$classes;$app\*" SolarKt $Task $art $work $base $Model
        if($LASTEXITCODE){throw '角色动作渲染失败'}
    }
    if($Task -in 'Look','Film','Check','All'){
        & node "$PSScriptRoot/Scene.cjs" $Task $repo $ff
        if($LASTEXITCODE){throw "审片 $Task 失败"}
    }
    if($Task -eq 'Check'){
        & node "$PSScriptRoot/Check.cjs" $work $work
        if($LASTEXITCODE){throw '浏览器审片检查失败'}
    }
}finally{Pop-Location}
