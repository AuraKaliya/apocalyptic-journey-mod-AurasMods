param([string]$Name,[string]$Sandbox,[string]$GameManagedDir,[string]$DotNet,[string]$InstalledMods,[switch]$DesktopSession,[string]$Configuration='Release')
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
Set-Location -LiteralPath $root
switch ($Name) {
    'knowledge' {
        $python='D:/ThirdLibrary/Python/cpython-3.11.14-windows-x86_64-none/python.exe'
        if(!(Test-Path -LiteralPath $python)){$python='python'}
        & $python -B -X utf8 tools/Verification/Test-Knowledge.py $Sandbox
        if($LASTEXITCODE){throw 'Knowledge generation check failed'}
    }
    'tactical-agent' {
        & ./tools/Build/Build-TacticalAgent.ps1
        & 'D:/ThirdLibrary/Python/cpython-3.11.14-windows-x86_64-none/python.exe' -B tools/Verification/Test-TacticalAgent.py $Sandbox $Configuration
        if($LASTEXITCODE){throw 'Tactical agent check failed'}
    }
    'tables' {& ./src/tests/Terrias/Content/Check-Tables.ps1 -Sandbox $Sandbox}
    'dependencies' {& ./src/tests/Architecture/Dependencies.ps1}
    'content-ownership' {
        & ./tools/Verification/Test-ContentOwnership.ps1
        & ./src/tests/Architecture/ContentOwnership.ps1 -Sandbox $Sandbox
    }
    'runner' {& ./src/tests/Infrastructure/Runner/Checks.ps1 $Sandbox}
    'release' {
        foreach($p in 'Terrias','AuraTools'){Copy-Item -LiteralPath "dist/$p" -Destination $Sandbox -Recurse}
        & ./src/tests/Packaging/Test-PackageRepair.ps1 -FixtureRoot $Sandbox -GameManagedDir $GameManagedDir -DotNet $DotNet
        & ./src/tests/Packaging/Test-HostingPackages.ps1 -FixtureRoot $Sandbox -GameManagedDir $GameManagedDir -DotNet $DotNet
    }
    'experience' {& ./tools/Verification/Test-ExperiencePackage.ps1 -InstalledMods $InstalledMods}
    'mod-info' {& ./src/tests/Packaging/Test-ModInfo.ps1 -Sandbox $Sandbox}
    'live2d-review' {
        $python=$env:AURA_LIVE2D_PYTHON
        if(!$python){
            $bundled=Join-Path $HOME '.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
            $python=if(Test-Path -LiteralPath $bundled){$bundled}else{'python'}
        }
        & $python -B -X utf8 tools/Verification/Test-Live2DReview.py -v
        if($LASTEXITCODE){throw 'Live2D authoring checks failed. Use AURA_LIVE2D_PYTHON for Python 3.11+ with NumPy.'}
    }
    'live2d' {
        $core=Join-Path (Split-Path $GameManagedDir -Parent) 'Plugins/x86_64/Live2DCubismCore.dll'
        & 'D:/ThirdLibrary/Python/cpython-3.11.14-windows-x86_64-none/python.exe' -B tools/Verification/Test-TravelPortraits.py --core $core --root "$root/dist/Terrias/Resources/Travel"
        if($LASTEXITCODE){throw 'Travel portrait check failed'}
        & 'D:/ThirdLibrary/Python/cpython-3.11.14-windows-x86_64-none/python.exe' -B tools/Verification/Test-WunaPortrait.py --core $core
        if($LASTEXITCODE){throw 'Portrait check failed'}
        & 'D:/ThirdLibrary/Python/cpython-3.11.14-windows-x86_64-none/python.exe' -B tools/Verification/Test-WunaPortrait.py --core $core --starlake --root "$root/dist/Terrias/Resources/Characters/Loneer/Skins/Starlake/Live2D"
        if($LASTEXITCODE){throw 'Starlake portrait check failed'}
        & 'D:/ThirdLibrary/Python/cpython-3.11.14-windows-x86_64-none/python.exe' -B tools/Verification/Test-WunaPortrait.py --core $core --invitation --root "$root/dist/Terrias/Resources/Characters/Olimya/Skins/Invitation/Live2D"
        if($LASTEXITCODE){throw 'Invitation portrait check failed'}
        & 'D:/ThirdLibrary/Python/cpython-3.11.14-windows-x86_64-none/python.exe' -B tools/Verification/Test-WunaPortrait.py --core $core --moon-tide --root "$root/dist/Terrias/Resources/Characters/Columbina/Skins/MoonTide/Live2D"
        if($LASTEXITCODE){throw 'MoonTide portrait check failed'}
    }
    'components' {& ./src/tests/Core/Presentation/ComponentPackage.ps1}
    'host-reference' {
        $modes=(Get-Command ./tools/Build/Read-GameAssets.ps1).ParameterSets
        if(($modes|Where-Object IsDefault).Name -ne 'Extract' -or
            (Compare-Object @('Extract','Index','Verify') @($modes.Name))){throw 'Missing extraction or verification command'}
        $steamApps=[IO.Path]::GetFullPath((Join-Path $GameManagedDir '../../../..'))
        $manifest=Get-Content -LiteralPath (Join-Path $steamApps 'appmanifest_3709430.acf') -Raw
        if($manifest -notmatch '"buildid"\s+"([0-9]+)"'){throw 'Unknown Steam build'}
        $build=$Matches[1]
        $preview=Get-Content -LiteralPath 'src/resource/UnityProject/Assets/Preview/HostReference.cs' -Raw
        if($preview -notmatch ('const string Build\s*=\s*"'+$build+'"')){throw 'Unity preview reference needs review'}
        $hostCode=Get-Content -LiteralPath 'src/Core/Hosting/ReviewedHost.cs' -Raw
        $catalog=Join-Path $GameManagedDir '../StreamingAssets/aa/catalog.bin'
        $digest=(Get-FileHash -LiteralPath $catalog -Algorithm SHA256).Hash
        if($hostCode -notmatch ('const string SteamBuild\s*=\s*"'+$build+'"') -or
           $hostCode -notmatch ('const string CatalogSha256\s*=\s*"'+$digest+'"')){
            throw 'Reviewed game and replay catalog must match the installed player'
        }
        & ./tools/Build/Read-GameCode.ps1 -SteamApps $steamApps -VerifyOnly
        & ./tools/Build/Read-GameAssets.ps1 -SteamApps $steamApps -VerifyOnly
    }
    'unity-resources' {
        & ./tools/Build/Build-Gui.ps1 -Task VerifyMedia -Configuration $Configuration -DesktopSession:$DesktopSession
        if($DesktopSession){& ./tools/Build/Build-Gui.ps1 -Task PreviewBattle -Configuration $Configuration -DesktopSession}
    }
    'unity-studio' {
        & ./tools/Build/Build-Gui.ps1 -Task PreviewStudio -Configuration $Configuration -DesktopSession:$DesktopSession
        & ./tools/Build/Build-Gui.ps1 -Task VerifyShowcase -Configuration $Configuration -DesktopSession:$DesktopSession
    }
    'unity-components' {& ./tools/Build/Build-Gui.ps1 -Task VerifyComponents -DesktopSession:$DesktopSession}
    'unity-spirit-warehouse' {& ./tools/Build/Build-Gui.ps1 -Task PreviewSpiritWarehouse -DesktopSession:$DesktopSession}
    'unity-familiar-house' {& ./tools/Build/Build-Gui.ps1 -Task PreviewFamiliarHouse -DesktopSession:$DesktopSession}
    'unity-solar-preparation' {& ./tools/Build/Build-Gui.ps1 -Task PreviewSolarPreparation -DesktopSession:$DesktopSession}
    'unity-endless-abyss' {& ./tools/Build/Build-Gui.ps1 -Task PreviewEndlessAbyss -DesktopSession:$DesktopSession}
    'unity-spirit-bag' {& ./tools/Build/Build-Gui.ps1 -Task PreviewSpiritBag -DesktopSession:$DesktopSession}
    'unity-house' {& ./tools/Build/Build-Gui.ps1 -Task PreviewHouse -DesktopSession:$DesktopSession}
    'unity-records' {& ./tools/Build/Build-Gui.ps1 -Task PreviewRecords -Configuration $Configuration -DesktopSession:$DesktopSession}
    'unity' {& ./tools/Build/Build-Gui.ps1 -Task Verify -DesktopSession:$DesktopSession}
    default {throw "No special check $Name"}
}
Write-Output "PASS $Name"
