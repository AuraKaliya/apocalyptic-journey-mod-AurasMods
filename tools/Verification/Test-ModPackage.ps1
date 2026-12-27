[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PackageRoot,
    [string]$ExpectedProduct,
    [string]$GameManagedDir,
    [string]$DotNet,
    [string]$TacticalAgentHash,
    [switch]$AllowContentDrift,
    [switch]$Quiet
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/ContentOwnership/Paths.ps1"
$package = Get-Item -LiteralPath $PackageRoot
if (-not $package.PSIsContainer -or ($package.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Expected a package directory: $PackageRoot" }
$base = $package.FullName.TrimEnd('\','/') + [IO.Path]::DirectorySeparatorChar
$all = @(Get-ChildItem -LiteralPath $package.FullName -Recurse -Force)
if (@($all | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw "Unexpected link in $PackageRoot" }
$manifest = Get-Content -LiteralPath (Join-Path $base 'CorePackage.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$native = Get-Content -LiteralPath (Join-Path $base 'ModConfig.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if (-not $ExpectedProduct) { $ExpectedProduct = $package.Name }
if ($manifest.schemaVersion -ne 1 -or $manifest.productId -cne $ExpectedProduct -or $native.ModName -cne $ExpectedProduct -or $native.ModVersion -cne $manifest.productVersion) { throw "Package identity or schema mismatch: $PackageRoot" }
$required = [ordered]@{ entry='Scripts/Entry.dll'; api='Runtime/Aura.Core.Api.dll'; foundation='Runtime/Aura.Foundation.dll'; core='Runtime/Aura.Core.dll'; product="Runtime/$ExpectedProduct.Runtime.dll" }
$required.dependency = 'Runtime/0Harmony.dll'
$paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
[void]$paths.Add('CorePackage.json')
[void]$paths.Add('ModConfig.json')
$binaryPaths = @{}
$encoderFiles = @{}
if ($ExpectedProduct -ceq 'AuraTools') {
    $encoderFiles['Resources/TacticalAgent/Aura.TacticalAgent.exe'] = $TacticalAgentHash
    $encoder = Join-Path $PSScriptRoot '../../src/resource/AuraTools/Resources/Encoder/win-x64/manifest.json'
    foreach ($file in (Get-Content -LiteralPath $encoder -Raw | ConvertFrom-Json).files) {
        $encoderFiles['Resources/Encoder/win-x64/'+$file.path] = $file.sha256
    }
}
$resourceHashes = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($entry in $manifest.files) {
    $relative = [string]$entry.path
    if (-not $relative -or $relative -match '[:\\]|(^|/)(\.{0,2})(/|$)' -or [IO.Path]::IsPathRooted($relative) -or -not $paths.Add($relative)) { throw "Invalid or duplicate package path $relative" }
    if (!(Test-DistributionPath $relative)) { throw "Non-distribution path: $relative" }
    $path = [IO.Path]::GetFullPath([IO.Path]::Combine($base, $relative))
    if (-not $path.StartsWith($base,[StringComparison]::OrdinalIgnoreCase)) { throw "Path escapes package: $relative" }
    if ($required.Contains([string]$entry.role)) {
        if ($required[$entry.role] -cne $relative -or $binaryPaths.ContainsKey($entry.role)) { throw "Incorrect DLL mapping for $relative" }
        $binaryPaths[$entry.role] = $path
    } elseif ($entry.role -cne 'resource' -or ($relative -match '\.(dll|exe)$' -and (!$encoderFiles.ContainsKey($relative) -or
        ($encoderFiles[$relative] -ne $entry.sha256 -and !(($AllowContentDrift -or !$TacticalAgentHash) -and $relative -ceq 'Resources/TacticalAgent/Aura.TacticalAgent.exe'))))) { throw "Unexpected release file: $relative" }
    if ($entry.sha256 -notmatch '^[0-9a-fA-F]{64}$' -or $null -eq $entry.size -or [long]$entry.size -lt 0) { throw "Invalid manifest entry: $relative" }
    # Old generated output may be incomplete. Identity, ownership and link checks still apply.
    if ($AllowContentDrift -and -not (Test-Path -LiteralPath $path)) { continue }
    $item = Get-Item -LiteralPath $path -ErrorAction Stop
    if ($item.PSIsContainer) { throw "Expected a plain file: $relative" }
    if (-not $AllowContentDrift -and ($item.Length -ne $entry.size -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $entry.sha256)) { throw "Size or SHA-256 mismatch: $relative" }
    if ($entry.role -ceq 'resource' -and -not $AllowContentDrift) { $resourceHashes.Add($relative, [string]$entry.sha256) }
}
if ($ExpectedProduct -cin @('Terrias','AuraTools')) {
    # Native installation state is shipped alongside ModConfig, never as a managed update target.
    if (!$paths.Add('.workshop-id') -and !$AllowContentDrift) { throw 'Workshop marker must not be in CorePackage.json' }
}
foreach ($item in $all) {
    if (-not $item.FullName.StartsWith($base,[StringComparison]::OrdinalIgnoreCase)) { throw "Path escapes package: $($item.FullName)" }
    $relative = $item.FullName.Substring($base.Length).Replace('\','/')
    if ($item.PSIsContainer) {
        $prefix = $relative + '/'
        if (-not @($paths | Where-Object { $_.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) }).Count) { throw "Unlisted package directory: $relative" }
    } elseif (-not $paths.Contains($relative)) { throw "Unlisted package file: $relative" }
}
if ($binaryPaths.Count -ne $required.Count) { throw 'Package is missing a required assembly.' }
if ($required.Contains('dependency') -and !$paths.Contains('Licenses/Harmony.txt')) { throw 'Harmony license is missing from the package.' }
if ($ExpectedProduct -ceq 'AuraTools' -and !$AllowContentDrift -and
    (!$paths.Contains('Resources/TacticalAgent/Aura.TacticalAgent.exe') -or !$paths.Contains('Licenses/TacticalAgent.txt'))) {
    throw 'Tactical agent or license is missing from AuraTools.'
}
if (-not $AllowContentDrift -and $ExpectedProduct -cin @('Terrias','AuraTools')) {
    $tags = @('Role','HardTag','Event','Mob','Story','Config','Cardpack','Beautify','Tool','Chinese','English','Japanese','Korean',
        '角色','难度词条','事件','怪物','故事','配置','卡包','美化','工具','中文','英语','日语','韩语')
    if ($manifest.files.path -cnotcontains 'Icon.png' -or
        $native.IconPath -cne 'Icon.png' -or $native.WorkshopVisibility -cne 'Public' -or
        $native.WorkshopTags -isnot [array] -or !@($native.WorkshopTags | Where-Object { $_ -in $tags }).Count) {
        throw "Invalid Workshop metadata or missing release assets: $ExpectedProduct"
    }
    $profilePath = Join-Path $PSScriptRoot "../../docs/构建发布/MOD信息/$ExpectedProduct/发布记录.json"
    $profile = Get-Content -LiteralPath $profilePath -Raw -Encoding UTF8 | ConvertFrom-Json
    $markerPath = Join-Path $base '.workshop-id'
    $marker = [IO.File]::ReadAllText($markerPath)
    [uint64]$numericId = 0
    if ($marker -cnotmatch '^[1-9][0-9]*\z' -or ![uint64]::TryParse($marker, [ref]$numericId) -or
        $profile.product -cne $ExpectedProduct -or $marker -cne $profile.workshopId -or
        (Get-Item -LiteralPath $markerPath -Force).Length -ne ($marker.Length + 3) -or
        $native.PublishedFileId -isnot [string] -or $native.PublishedFileId -cne $marker) {
        throw "Invalid Workshop item ID: $ExpectedProduct"
    }
}
if ($manifest.modules -isnot [array]) { throw 'Expected an array of module declarations.' }
$moduleIds = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($module in $manifest.modules) {
    if ($module.id -isnot [string] -or [string]::IsNullOrWhiteSpace($module.id) -or $module.id -cne $module.id.Trim() -or
        $module.id -match '[/\\\p{Cc}]' -or -not $moduleIds.Add($module.id) -or $module.assembly -cne $required.product -or
        $module.entryType -isnot [string] -or [string]::IsNullOrWhiteSpace($module.entryType)) {
        throw "Invalid module declaration: $($module.id)"
    }
}
if (-not $AllowContentDrift) {
    if (-not $GameManagedDir) {
        $GameManagedDir = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) "Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/Managed"
    }
    if ($PSEdition -eq 'Desktop' -or -not ('System.Reflection.MetadataLoadContext' -as [type])) {
        $sdk = & (Join-Path $PSScriptRoot 'Get-VerificationSdk.ps1') -DotNet $DotNet
        Add-Type -LiteralPath (Join-Path $sdk.ToolsDirectory 'System.Reflection.MetadataLoadContext.dll')
    }

    # Use the target Mono class library, not the verifier's own .NET types. No package code executes.
    $hostFiles = Get-ChildItem -LiteralPath $GameManagedDir -File -Filter '*.dll'
    $candidates = [string[]](@($binaryPaths.Values) + @($hostFiles.FullName))
    $redirect = $null
    if ($PSEdition -eq 'Desktop') {
        # System.Memory expects the SDK's binding redirect for Unsafe. Scope it to this exact reference.
        $memory = [Reflection.Assembly]::LoadFrom((Join-Path $sdk.ToolsDirectory 'System.Memory.dll'))
        $requested = ($memory.GetReferencedAssemblies() | Where-Object Name -eq 'System.Runtime.CompilerServices.Unsafe').FullName
        $unsafe = [Reflection.Assembly]::LoadFrom((Join-Path $sdk.ToolsDirectory 'System.Runtime.CompilerServices.Unsafe.dll'))
        $redirect = [ResolveEventHandler]{ param($sender, $request) if ($request.Name -eq $requested) { return $unsafe } }
        [AppDomain]::CurrentDomain.add_AssemblyResolve($redirect)
    }
    try {
        $resolver = [Reflection.PathAssemblyResolver]::new($candidates)
        $context = [Reflection.MetadataLoadContext]::new($resolver, 'mscorlib')
    } finally {
        if ($redirect) { [AppDomain]::CurrentDomain.remove_AssemblyResolve($redirect) }
    }
    try {
        $api = $context.LoadFromAssemblyPath($binaryPaths.api)
        $contract = $api.GetType('Aura.Core.Api.Hosting.ICoreModule', $true, $false)
        foreach ($role in $required.Keys) {
            $path = $binaryPaths[$role]
            $assembly = $context.LoadFromAssemblyPath($path)
            $name = $assembly.GetName()
            $expected = if ($role -eq 'entry') { "$ExpectedProduct.Entry" } else { [IO.Path]::GetFileNameWithoutExtension($path) }
            if ($name.Name -cne $expected) { throw "Assembly identity mismatch at $path" }
            if ($role -eq 'dependency' -and $name.Version -ne [version]'2.4.2.0') { throw "Unexpected Harmony version at $path" }
            if (($role -eq 'api' -and $name.Version.ToString(3) -ne $manifest.apiVersion) -or ($role -eq 'core' -and $name.Version.ToString(3) -ne $manifest.coreVersion)) { throw "Assembly version mismatch at $path" }

            $references = $assembly.GetReferencedAssemblies()
            foreach ($reference in $references) {
                try { [void]$context.LoadFromAssemblyName($reference) }
                catch { throw "Unresolved reference $($reference.FullName) in $($name.Name): $($_.Exception.GetBaseException().Message)" }
            }
            $refs = @($references.Name)
            $projectRefs = @($refs | Where-Object { $_ -match '^(Aura\.|AuraTools\.|Terrias\.)' })
            if ($role -eq 'entry' -and ($projectRefs.Count -gt 0 -or $refs -notcontains 'Witch')) { throw "Bootstrap reference boundary: $name ($refs)" }
            if ($role -eq 'product' -and ($projectRefs.Count -ne 1 -or $projectRefs[0] -cne 'Aura.Core.Api')) { throw "Product reference boundary: $name ($refs)" }
            if ($role -in @('api','foundation','product')) {
                $allowed = @('netstandard','mscorlib','System','System.Core')
                if ($role -eq 'product') { $allowed += 'Aura.Core.Api' }
                foreach ($reference in $refs) {
                    if ($reference -notin $allowed -and $reference -notlike 'System.*') { throw "Unexpected $role dependency: $reference" }
                }
            }
            if ($role -eq 'core' -and @($projectRefs | Where-Object { $_ -notin @('Aura.Core.Api','Aura.Foundation') }).Count) { throw "Core references a product: $name" }
            if ($role -eq 'product') {
                # Each value uses the same digest constant as the product's runtime registration.
                # The manifest hashes above have already been checked against the packaged bytes.
                $prefix = 'Aura.Resource.Sha256/'
                $declared = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
                foreach ($attribute in $assembly.GetCustomAttributesData()) {
                    if ($attribute.AttributeType.FullName -cne 'System.Reflection.AssemblyMetadataAttribute') { continue }
                    $key = [string]$attribute.ConstructorArguments[0].Value
                    if (-not $key.StartsWith($prefix, [StringComparison]::Ordinal)) { continue }
                    $resource = $key.Substring($prefix.Length)
                    $expectedHash = [string]$attribute.ConstructorArguments[1].Value
                    if (-not $declared.Add($resource) -or $expectedHash -notmatch '^[0-9a-fA-F]{64}\z') {
                        throw "Invalid registered resource fingerprint: $resource"
                    }
                    if (-not $resourceHashes.ContainsKey($resource)) { throw "Missing registered package resource: $resource" }
                    if ($resourceHashes[$resource] -ne $expectedHash) {
                        throw "Registered resource SHA-256 mismatch: $resource (registered $expectedHash, packaged $($resourceHashes[$resource]))"
                    }
                }
                # The local release definition identifies modules whose registration must be verifiable.
                # Older DLLs of this release can lack the metadata even when their manifest was regenerated.
                if ($ExpectedProduct -cmatch '^[A-Za-z][A-Za-z0-9._-]*\z') {
                    $definitionPath = Join-Path $PSScriptRoot "../../src/Mods/$ExpectedProduct/Package/Product.json"
                    if (Test-Path -LiteralPath $definitionPath -PathType Leaf) {
                        $definition = Get-Content -Raw -Encoding UTF8 -LiteralPath $definitionPath | ConvertFrom-Json
                        if ($definition.productId -ceq $ExpectedProduct -and $definition.productVersion -ceq $manifest.productVersion) {
                            $activeOwners = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
                            foreach ($owner in $definition.modules) {
                                if ($manifest.modules | Where-Object { $_.id -ceq $owner.id -and $_.entryType -ceq $owner.entryType }) {
                                    [void]$activeOwners.Add($owner.id)
                                }
                            }
                            foreach ($file in $definition.resources) {
                                if ($file.registeredBy -and $activeOwners.Contains($file.registeredBy) -and -not $declared.Contains($file.target)) {
                                    throw "Missing registered resource fingerprint: $($file.target) ($ExpectedProduct/$($file.registeredBy)). Rebuild the product DLL to verify this release."
                                }
                            }
                        }
                    }
                }
                foreach ($module in $manifest.modules) {
                    $type = $assembly.GetType($module.entryType, $false, $false)
                    if (-not $type -or $type.Assembly -ne $assembly -or -not $type.IsVisible -or $type.IsAbstract -or
                        $type.ContainsGenericParameters -or -not $type.GetConstructor([Type]::EmptyTypes) -or -not $contract.IsAssignableFrom($type)) {
                        throw "Invalid module entry type '$($module.entryType)' in $($name.Name) for $($module.id): expected a visible, concrete, closed ICoreModule with a public parameterless constructor."
                    }
                }
            }
        }
    } finally { $context.Dispose() }
}

if (-not $Quiet -and -not $AllowContentDrift) { Write-Output "Verified package $ExpectedProduct ($($manifest.files.Count) immutable files, $($declared.Count) registered resource digests)." }
