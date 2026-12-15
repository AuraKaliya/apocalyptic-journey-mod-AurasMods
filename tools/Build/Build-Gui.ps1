[CmdletBinding()]
param(
    [string]$Unity='D:/Unity/6000.0.46f1/Editor/Unity.exe',
    [ValidateSet('Import','Build','Operations','Verify','Preview','SettingsPreview','Components','PreviewComponents','PreviewStudio','VerifyComponents','VerifyMedia')][string]$Task='Build',
    [ValidateSet('Release','Debug')][string]$Configuration='Release',
    [switch]$DesktopSession
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$project=(Resolve-Path -LiteralPath "$root/src/resource/UnityProject").Path
$editor=(Get-Item -LiteralPath $Unity)
$version=((Get-Content "$project/ProjectSettings/ProjectVersion.txt" -First 1) -split ': ')[1]
if(-not $editor.VersionInfo.ProductVersion.StartsWith($version)){throw "Expected Unity $version"}
$work=[IO.Directory]::CreateDirectory("$root/build/gui").FullName
$log=Join-Path $work ("Unity-$Task-" + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '.log')
$method=switch($Task){
    Import {'LibraryArtwork.Import'}
    Preview {'LibrarySearchBuilder.ExportLayout'}
    SettingsPreview {'LibrarySearchBuilder.PreviewGameSettings'}
    Components {'CoreCommonBuilder.Build'}
    VerifyMedia {'MediaResourceChecks.Verify'}
    VerifyComponents {'CoreCommonBuilder.Verify'}
    PreviewStudio {'CoreCommonBuilder.PreviewStudio'}
    PreviewComponents {'CoreCommonBuilder.Preview'}
    default {"LibrarySearchBuilder.$Task"}
}
$graphics=if($Task -in 'Preview','SettingsPreview','PreviewComponents','PreviewStudio'){'-force-d3d11'}else{'-nographics'}
$cmdline='-batchmode '+$graphics+' -quit -buildTarget Win64 -projectPath "'+$project+'" -executeMethod Aura.Gui.Editor.'+$method+' -logFile "'+$log+'"'
if($Task -in 'VerifyMedia','PreviewStudio'){$cmdline+=' -auraConfiguration '+$Configuration}
# Unity arbitrates project access. A previous failed batch can leave an unowned lock file.
Write-Output "Unity $version / $Task / $log"
if($DesktopSession){
    # A packaged terminal may be unable to follow the Editor's existing AppData junctions.
    $windows=(New-Object -ComObject Shell.Application).Windows()
    $desktop=$windows | Where-Object { $_.FullName -like '*\explorer.exe' } | Select-Object -First 1
    if(-not $desktop){
        # Resolve Explorer's desktop shell when no folder windows are open (SWC_DESKTOP, SWFO_NEEDDISPATCH).
        $hwnd=0
        $desktop=$windows.FindWindowSW(0,0,8,[ref]$hwnd,1)
    }
    if(-not $desktop){throw 'An interactive Windows desktop is required for -DesktopSession.'}
    $desktop.Document.Application.ShellExecute($editor.FullName,$cmdline,$root,'open',0)
    $until=(Get-Date).AddMinutes(6)
    do {
        Start-Sleep -Milliseconds 800
        if((Get-Date) -gt $until){throw "Unity did not terminate within six minutes. Inspect $log"}
        $tail=if(Test-Path -LiteralPath $log){(Get-Content -LiteralPath $log -Tail 10) -join [Environment]::NewLine}
    } until($tail -match 'terminate with return code|Exiting batchmode|Aborting batchmode|Scripts have compiler errors|Fatal Error')
} else {
    $savedTemp=$env:TEMP; $savedTmp=$env:TMP
    try {
        $env:TEMP=[IO.Directory]::CreateDirectory("$root/build/.tmp").FullName; $env:TMP=$env:TEMP
        $process=Start-Process -FilePath $editor.FullName -ArgumentList $cmdline -WorkingDirectory $root -WindowStyle Hidden -PassThru -Wait
        if($process.ExitCode){throw "Unity returned $($process.ExitCode). Inspect $log"}
    } finally { $env:TEMP=$savedTemp; $env:TMP=$savedTmp }
}
$summary=Select-String -LiteralPath $log -Pattern '\[CoreMedia\]|\[CoreCommon\]|\[LibraryArt\]|\[LibraryGUI\]|error CS[0-9]+|Exception:|error:|Aborting batchmode|Exiting batchmode successfully'
$summary.Line | Select-Object -Last 24
if($Task -eq 'VerifyMedia' -and -not ($summary.Line -match "\[CoreMedia\] PASS $Configuration ")){throw "Unity $Task did not validate Core. Inspect $log"}
if(-not ($summary.Line -match 'Exiting batchmode successfully') -or -not ($summary.Line -match '\[(Library(Art|GUI)|CoreCommon|CoreMedia)\]')){throw "Unity $Task failed. Inspect $log"}
