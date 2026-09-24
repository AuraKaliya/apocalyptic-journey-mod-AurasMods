param(
    [string]$UnityPath = 'D:\UnityFile\6000.0.46f1\Editor\Unity.exe',
    [string]$OutputDirectory = ''
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path -LiteralPath $UnityPath)) { throw "Unity Editor missing: $UnityPath" }
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) { $OutputDirectory = Join-Path $repoRoot 'output/unity/aura-skin-tests' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$project = Join-Path $OutputDirectory 'project'
$sources = @(
    'AuraSkinShared/Models/SkinManifest.cs', 'AuraSkinShared/Models/SkinCharacterGroup.cs',
    'AuraSkinShared/Models/SkinPackageManifest.cs', 'AuraSkinShared/Infrastructure/SkinPaths.cs',
    'AuraSkinShared/Services/SkinRegistry.cs', 'AuraSkinShared/Services/SkinCharacterRegistry.cs',
    'AuraSkinShared/Services/SkinSelectionStore.cs', 'AuraSkinShared/Services/SkinScopedSelectionStore.cs',
    'AuraSkinShared/Services/SkinAppearanceResources.cs', 'AuraSkinShared/Mechanics/SkinRuntime.cs',
    'AuraSkinShared/Hooks/SkinPanelController.cs',
    'AuraUiShared/AuraUiComponents.cs', 'AuraUiShared/AuraUiNativeBridge.cs',
    'AuraUiShared/AuraUiTheme.cs', 'AuraUiShared/AuraUiStyleRegistry.cs',
    'AuraToolsExp-Dev/Features/Settings/ToolboxTextButtonV2.cs',
    'tools/SkinUnityTests/UiRepairFixtures.cs', 'tools/SkinUnityTests/SkinUiLayoutTests.cs',
    'AuraSkinShared/Hooks/SkinImageBinding.cs', 'AuraSkinNative-Dev/SkinNativeBackend.cs',
    'AuraSharedCore/AuraSharedIdentity.cs', 'AuraSharedCore/AuraSharedResourceCache.cs',
    'AuraSkinShared.Tests/TestStubs.cs', 'AuraSkinShared.Tests/RuntimeStubs.cs',
    'tools/SkinUnityTests/NativePresentationFixtures.cs', 'tools/SkinUnityTests/SkinPresentationTests.cs'
)
$tests = Join-Path $project 'Assets/Tests'
foreach ($directory in @($tests, (Join-Path $project 'Packages'), (Join-Path $project 'ProjectSettings'))) {
    [IO.Directory]::CreateDirectory($directory) | Out-Null
}
$hashes = [ordered]@{}
foreach ($relative in $sources) {
    $source = Join-Path $repoRoot $relative
    $hashes[$relative] = (Get-FileHash -LiteralPath $source).Hash
    $content = [IO.File]::ReadAllText($source)
    if ($content -match '(?m)^namespace ([\w.]+);') {
        $content = [regex]::Replace($content, '(?m)^namespace ([\w.]+);', 'namespace $1 {') + "`n}"
    }
    $content = "#nullable enable`nusing System;`nusing System.IO;`nusing System.Linq;`nusing System.Collections.Generic;`n" + $content
    [IO.File]::WriteAllText((Join-Path $tests (Split-Path -Leaf $relative)), $content)
}
$harmony = Join-Path $repoRoot 'AuraSkinNative-Dev/bin/Release/net472/0Harmony.dll'
if (-not (Test-Path -LiteralPath $harmony)) { throw 'Build Aura.Skin.Native before running Unity skin tests.' }
Copy-Item -LiteralPath $harmony -Destination (Join-Path $tests '0Harmony.dll') -Force
[IO.File]::WriteAllText((Join-Path $project 'Packages/manifest.json'), '{"dependencies":{"com.unity.test-framework":"1.5.1","com.unity.nuget.newtonsoft-json":"3.2.1","com.unity.ugui":"2.0.0","com.unity.modules.imageconversion":"1.0.0","com.unity.modules.audio":"1.0.0"}}')
[IO.File]::WriteAllText((Join-Path $project 'ProjectSettings/ProjectVersion.txt'), "m_EditorVersion: 6000.0.46f1`n")
[IO.File]::WriteAllText((Join-Path $tests 'SkinTests.asmdef'), '{"name":"AuraSkin.UnityTests","references":["Unity.ugui","Unity.TextMeshPro"],"overrideReferences":true,"precompiledReferences":["0Harmony.dll","Newtonsoft.Json.dll","nunit.framework.dll"],"optionalUnityReferences":["TestAssemblies"]}')
$essentialPackage = Join-Path (Split-Path -Parent $UnityPath) 'Data/Resources/PackageManager/BuiltInPackages/com.unity.ugui/Package Resources/TMP Essential Resources.unitypackage'
if (-not (Test-Path -LiteralPath (Join-Path $project 'Assets/TextMesh Pro/Resources/TMP Settings.asset'))) {
    $extract = Join-Path $OutputDirectory 'tmp-essentials'
    [IO.Directory]::CreateDirectory($extract) | Out-Null
    & tar -xzf $essentialPackage -C $extract
    if ($LASTEXITCODE -ne 0) { throw 'TMP fixture resource extraction failed.' }
    foreach ($pathFile in Get-ChildItem -LiteralPath $extract -Filter pathname -Recurse -File) {
        $relative = [IO.File]::ReadAllText($pathFile.FullName).Trim()
        $target = [IO.Path]::GetFullPath((Join-Path $project $relative))
        $assetRoot = [IO.Path]::GetFullPath((Join-Path $project 'Assets')).TrimEnd('\') + '\'
        if (-not $target.StartsWith($assetRoot,[StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid TMP asset destination.' }
        $asset = Join-Path $pathFile.DirectoryName 'asset'
        if (Test-Path -LiteralPath $asset -PathType Leaf) {
            [IO.Directory]::CreateDirectory((Split-Path -Parent $target)) | Out-Null
            Copy-Item -LiteralPath $asset -Destination $target -Force
        } else { [IO.Directory]::CreateDirectory($target) | Out-Null }
        $meta = Join-Path $pathFile.DirectoryName 'asset.meta'
        if (Test-Path -LiteralPath $meta) { Copy-Item -LiteralPath $meta -Destination ($target+'.meta') -Force }
    }
}
$resources = Join-Path $project 'Assets/Resources'
[IO.Directory]::CreateDirectory($resources) | Out-Null
Copy-Item -LiteralPath (Join-Path $env:WINDIR 'Fonts/simhei.ttf') -Destination (Join-Path $resources 'SkinUiTestFont.ttf') -Force
$results = Join-Path $OutputDirectory 'results.xml'
$log = Join-Path $OutputDirectory 'unity.log'
$arguments = @('-batchmode','-force-d3d11','-projectPath',('"'+$project+'"'),'-runTests','-testPlatform','PlayMode','-testResults',('"'+$results+'"'),'-logFile',('"'+$log+'"'))
$process = Start-Process -FilePath $UnityPath -ArgumentList $arguments -PassThru -WindowStyle Hidden
Write-Output "Unity skin acceptance process=$($process.Id), log=$log"
while (-not $process.HasExited) { Start-Sleep -Milliseconds 500; $process.Refresh() }
if ($process.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $results)) { throw "Unity skin tests failed (exit=$($process.ExitCode)); see $log" }
[xml]$report = Get-Content -LiteralPath $results -Raw
if ($report.'test-run'.result -ne 'Passed' -or [int]$report.'test-run'.passed -lt 11) { throw "Skin Unity acceptance failed; see $results" }
foreach ($relative in $sources) {
    if ((Get-FileHash -LiteralPath (Join-Path $repoRoot $relative)).Hash -ne $hashes[$relative]) { throw "Source changed during Unity acceptance: $relative" }
}
[ordered]@{ sourceHashes=$hashes; passed=[int]$report.'test-run'.passed; results=$results; log=$log; host='matched native boundary fixtures with real Unity and Harmony' } |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'receipt.json') -Encoding utf8
Write-Output "Skin Unity acceptance passed: $($report.'test-run'.passed) tests."
