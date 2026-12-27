[CmdletBinding()]
param(
    [string]$Unity='D:/Unity/6000.0.46f1/Editor/Unity.exe',
    [ValidateSet('Import','Build','Operations','Verify','Preview','PreviewSpiritBag','PreviewSpiritWarehouse','PreviewFamiliarHouse','PreviewSolarPreparation','PreviewEndlessAbyss','BuildEndlessAbyss','BuildSolarPreparation','BuildHouseArt','PreviewHouse','PreviewRecords','BuildRecords','BuildSpiritBag','BuildSpiritWarehouse','BuildFamiliarHouse','SettingsPreview','Components','PreviewComponents','PreviewStudio','PreviewVisuals','VerifyShowcase','OpenSettings','OpenGallery','VerifyComponents','VerifyMedia','PreviewBattle','BuildFieldShader')][string]$Task='Build',
    [ValidateSet('Release','Debug')][string]$Configuration='Release',
    [switch]$HouseMotion,
    [switch]$WorldMotion,
    [switch]$FieldMotion,
    [switch]$DesktopSession
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$project=(Resolve-Path -LiteralPath "$root/src/resource/UnityProject").Path
# A running editor owns its Library. Batch checks may use a sibling copy of the editable
# project with the same relative paths to source, generated bindings and preview exports.
if($env:AURA_GUI_REVIEW -and $Task -in 'Components','PreviewComponents','VerifyComponents','VerifyMedia','PreviewBattle','PreviewStudio','PreviewVisuals','VerifyShowcase','SettingsPreview','PreviewSpiritBag','PreviewSpiritWarehouse','PreviewFamiliarHouse','PreviewSolarPreparation','PreviewEndlessAbyss','BuildEndlessAbyss','BuildSolarPreparation','BuildHouseArt','PreviewHouse','PreviewRecords','BuildRecords','BuildSpiritBag','BuildSpiritWarehouse','BuildFamiliarHouse','Verify'){
    if($env:AURA_GUI_REVIEW -cnotmatch '^[0-9a-f]{12}$'){throw 'Expected a GUI review snapshot ID'}
    $review=Get-Item -LiteralPath "$root/src/resource/.GuiReview-$env:AURA_GUI_REVIEW" -Force
    if(!$review.PSIsContainer -or ($review.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Expected an isolated Unity project directory'}
    $project=$review.FullName
}
$editor=(Get-Item -LiteralPath $Unity)
$version=((Get-Content "$project/ProjectSettings/ProjectVersion.txt" -First 1) -split ': ')[1]
if(-not $editor.VersionInfo.ProductVersion.StartsWith($version)){throw "Expected Unity $version"}
$work=[IO.Directory]::CreateDirectory("$root/build/gui").FullName
$log=Join-Path $work ("Unity-$Task-" + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '.log')
$method=switch($Task){
    Import {'LibraryArtwork.Import'}
    Preview {'LibrarySearchBuilder.ExportLayout'}
    PreviewSpiritBag {'LibrarySearchBuilder.ExportSpiritBag'}
    PreviewRecords {'LibrarySearchBuilder.ExportBattleRecords'}
    SettingsPreview {'LibrarySearchBuilder.PreviewGameSettings'}
    VerifyShowcase {'CoreCommonBuilder.CheckShowcasePlay'}
    OpenSettings {'CoreCommonBuilder.OpenSettingsShowcase'}
    OpenGallery {'CoreCommonBuilder.OpenComponentShowcase'}
    Components {'CoreCommonBuilder.Build'}
    VerifyMedia {'MediaResourceChecks.Verify'}
    PreviewBattle {'MediaResourceChecks.Verify'}
    BuildFieldShader {'BattlefieldShaderBuilder.Build'}
    VerifyComponents {'CoreCommonBuilder.Verify'}
    PreviewStudio {'CoreCommonBuilder.PreviewStudio'}
    PreviewVisuals {'CoreCommonBuilder.PreviewVisuals'}
    PreviewComponents {'CoreCommonBuilder.Preview'}
    default {"LibrarySearchBuilder.$Task"}
}
$interactive=$Task -in 'OpenSettings','OpenGallery'
if($Task -eq 'PreviewRecords'){
    & pwsh -NoProfile -File "$root/tools/Test/Test.ps1" -Case records -Configuration $Configuration
    if($LASTEXITCODE){throw 'Could not export the live records window.'}
}
if($Task -eq 'PreviewSpiritBag'){
    & pwsh -NoProfile -File "$root/tools/Test/Test.ps1" -Case spirit-bag -Configuration $Configuration
    if($LASTEXITCODE){throw 'Could not export the live spirit bag from the adventure test.'}
}
if($Task -eq 'PreviewSpiritWarehouse'){
    & pwsh -NoProfile -File "$root/tools/Test/Test.ps1" -Case spirit-warehouse -Configuration $Configuration
    if($LASTEXITCODE){throw 'Could not export the live warehouse views.'}
}
if($Task -eq 'PreviewEndlessAbyss'){
    & pwsh -NoProfile -File "$root/tools/Test/Test.ps1" -Case endless-abyss -Configuration $Configuration
    if($LASTEXITCODE){throw 'Could not export endless abyss views.'}
}
if($Task -eq 'PreviewSolarPreparation'){
    & pwsh -NoProfile -File "$root/tools/Test/Test.ps1" -Case solar-preparation -Configuration $Configuration
    if($LASTEXITCODE){throw 'Could not export solar preparation views.'}
}
if($Task -eq 'PreviewFamiliarHouse'){
    & pwsh -NoProfile -File "$root/tools/Test/Test.ps1" -Case familiar-house -Configuration $Configuration
    if($LASTEXITCODE){throw 'Could not export familiar house views.'}
}
if($interactive){
    $required=@('SettingsFields.json','Settings-records.json','Settings-logs.json','Settings-engine.json','Settings-commands.json',
        'Settings-storage.json','Settings-trace.json','Settings-session.json','Settings-form-data.json','Settings-logs-disabled.json',
        'RoleOverview.json','RoleSelection.json','RoleInitial.json','RoleOptions.json','RoleHeroAlpha.json','RoleHeroGamma.json','RoleGeneral.json','RoleApplied.json',
        'SourceDirectory.json','MaterialOverview.json','MaterialPreview.json','MaterialSecond.json','MaterialSounds.json','MaterialSoundChoice.json','CardStudio.png','CardStudioWelcome.png')
    if($required | Where-Object {-not (Test-Path -LiteralPath (Join-Path $work $_))}){
        $testArgs=@('-NoProfile','-File',"$root/tools/Test/Test.ps1",'-Configuration',$Configuration,'-Case','unity-studio','-Timeout','480')
        if($DesktopSession){$testArgs+='-DesktopSession'}
        & pwsh @testArgs
        if($LASTEXITCODE){throw 'Could not prepare Unity preview data. See build/TestReports.'}
    }
}
$graphics=if($Task -in 'Preview','PreviewSpiritBag','PreviewSpiritWarehouse','PreviewFamiliarHouse','PreviewSolarPreparation','PreviewEndlessAbyss','PreviewHouse','SettingsPreview','PreviewComponents','PreviewStudio','PreviewVisuals','PreviewBattle','BuildFieldShader'){'-force-d3d11'}else{'-nographics'}
$playCheck=$Task -in 'VerifyShowcase','PreviewSpiritBag','PreviewSpiritWarehouse','PreviewFamiliarHouse','PreviewRecords','PreviewSolarPreparation','PreviewEndlessAbyss'
$mode=if($interactive){''}elseif($playCheck){'-batchmode -force-d3d11 '}else{'-batchmode '+$graphics+' -quit '}
$cmdline=$mode+'-buildTarget Win64 -projectPath "'+$project+'" -executeMethod Aura.Gui.Editor.'+$method+' -logFile "'+$log+'"'
if($Task -eq 'PreviewBattle'){$cmdline+=' -auraBattlePreview'}
if(($Task -eq 'PreviewBattle' -and $FieldMotion) -or ($Task -eq 'PreviewVisuals' -and $WorldMotion)){
        $ffmpeg=Get-Command ffmpeg.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
        if(!$ffmpeg){$ffmpeg=Get-ChildItem D:/ThirdLibrary/ffmpeg -Filter ffmpeg.exe -Recurse -File|Sort-Object FullName -Descending|Select-Object -First 1 -ExpandProperty FullName}
        if(!$ffmpeg){throw 'FFmpeg is required to export motion.'}
        $flag=if($Task -eq 'PreviewBattle'){' -auraFieldEncoder '}else{' -auraWorldEncoder '}
        $cmdline+=$flag+'"'+$ffmpeg+'"'
}
if($Task -eq 'PreviewHouse' -and $HouseMotion){$cmdline+=' -auraHouseMotion'}
if($Task -eq 'PreviewSpiritWarehouse' -and $env:AURA_WISH_FRAMES -eq '1'){$cmdline+=' -auraWishMotion'}
if($Task -in 'VerifyMedia','PreviewBattle','PreviewStudio','PreviewVisuals','VerifyShowcase'){$cmdline+=' -auraConfiguration '+$Configuration}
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
    if($interactive){
        $desktop.Document.Application.ShellExecute($editor.FullName,$cmdline,$root,'open',1)
        return
    }
    $desktop.Document.Application.ShellExecute($editor.FullName,$cmdline,$root,'open',0)
    $until=(Get-Date).AddMinutes(6)
    do {
        Start-Sleep -Milliseconds 800
        if((Get-Date) -gt $until){throw "Unity did not terminate within six minutes. Inspect $log"}
        # A rejected editor can append a native stack after the fatal message, pushing it out of the tail.
        if((Test-Path -LiteralPath $log) -and (Select-String -LiteralPath $log -SimpleMatch 'HandleProjectAlreadyOpenInAnotherInstance' -Quiet)){
            throw "Unity project is busy. Inspect $log"
        }
        $tail=if(Test-Path -LiteralPath $log){(Get-Content -LiteralPath $log -Tail 10) -join [Environment]::NewLine}
    } until(($playCheck -and $tail -match 'Cleanup mono|MemoryLeaks') -or $tail -match 'terminate with return code|Exiting batchmode|Aborting batchmode|Scripts have compiler errors|Fatal Error')
} else {
    $savedTemp=$env:TEMP; $savedTmp=$env:TMP
    try {
        $env:TEMP=[IO.Directory]::CreateDirectory("$root/build/.tmp").FullName; $env:TMP=$env:TEMP
        if($interactive){
            Start-Process -FilePath $editor.FullName -ArgumentList $cmdline -WorkingDirectory $root -WindowStyle Normal
            return
        }
        $process=Start-Process -FilePath $editor.FullName -ArgumentList $cmdline -WorkingDirectory $root -WindowStyle Hidden -PassThru -Wait
        if($process.ExitCode){throw "Unity returned $($process.ExitCode). Inspect $log"}
    } finally { $env:TEMP=$savedTemp; $env:TMP=$savedTmp }
}
$summary=Select-String -LiteralPath $log -Pattern '\[BattlePresentation\]|\[CoreMedia\]|\[CoreCommon\]|\[LibraryArt\]|\[LibraryGUI\]|error CS[0-9]+|Exception:|Essential Resources are missing|error:|Aborting batchmode|Exiting batchmode successfully'
$summary.Line | Select-Object -Last 24
if(Select-String -LiteralPath $log -Pattern 'Trying to (add|remove) .*rebuild|^\w+(?:\.\w+)*Exception:|error CS[0-9]+' -Quiet){
    throw "Unity reported a script or layout error. Inspect $log"
}
if($Task -in 'VerifyMedia','PreviewBattle' -and (Select-String -LiteralPath $log -Pattern 'Instantiating a non-readable|Graphics.CopyTexture called with|Graphics.CopyTexture failed' -Quiet)){
    throw "Unity reported a texture copy error. Inspect $log"
}
if($Task -eq 'VerifyShowcase'){
    if(-not ($summary.Line -match '\[CoreCommon\] Play Mode passed') -or ($summary.Line -match 'Exception:|Essential Resources are missing|error CS|Aborting batchmode')){throw "Unity Play Mode failed. Inspect $log"}
    return
}
if($Task -in 'SettingsPreview','PreviewStudio','PreviewVisuals' -and -not ($summary.Line -match 'Editable showcase scene checks passed')){throw "Missing Unity showcase renders. Inspect $log"}
if($Task -eq 'PreviewHouse' -and !$HouseMotion -and -not ($summary.Line -match '\[LibraryGUI\] House PASS')){throw "Missing house checks. Inspect $log"}
if($Task -eq 'PreviewSpiritWarehouse'){
    if(-not ($summary.Line -match '\[LibraryGUI\] SpiritWarehouse PASS') -or $summary.Line -match 'Exception:|error CS|Aborting batchmode'){throw "Spirit warehouse checks failed. Inspect $log"}
    return
}
if($Task -eq 'PreviewEndlessAbyss'){
    if(-not ($summary.Line -match '\[LibraryGUI\] EndlessAbyss PASS') -or $summary.Line -match 'Exception:|Essential Resources are missing|error CS|Aborting batchmode'){throw "Endless abyss checks failed. Inspect $log"}
    return
}
if($Task -eq 'BuildEndlessAbyss' -and -not ($summary.Line -match '\[LibraryGUI\] Built endlessabyss\.bundle')){throw "Missing endless abyss bundle. Inspect $log"}
if($Task -eq 'BuildSolarPreparation' -and -not ($summary.Line -match '\[LibraryGUI\] Built solarpreparation\.bundle')){throw "Missing solar preparation bundle. Inspect $log"}
if($Task -eq 'PreviewSolarPreparation'){
    if(-not ($summary.Line -match '\[LibraryGUI\] SolarPreparation PASS') -or $summary.Line -match 'Exception:|Essential Resources are missing|error CS|Aborting batchmode'){throw "Solar preparation checks failed. Inspect $log"}
    return
}
if($Task -eq 'PreviewFamiliarHouse'){
    if(-not ($summary.Line -match '\[LibraryGUI\] FamiliarHouse PASS') -or $summary.Line -match 'Exception:|error CS|Aborting batchmode'){throw "Familiar house checks failed. Inspect $log"}
    return
}
if($Task -eq 'BuildSpiritWarehouse' -and -not ($summary.Line -match '\[LibraryGUI\] Built spiritwarehouse\.bundle')){throw "Missing warehouse bundle. Inspect $log"}
if($Task -eq 'BuildFamiliarHouse' -and -not ($summary.Line -match '\[LibraryGUI\] Built familiarhouse\.bundle')){throw "Missing familiar house bundle. Inspect $log"}
if($Task -eq 'BuildRecords' -and -not ($summary.Line -match '\[LibraryGUI\] Built battlerecords\.bundle')){throw "Missing records bundle. Inspect $log"}
if($Task -eq 'PreviewRecords'){
    if(-not ($summary.Line -match '\[LibraryGUI\] BattleRecords PASS') -or $summary.Line -match 'Exception:|error CS|Aborting batchmode'){throw "Battle record preview failed. Inspect $log"}
    return
}
if($Task -eq 'PreviewSpiritBag'){
    if(-not ($summary.Line -match '\[LibraryGUI\] SpiritBag PASS') -or $summary.Line -match 'Exception:|error CS|Aborting batchmode'){throw "Spirit bag checks failed. Inspect $log"}
    return
}
if($Task -in 'VerifyMedia','PreviewBattle' -and -not ($summary.Line -match "\[CoreMedia\] PASS $Configuration ")){throw "Unity $Task did not validate Core. Inspect $log"}
if(-not ($summary.Line -match 'Exiting batchmode successfully') -or -not ($summary.Line -match '\[(Library(Art|GUI)|CoreCommon|CoreMedia)\]')){throw "Unity $Task failed. Inspect $log"}
if($Task -eq 'PreviewBattle' -and $FieldMotion){
    $films=Join-Path $root 'build/gui/Battlefields/StageD'
    foreach($scene in 'Canopy','Garden','Moon'){
        if(-not ($summary.Line -match "\[BattlePresentation\] PASS $scene .* frames=\d+") -or
            !(Test-Path -LiteralPath (Join-Path $films "$scene.mp4"))){throw "Missing $scene motion. Inspect $log"}
    }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'BattlefieldReview.html') -Destination (Join-Path $films 'index.html') -Force
}
if($Task -eq 'PreviewVisuals' -and $WorldMotion){
    $folder=Join-Path $root 'build/gui'
    foreach($clip in 'Gate','Walk','Stride','Mirror','Echo','Sunfall','Quartet','Spring','Counter'){
        $prefix=Join-Path $folder "Terrius-$clip"
        & $ffmpeg -nostdin -loglevel error -y -i "$prefix.mp4" -i "$prefix.wav" -map 0:v -map 1:a -c:v copy -c:a aac -b:a 160k -ar 48000 -movflags +faststart "$prefix-Preview.mp4"
        if($LASTEXITCODE){throw "Failed to mix $clip"}
    }
}
