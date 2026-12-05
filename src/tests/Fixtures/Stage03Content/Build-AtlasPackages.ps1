[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputRoot,[string]$RuntimeRoot,[ValidateSet('Debug','Release')][string]$Configuration='Release',
    [string]$GameManagedDir,[string]$DotNet='D:/ThirdLibrary/dotnet/8.0.428/dotnet.exe')
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../../..')).Path
if (!$RuntimeRoot) { $RuntimeRoot=Join-Path $repo 'dist/Terrias/Runtime' }
if (!$GameManagedDir) { $GameManagedDir=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) "Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/Managed" }
$shared=(Resolve-Path -LiteralPath $RuntimeRoot).Path
$sdk=Join-Path $shared 'Aura.Core.Api.dll'
$api=[Reflection.AssemblyName]::GetAssemblyName($sdk).Version.ToString(3)
$core=[Reflection.AssemblyName]::GetAssemblyName((Join-Path $shared 'Aura.Core.dll')).Version.ToString(3)
$destination=[IO.Path]::GetFullPath($OutputRoot)
$utf8=[Text.UTF8Encoding]::new($false)
$environment=@{ TEMP=(Join-Path $repo 'build/.tmp'); TMP=(Join-Path $repo 'build/.tmp'); DOTNET_CLI_HOME=(Join-Path $repo 'build/.dotnet'); NUGET_PACKAGES=(Join-Path $repo 'build/.nuget/packages') }
$prior=@{}
try {
    foreach ($setting in $environment.GetEnumerator()) {
        $prior[$setting.Key]=[Environment]::GetEnvironmentVariable($setting.Key,'Process')
        [void][IO.Directory]::CreateDirectory($setting.Value)
        [Environment]::SetEnvironmentVariable($setting.Key,$setting.Value,'Process')
    }
    foreach ($name in 'AtlasA','AtlasB') {
        $package=Join-Path $destination $name
        if (Test-Path -LiteralPath $package) { throw "Fixture package already exists: $package" }
        foreach ($project in "Native/$name.Entry.csproj","Runtime/$name.Runtime.csproj") {
            & $DotNet build (Join-Path $PSScriptRoot $project) --configuration $Configuration --nologo --disable-build-servers --source (Join-Path $repo 'build/.nuget/local-feed') "-p:FixtureSdkFile=$sdk" "-p:GameManagedDir=$GameManagedDir" '-p:NuGetAudit=false'
            if ($LASTEXITCODE) { throw "Build failed: $project" }
        }
        $sources=[ordered]@{}
        $sources['Scripts/Entry.dll']=@((Join-Path $repo "build/bin/$name.Entry/$Configuration/netstandard2.1/$name.Entry.dll"),'entry')
        $sources["Runtime/$name.Runtime.dll"]=@((Join-Path $repo "build/bin/$name.Runtime/$Configuration/netstandard2.1/$name.Runtime.dll"),'product')
        foreach ($part in @(@('Aura.Foundation','foundation'),@('Aura.Core.Api','api'),@('Aura.Core','core'))) {
            $sources["Runtime/$($part[0]).dll"]=@((Join-Path $shared "$($part[0]).dll"),$part[1])
        }
        if ([version]$core -ge [version]'0.1.5') {
            $sources['Runtime/0Harmony.dll']=@((Join-Path $shared '0Harmony.dll'),'dependency')
            $sources['Licenses/Harmony.txt']=@((Join-Path $repo 'src/Foundation/ThirdParty/Harmony/LICENSE.txt'),'resource')
        }
        $sources['Data/Card/Atlas.csv']=@((Join-Path $PSScriptRoot 'Assets/Data/Atlas.csv'),'resource')
        $sources['Text/Card/Atlas.csv']=@((Join-Path $PSScriptRoot 'Assets/Text/Atlas.csv'),'resource')
        $sources['Resources/Atlas/Skin.png']=@((Join-Path $PSScriptRoot "Assets/$name/Skin.png"),'resource')
        $sources['Resources/Atlas/Tone.wav']=@((Join-Path $PSScriptRoot "Assets/$name/Tone.wav"),'resource')
        $files=foreach ($relative in $sources.Keys) {
            $target=Join-Path $package $relative
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
            [IO.File]::Copy($sources[$relative][0],$target,$false)
            [ordered]@{path=$relative;role=$sources[$relative][1];size=(Get-Item -LiteralPath $target).Length;sha256=(Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant()}
        }
        $mod=[ordered]@{ModName=$name;ModAuthor='SDKStudy';ModVersion='1.0.0';Enabled=$true;MustSame=$true;Dependencies=@();ModDescription='阶段 03 内容与资源 SDK 参考包'}
        $module=[ordered]@{id='Runtime';assembly="Runtime/$name.Runtime.dll";entryType='Stage03Reference.AtlasModule';dependsOn=@();requiredCapabilities=@('Content.Catalog','Content.Resources');optionalCapabilities=@()}
        $release=[ordered]@{schemaVersion=1;productId=$name;productVersion='1.0.0';coreVersion=$core;apiVersion=$api;requiredApi=@{minInclusive=$api;maxExclusive='0.2.0'};modules=@($module);files=@($files)}
        [IO.File]::WriteAllText((Join-Path $package 'ModConfig.json'),($mod|ConvertTo-Json -Depth 12),$utf8)
        [IO.File]::WriteAllText((Join-Path $package 'CorePackage.json'),($release|ConvertTo-Json -Depth 12),$utf8)
        & (Join-Path $repo 'tools/Verification/Test-ModPackage.ps1') -PackageRoot $package -ExpectedProduct $name -GameManagedDir $GameManagedDir -DotNet $DotNet
    }
} finally {
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,$prior[$key],'Process') }
}
