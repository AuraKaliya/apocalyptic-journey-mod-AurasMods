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
    'unity-resources' {& ./tools/Build/Build-Gui.ps1 -Task VerifyMedia -Configuration $Configuration -DesktopSession:$DesktopSession}
    'unity-studio' {
        & ./tools/Build/Build-Gui.ps1 -Task PreviewStudio -Configuration $Configuration -DesktopSession:$DesktopSession
        & ./tools/Build/Build-Gui.ps1 -Task VerifyShowcase -Configuration $Configuration -DesktopSession:$DesktopSession
    }
    'unity-components' {& ./tools/Build/Build-Gui.ps1 -Task VerifyComponents -DesktopSession:$DesktopSession}
    'unity' {& ./tools/Build/Build-Gui.ps1 -Task Verify -DesktopSession:$DesktopSession}
    default {throw "No special check $Name"}
}
Write-Output "PASS $Name"
