param([string]$Name,[string]$Sandbox,[string]$GameManagedDir,[string]$DotNet,[string]$InstalledMods,[switch]$DesktopSession,[string]$Configuration='Release')
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
Set-Location -LiteralPath $root
switch ($Name) {
    'dependencies' {& ./src/tests/Architecture/Dependencies.ps1}
    'runner' {& ./src/tests/Infrastructure/Runner/Checks.ps1 $Sandbox}
    'release' {
        foreach($p in 'Terrias','AuraTools'){Copy-Item -LiteralPath "dist/$p" -Destination $Sandbox -Recurse}
        & ./src/tests/Packaging/Test-PackageRepair.ps1 -FixtureRoot $Sandbox -GameManagedDir $GameManagedDir -DotNet $DotNet
        & ./src/tests/Packaging/Test-HostingPackages.ps1 -FixtureRoot $Sandbox -GameManagedDir $GameManagedDir -DotNet $DotNet
    }
    'experience' {& ./tools/Verification/Test-ExperiencePackage.ps1 -InstalledMods $InstalledMods}
    'live2d' {
        $core=Join-Path (Split-Path $GameManagedDir -Parent) 'Plugins/x86_64/Live2DCubismCore.dll'
        & 'D:/ThirdLibrary/Python/cpython-3.11.14-windows-x86_64-none/python.exe' -B tools/Verification/Test-WunaPortrait.py --core $core
        if($LASTEXITCODE){throw 'Portrait check failed'}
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
    'unity-spirit-bag' {& ./tools/Build/Build-Gui.ps1 -Task PreviewSpiritBag -DesktopSession:$DesktopSession}
    'unity-house' {& ./tools/Build/Build-Gui.ps1 -Task PreviewHouse -DesktopSession:$DesktopSession}
    'unity-records' {& ./tools/Build/Build-Gui.ps1 -Task PreviewRecords -Configuration $Configuration -DesktopSession:$DesktopSession}
    'unity' {& ./tools/Build/Build-Gui.ps1 -Task Verify -DesktopSession:$DesktopSession}
    default {throw "No special check $Name"}
}
Write-Output "PASS $Name"
