[CmdletBinding()]
param(
    [switch]$Reference,
    [string]$Psd2Live = 'D:/ThirdLibrary/PSD2Live/3.11.0',
    [string]$Jdk = 'D:/ThirdLibrary/Temurin/25.0.5.1+2/jdk-25.0.5.1+2',
    [string]$KotlinCache = 'D:/ThirdLibrary/Gradle/cache/caches/modules-2/files-2.1/org.jetbrains.kotlin'
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$art = Join-Path $repo '相关资源工程/live2D制作/Wuna'
$source = (Resolve-Path -LiteralPath (Join-Path $art 'model/Wuna-Scene-P06.psd2live')).Path
$work = [IO.Directory]::CreateDirectory((Join-Path $repo 'build/WunaPortrait')).FullName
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
        '-jvm-target','21',"-Xfriend-paths=$friend",'-cp',$deps,'-d',$classes,(Join-Path $PSScriptRoot 'Export.kt'))
    & $java @opts @compile
    if ($LASTEXITCODE) { throw 'Wuna exporter compilation failed.' }
    $run = @('-cp',"$classes;$app/*",'ExportKt',$source,$output)
    if ($Reference) { $run += '--reference' }
    & $java @opts @run
    if ($LASTEXITCODE) { throw 'Wuna scene export failed.' }
    # Include the exact entry and layout so the staged directory can be checked before packaging.
    [void][IO.Directory]::CreateDirectory((Join-Path $output 'Default/Layouts'))
    Copy-Item -LiteralPath (Join-Path $art 'authoring/Runtime/Wuna.model3.json') -Destination (Join-Path $output 'Default')
    Copy-Item -LiteralPath (Join-Path $art 'authoring/Runtime/GameEntry.json') -Destination (Join-Path $output 'Default/Layouts')
    Write-Output "Staged complete Wuna P06 portrait in $output/Default"
} finally {
    $env:TEMP = $priorTemp
    $env:TMP = $priorTmp
}
