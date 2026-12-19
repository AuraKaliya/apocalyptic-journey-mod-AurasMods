#requires -Version 7.4
[CmdletBinding()]
param([switch]$Existing,[switch]$Reauthor,[switch]$NoFilm,
    [string]$Jdk='D:/ThirdLibrary/Temurin/25.0.5.1+2/jdk-25.0.5.1+2',
    [string]$Psd2Live='D:/ThirdLibrary/PSD2Live/3.11.0',
    [string]$FFmpeg='D:/ThirdLibrary/ffmpeg/ffmpeg-8.1-essentials_build/bin/ffmpeg.exe',
    [string]$KotlinCache='D:/ThirdLibrary/Gradle/cache/caches/modules-2/files-2.1/org.jetbrains.kotlin')
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
$work=[IO.Directory]::CreateDirectory("$repo/build/Cinematics").FullName
$classes=[IO.Directory]::CreateDirectory("$work/prayer-classes").FullName
$source="$repo/相关资源工程/live2D制作/Loneer-Starlake/model/Loneer-Starlake.psd2live"
$output="$repo/src/resource/Terrias/GUI/Masters/SkillCinematics/Prayer"
if($Existing -and $Reauthor){throw 'Choose an existing scene or explicitly reauthor it.'}
if(!$Reauthor -and (Test-Path -LiteralPath "$output/Prayer.psd2live")){$Existing=$true}
if(!$Existing -and (Get-FileHash -LiteralPath $source).Hash -ne '444D5092D68CEEF38F920C3DE34515BCC17154ACECC666A5253C7961B354F483'){throw 'Recheck the source poses before authoring from a changed rig.'}
$app="$Psd2Live/app"
$deps=(Get-ChildItem -LiteralPath $app -Filter '*.jar' -File).FullName -join ';'
$friend=(Get-ChildItem -LiteralPath $app -Filter 'psd2live-3.11.0-*.jar' -File).FullName
$compiler=(Get-ChildItem "$KotlinCache/kotlin-compiler-embeddable/2.4.10/*/*.jar" -File).FullName
$opts=@('-XX:-UsePerfData','-Xmx9g','-Djava.awt.headless=true',"-Djava.io.tmpdir=$work","-Duser.home=$work",
    "-Dskiko.library.path=$app","-Dcompose.application.resources.dir=$app/resources",'-Dfile.encoding=UTF-8','--enable-native-access=ALL-UNNAMED')
function Get-PrayerInputDigest {
    @("$output/Prayer.psd2live","$PSScriptRoot/Prayer.kt","$PSScriptRoot/Prayer.ps1","$repo/tools/Build/WunaPortrait/Export.kt") |
        ForEach-Object { (Get-FileHash -LiteralPath $_).Hash.ToLowerInvariant() }
}
$before=if($Existing){Get-PrayerInputDigest}
$oldTemp=$env:TEMP
$oldTmp=$env:TMP
try{
    $env:TEMP=$env:TMP=$work
    $java="$Jdk/bin/java.exe"
    & $java @opts -cp "$compiler;$app/*" org.jetbrains.kotlin.cli.jvm.K2JVMCompiler -no-stdlib -no-reflect -jvm-target 21 "-Xfriend-paths=$friend" -cp $deps -d $classes "$repo/tools/Build/WunaPortrait/Export.kt" "$PSScriptRoot/Prayer.kt"
    if($LASTEXITCODE){throw 'Prayer compilation failed'}
    $extra=@()
    if($Existing){$extra+='--existing'}
    if($NoFilm){$extra+='--no-film'}
    & $java @opts -cp "$classes;$app/*" PrayerKt $source $output $work $FFmpeg @extra
    if($LASTEXITCODE){throw 'Prayer export failed'}
    if(!$NoFilm) {
        $current=Get-PrayerInputDigest
        if($Existing -and (Compare-Object $before $current -SyncWindow 0)){throw 'Source changed during rendering'}
        $movie=(Get-FileHash -LiteralPath "$work/Prayer.mov").Hash.ToLowerInvariant()
        @{sources=$current;movie=$movie}|ConvertTo-Json|Set-Content -LiteralPath "$work/PrayerSource.json" -Encoding utf8NoBOM
    }
}finally{$env:TEMP=$oldTemp;$env:TMP=$oldTmp}
