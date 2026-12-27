#requires -Version 7.4
param([ValidateSet('compile','layers','make','check','cli','export')][string]$action='check',
      [switch]$ReplaceExisting, [ValidateSet('Loneer','Olimya','Columbina')]$Actor='Loneer')
$ErrorActionPreference='Stop'
$oldPath=$env:PATH; $oldJdk=$env:JAVA_HOME; $oldTemp=$env:TEMP; $oldTmp=$env:TMP; $oldFf=$env:ADVENTURE_FFMPEG
$repo=(Resolve-Path -LiteralPath "$PSScriptRoot/../../../..").Path
$tools="$repo/tools/Build/${Actor}Portrait/Adventure"
$skin=@{Loneer='Starlake';Olimya='Invitation';Columbina='MoonTide'}[$Actor]
$root=[IO.Directory]::CreateDirectory("$repo/相关资源工程/live2D制作/$Actor-Adventure").FullName
$source=[IO.Directory]::CreateDirectory("$root/assets/source").FullName
if (!(Test-Path -LiteralPath "$source/$Actor-Adventure.png")) {
    Copy-Item -LiteralPath "$repo/src/resource/Terrias/GUI/Masters/$Actor/$skin/Idle.png" -Destination "$source/$Actor-Adventure.png"
}
foreach ($file in 'Live2D.json','Review.cmd') {
    if (!(Test-Path -LiteralPath "$root/$file")) { Copy-Item -LiteralPath "$tools/$file" -Destination $root }
}
$build=Join-Path $root 'build'
$stage=Join-Path $build 'psd2live-sdk-staging'
$env:TEMP=$build; $env:TMP=$build
$install='D:\ThirdLibrary\PSD2Live\3.11.0'
$jdk='D:\ThirdLibrary\Temurin\25.0.5.1+2\jdk-25.0.5.1+2'
$env:JAVA_HOME=$jdk; $env:PATH="$jdk\bin;$install;$env:PATH"
$app=Join-Path $install 'app'
$classes=Join-Path $build 'psd2live-classes'
$cache='D:\ThirdLibrary\Gradle\cache\caches\modules-2\files-2.1\org.jetbrains.kotlin'
$env:ADVENTURE_FFMPEG='D:\ThirdLibrary\ffmpeg\ffmpeg-8.1-essentials_build\bin\ffmpeg.exe'
Push-Location -LiteralPath $root
try{
    if($action -in @('compile','cli','export')){$stage=$build}
    foreach($d in @($build,$stage,$classes)){[IO.Directory]::CreateDirectory($d)|Out-Null}
    $targets=@("$Actor-Adventure")
    if($action -eq 'make' -and !$ReplaceExisting){
        foreach($t in $targets){foreach($p in @("model/$t.psd","model/$t.psd2live","layers/$t")){
           if(Test-Path -LiteralPath $p){throw "Existing $p. Back up before rebuilding with -ReplaceExisting."}
        }}
    }
    $opts=@('-XX:-UsePerfData','-Xmx10g','-Djava.awt.headless=true',"-Djava.io.tmpdir=$stage","-Duser.home=$stage","-Dskiko.library.path=$app","-Dcompose.application.resources.dir=$app\resources",'-Dfile.encoding=UTF-8','-Dstdout.encoding=UTF-8','-Dstderr.encoding=UTF-8','--enable-native-access=ALL-UNNAMED')
    if($action -eq 'compile'){
        $cc=(Get-ChildItem -Path "$cache\kotlin-compiler-embeddable\2.4.10\*\*.jar").FullName
        $deps=(Get-ChildItem -LiteralPath $app -File -Filter '*.jar').FullName -join ';'
        $friend=(Get-ChildItem -LiteralPath $app -Filter 'psd2live-3.11.0-*.jar').FullName
        $sources=@((Get-ChildItem -LiteralPath $tools -Filter '*.kt').FullName)
        if ($Actor -eq 'Olimya') { $sources+=Join-Path $PSScriptRoot 'Standing.kt' }
        if ($Actor -ne 'Loneer'){
            foreach($unit in 'Native','BuildPreferences','Photoshop','Adventure','Export','Skinning','Raster'){
                $sources+=Join-Path $PSScriptRoot "$unit.kt"
            }
        }
        if(!(Test-Path -LiteralPath $classes)){New-Item -ItemType Directory -Path $classes|Out-Null}
        $arguments=@('-cp',"$cc;$app\*",'org.jetbrains.kotlin.cli.jvm.K2JVMCompiler','-no-stdlib','-no-reflect','-jvm-target','21',"-Xfriend-paths=$friend",'-cp',$deps,'-d',$classes)+@($sources)
        & java @opts @arguments
        if($LASTEXITCODE -ne 0){throw "PSD2Live compilation failed"}
        [void][IO.Directory]::CreateDirectory((Join-Path $root 'preview'))
    }elseif($action -eq 'cli'){
        foreach($t in $targets){
            & java @opts '-Djava.util.prefs.PreferencesFactory=BuildPreferences' -cp "$classes;$app\*" io.github.psd2live.MainKt animation list "$root\model\$t.psd2live"
            if($LASTEXITCODE){throw "CLI failed: $t"}
        }
    }else{
        & java @opts '-Djava.util.prefs.PreferencesFactory=BuildPreferences' -cp "$classes;$app\*" AdventureKt $action
    }
    if($LASTEXITCODE -ne 0){throw "PSD2Live $action failed ($LASTEXITCODE)"}
}finally{
    Pop-Location
    $env:PATH=$oldPath; $env:JAVA_HOME=$oldJdk; $env:TEMP=$oldTemp; $env:TMP=$oldTmp; $env:ADVENTURE_FFMPEG=$oldFf
}
