[CmdletBinding()]
param(
    [switch]$Reference,
    [switch]$Preview,
    [string]$Ffmpeg = 'D:/ThirdLibrary/ffmpeg/ffmpeg-8.1-essentials_build/bin/ffmpeg.exe',
    [string]$Psd2Live = 'D:/ThirdLibrary/PSD2Live/3.11.0',
    [string]$Jdk = 'D:/ThirdLibrary/Temurin/25.0.5.1+2/jdk-25.0.5.1+2',
    [string]$KotlinCache = 'D:/ThirdLibrary/Gradle/cache/caches/modules-2/files-2.1/org.jetbrains.kotlin'
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$art = Join-Path $repo '相关资源工程/live2D制作/Olimya'
$source = (Resolve-Path -LiteralPath (Join-Path $art 'model/Olimya-Scene.psd2live')).Path
$work = [IO.Directory]::CreateDirectory((Join-Path $repo 'build/OlimyaPortrait')).FullName
$classes = [IO.Directory]::CreateDirectory((Join-Path $work 'export-classes')).FullName
$output = Join-Path $work 'publish'
$app = Join-Path $Psd2Live 'app'
$compiler = (Get-ChildItem "$KotlinCache/kotlin-compiler-embeddable/2.4.10/*/*.jar" -File).FullName
$deps = (Get-ChildItem -LiteralPath $app -Filter '*.jar' -File).FullName -join ';'
$friend = (Get-ChildItem -LiteralPath $app -Filter 'psd2live-3.11.0-*.jar' -File).FullName
$java = Join-Path $Jdk 'bin/java.exe'
$opts = @('-XX:-UsePerfData','-Xmx10g','-Djava.awt.headless=true',"-Djava.io.tmpdir=$work",
    "-Duser.home=$work","-Dskiko.library.path=$app","-Dcompose.application.resources.dir=$app/resources",
    '-Dfile.encoding=UTF-8','--enable-native-access=ALL-UNNAMED')
$priorTemp = $env:TEMP
$priorTmp = $env:TMP
try {
    $env:TEMP = $env:TMP = $work
    $compile = @('-cp',"$compiler;$app/*",'org.jetbrains.kotlin.cli.jvm.K2JVMCompiler','-no-stdlib','-no-reflect',
        '-jvm-target','21',"-Xfriend-paths=$friend",'-cp',$deps,'-d',$classes,(Join-Path $PSScriptRoot '../WunaPortrait/Export.kt'))
    # Use the same in-memory preferences as the art workspace, independent of the interactive editor's registry.
    $compile += Join-Path $PSScriptRoot '../LoneerPortrait/Adventure/BuildPreferences.kt'
    & $java @opts @compile
    if ($LASTEXITCODE) { throw 'Olimya exporter compilation failed.' }
    $opts += '-Djava.util.prefs.PreferencesFactory=BuildPreferences'
    $run = @('-cp',"$classes;$app/*",'ExportKt',$source,$output,'--invitation')
    if ($Reference) { $run += '--reference' }
    if ($Preview) {
        $previewDir=[IO.Directory]::CreateDirectory((Join-Path $art 'preview')).FullName
        $run += @('--video',$Ffmpeg,(Join-Path $previewDir 'Olimya-Invitation-Cubism.mp4'))
    }
    & $java @opts @run
    if ($LASTEXITCODE) { throw 'Olimya scene export failed.' }
    $skin=Join-Path $output 'Skins/Invitation/Live2D'
    [void][IO.Directory]::CreateDirectory((Join-Path $skin 'Layouts'))
    Copy-Item -LiteralPath "$PSScriptRoot/Olimya.model3.json" -Destination $skin
    Copy-Item -LiteralPath "$PSScriptRoot/GameEntry.json" -Destination "$skin/Layouts"
    Write-Output "Olimya Invitation P03 staged in $skin"
} finally {
    $env:TEMP = $priorTemp
    $env:TMP = $priorTmp
}
