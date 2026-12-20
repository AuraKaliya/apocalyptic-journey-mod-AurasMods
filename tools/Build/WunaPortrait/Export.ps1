[CmdletBinding()]
param(
    [switch]$Reference,
    [switch]$Sprites,
    [string]$Psd2Live = 'D:/ThirdLibrary/PSD2Live/3.11.0',
    [string]$Jdk = 'D:/ThirdLibrary/Temurin/25.0.5.1+2/jdk-25.0.5.1+2',
    [string]$KotlinCache = 'D:/ThirdLibrary/Gradle/cache/caches/modules-2/files-2.1/org.jetbrains.kotlin'
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$art = Join-Path $repo '相关资源工程/live2D制作/Wuna'
$source = (Resolve-Path -LiteralPath (Join-Path $art 'model/Wuna-Scene-P07.psd2live')).Path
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
    if ($Sprites) { $compile += (Join-Path $PSScriptRoot 'WhiteSun.kt') }
    # Use the same in-memory preferences as the art workspace, independent of the interactive editor's registry.
    $preferences = Join-Path $art '../Player/src/BuildPreferences.kt'
    $isolated = Test-Path -LiteralPath $preferences -PathType Leaf
    if ($isolated) { $compile += $preferences }
    & $java @opts @compile
    if ($LASTEXITCODE) { throw 'Wuna exporter compilation failed.' }
    if ($isolated) { $opts += '-Djava.util.prefs.PreferencesFactory=BuildPreferences' }
    if ($Sprites) {
        $resources = Join-Path $repo 'src/resource/Terrias'
        $run = @('-cp',"$classes;$app/*",'WhiteSunKt',(Split-Path -Parent $art),
            (Join-Path $resources 'GUI/Masters/Wuna/WhiteSun'),(Join-Path $resources 'Resources/Characters/Wuna'),
            (Join-Path $output 'Skins/WhiteSun'))
        & $java @opts @run
        if ($LASTEXITCODE) { throw 'Wuna sprite export failed.' }
        if (!$Reference) { return }
    }
    $run = @('-cp',"$classes;$app/*",'ExportKt',$source,$output)
    if ($Reference) { $run += '--reference' }
    & $java @opts @run
    if ($LASTEXITCODE) { throw 'Wuna scene export failed.' }
    # Include the exact entry and layout so the staged directory can be checked before packaging.
    $skin = Join-Path $output 'Skins/WhiteSun/Live2D'
    [void][IO.Directory]::CreateDirectory((Join-Path $skin 'Layouts'))
    Copy-Item -LiteralPath (Join-Path $art 'authoring/Runtime/Wuna.model3.json') -Destination $skin
    Copy-Item -LiteralPath (Join-Path $art 'authoring/Runtime/GameEntry.json') -Destination (Join-Path $skin 'Layouts')
    Write-Output "Staged complete Wuna P07 portrait in $skin"
} finally {
    $env:TEMP = $priorTemp
    $env:TMP = $priorTmp
}
