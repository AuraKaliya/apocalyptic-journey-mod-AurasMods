[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputRoot,
    [string]$RuntimeRoot,
    [ValidateSet('Debug','Release')][string]$Configuration = 'Debug',
    [string]$GameManagedDir,
    [string]$DotNet
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../../..')).Path
if (-not $RuntimeRoot) { $RuntimeRoot = Join-Path $repo 'dist/Terrias/Runtime' }
if (-not $GameManagedDir) { $GameManagedDir = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) "Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/Managed" }
if (-not $DotNet) {
    $bundled = 'D:/ThirdLibrary/dotnet/8.0.428/dotnet.exe'
    $DotNet = if (Test-Path -LiteralPath $bundled) { $bundled } else { (Get-Command dotnet -ErrorAction Stop).Source }
}
$runtime = (Resolve-Path -LiteralPath $RuntimeRoot).Path
$game = (Resolve-Path -LiteralPath $GameManagedDir).Path
$sdkFile = (Resolve-Path -LiteralPath (Join-Path $runtime 'Aura.Core.Api.dll')).Path
$apiVersion = [Reflection.AssemblyName]::GetAssemblyName($sdkFile).Version
$coreVersion = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $runtime 'Aura.Core.dll')).Version
$destRoot = [IO.Path]::GetFullPath($OutputRoot)
$feed = [IO.Directory]::CreateDirectory((Join-Path $repo 'build/.nuget/local-feed')).FullName
$settings = @{
    TEMP=(Join-Path $repo 'build/.tmp'); TMP=(Join-Path $repo 'build/.tmp')
    DOTNET_CLI_HOME=(Join-Path $repo 'build/.dotnet'); NUGET_PACKAGES=(Join-Path $repo 'build/.nuget/packages')
}
$original = @{}
try {
    foreach ($setting in $settings.GetEnumerator()) {
        $original[$setting.Key] = [Environment]::GetEnvironmentVariable($setting.Key, 'Process')
        [void][IO.Directory]::CreateDirectory($setting.Value)
        [Environment]::SetEnvironmentVariable($setting.Key, $setting.Value, 'Process')
    }
    $products = 'StudyLedger','StudyObserver'
    foreach ($name in $products) {
        $package = Join-Path $destRoot $name
        if (Test-Path -LiteralPath $package) { throw "Use a fresh output directory. Fixture package already exists at $package" }
        foreach ($project in "Native/$name.Entry.csproj","$name/$name.Runtime.csproj") {
            $arguments = @('build',(Join-Path $PSScriptRoot $project),'--configuration',$Configuration,'--source',$feed,'--nologo',
                '--disable-build-servers',"-p:GameManagedDir=$game","-p:FixtureSdkFile=$sdkFile",'-p:NuGetAudit=false')
            & $DotNet @arguments
            if ($LASTEXITCODE -ne 0) { throw "Failed building $project" }
        }
    }
    $encoding = [Text.UTF8Encoding]::new($false)
    foreach ($name in $products) {
        $package = [IO.Directory]::CreateDirectory((Join-Path $destRoot $name)).FullName
        [void][IO.Directory]::CreateDirectory((Join-Path $package 'Scripts'))
        [void][IO.Directory]::CreateDirectory((Join-Path $package 'Runtime'))
        $hashes = [Collections.Generic.List[object]]::new()
        $assemblies = [ordered]@{ entry="$name.Entry"; api='Aura.Core.Api'; foundation='Aura.Foundation'; core='Aura.Core'; product="$name.Runtime" }
        if ($coreVersion -ge [version]'0.1.5') {
            $assemblies.dependency='0Harmony'
            $licenses=[IO.Directory]::CreateDirectory((Join-Path $package 'Licenses')).FullName
            $license=Join-Path $licenses 'Harmony.txt'
            Copy-Item -LiteralPath (Join-Path $repo 'src/Foundation/ThirdParty/Harmony/LICENSE.txt') -Destination $license
            $hashes.Add([ordered]@{path='Licenses/Harmony.txt';role='resource';size=(Get-Item -LiteralPath $license).Length;sha256=(Get-FileHash -LiteralPath $license).Hash.ToLowerInvariant()})
        }
        foreach ($role in $assemblies.Keys) {
            $asm = $assemblies[$role]
            $inputFile = if ($role -in 'entry','product') {
                Join-Path $repo "build/bin/$asm/$Configuration/netstandard2.1/$asm.dll"
            } else { Join-Path $runtime "$asm.dll" }
            $relative = if ($role -eq 'entry') { 'Scripts/Entry.dll' } else { "Runtime/$asm.dll" }
            $target = Join-Path $package $relative
            [IO.File]::Copy($inputFile, $target, $false)
            $hashes.Add([ordered]@{ path=$relative; role=$role; size=(Get-Item -LiteralPath $target).Length
                sha256=(Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant() })
        }
        $native = [ordered]@{ ModName=$name; ModAuthor='SDKStudy'; ModDescription='阶段 02 SDK 第三方验收提供者'
            Enabled=$true; Dependencies=@(); MustSame=$true; ModVersion='1.0.0' }
        $dependencies = if ($name -eq 'StudyObserver') { ,@('StudyLedger/Runtime') } else { ,@() }
        $declaration = [ordered]@{ id='Runtime'; assembly="Runtime/$name.Runtime.dll"; entryType="Stage02Reference.$($name)Module"
            dependsOn=$dependencies; requiredCapabilities=@('Hosting.Scopes','Registration.BusinessHooks','State.Tables','Operations.Transactions'); optionalCapabilities=@() }
        $manifest = [ordered]@{ schemaVersion=1; productId=$name; productVersion=$native.ModVersion
            coreVersion=$coreVersion.ToString(3); apiVersion=$apiVersion.ToString(3)
            requiredApi=@{minInclusive=$apiVersion.ToString(3); maxExclusive="$($apiVersion.Major).$($apiVersion.Minor + 1).0"}
            modules=@($declaration); files=$hashes.ToArray() }
        [IO.File]::WriteAllText((Join-Path $package 'ModConfig.json'), ($native | ConvertTo-Json -Depth 10), $encoding)
        [IO.File]::WriteAllText((Join-Path $package 'CorePackage.json'), ($manifest | ConvertTo-Json -Depth 10), $encoding)
        & (Join-Path $repo 'tools/Verification/Test-ModPackage.ps1') -PackageRoot $package -ExpectedProduct $name -GameManagedDir $game -DotNet $DotNet
    }
} finally {
    foreach ($key in $original.Keys) { [Environment]::SetEnvironmentVariable($key, $original[$key], 'Process') }
}
