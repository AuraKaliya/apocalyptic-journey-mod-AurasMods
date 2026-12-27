#requires -Version 7.2
. "$PSScriptRoot/Paths.ps1"
# Offline checks shared by the test runner and the packer. No product assemblies are executed.
function Initialize-ContentScanner {
    if ('Aura.Verification.ContentScanner' -as [type]) { return }
    $refs = @("$PSHOME/Microsoft.CodeAnalysis.dll", "$PSHOME/Microsoft.CodeAnalysis.CSharp.dll",
        'System.Collections.dll','System.Collections.Immutable.dll','System.Text.RegularExpressions.dll','System.IO.FileSystem.Watcher.dll',
        'System.Linq.dll','System.Security.Cryptography.dll','System.Security.Cryptography.Algorithms.dll')
    # The Roslyn bundled with pwsh can target an earlier System.Runtime than its host.
    Add-Type -Path "$PSScriptRoot/Scan.cs" -ReferencedAssemblies $refs -CompilerOptions '/nowarn:1701,1702'
}

function Get-ContentSourceIssues([string]$Root, [string]$Role, $Exceptions) {
    $folders = @("src/resource/UnityProject/Assets/$Role")
    if ($Role -eq 'Core') { $folders += 'src/Core','src/Foundation' }
    else { $folders += "src/Mods/$Role" }
    $names = @(foreach ($folder in $folders) {
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $Root $folder) -Recurse -File -Filter '*.cs') {
            $name = [IO.Path]::GetRelativePath($Root, $file.FullName).Replace('\','/')
            if ($name -cnotlike 'src/Foundation/ThirdParty/*') { $name }
        }
    })
    $sources = @($names | ForEach-Object { [IO.File]::ReadAllText((Join-Path $Root $_)) })
    $contracts = @()
    $members = @()
    if ($Role -eq 'AuraTools') {
        $contracts = @(Get-ChildItem -LiteralPath "$Root/src/Core/Public" -Recurse -File -Filter '*.cs' |
            ForEach-Object { [IO.File]::ReadAllText($_.FullName) })
        $members = @(foreach ($group in $Exceptions) {
            foreach ($member in $group.members) { "$($group.file)#$member" }
        })
    }
    [Aura.Verification.ContentScanner]::Scan($Role, $names, $sources, $contracts, $members)
}

function Assert-ContentSourceIssues($Issues, $Exceptions) {
    $remaining = [Collections.Generic.List[string]]::new()
    foreach ($group in $Exceptions) {
        if ($group.status -cne 'trusted' -or !$group.reason -or !$group.sites.Count) {
            throw "Invalid ownership exception for $($group.file)"
        }
        foreach ($key in $group.sites) {
            if ($key -cnotmatch '^(ProviderKey|ProviderEnum|PackageSetting|ToolDefinition|ToolPublication|ToolDeclaration)/[0-9A-F]{24}$') {
                throw "Unsupported ownership exception $key"
            }
            $remaining.Add("$($group.file)#$key")
        }
    }
    $errors = @(foreach ($issue in $Issues) {
        # Consume one exact occurrence. Copying a pinned operation must still fail.
        if (!$remaining.Remove("$($issue.Path)#$($issue.Key)")) {
            $detail = $issue.Detail -replace '\s+',' '
            "$($issue.Path):$($issue.Line) [$($issue.Rule)] $($detail.Substring(0,[Math]::Min($detail.Length,120)))"
        }
    })
    if ($errors.Count -or $remaining.Count) {
        $stale = @($remaining | ForEach-Object { "Obsolete ownership exception $_" })
        throw (($errors + $stale) -join [Environment]::NewLine)
    }
}

function Assert-ContentResourcePath([string]$Path) {
    if (!(Test-DistributionPath $Path) -or $Path -match '(^|/)(tests|Old)(/|$)') {
        throw "Invalid or private content path: $Path"
    }
}

function Assert-ToolDirectoryValue($Value, [string]$Field) {
    if ($Value -is [Collections.IDictionary]) {
        foreach ($entry in $Value.GetEnumerator()) {
            Assert-ToolDirectoryValue $entry.Value $entry.Key
        }
    } elseif ($Value -is [array]) {
        foreach ($item in $Value) { Assert-ToolDirectoryValue $item $Field }
    } elseif ($Value -is [string] -and $Field -in 'key','entry','toggle','icon' -and
        $Value -match '^(?:[^:]+:)?([^:/\\]+)[/\\]' -and $Matches[1] -cnotin 'Core','AuraTools') {
        throw "Tool directory binds a theme ID: $Value"
    }
}

function Resolve-DeclaredInput([string]$Root,[string]$Project,[string]$DeclaringFile,[string]$InputPath) {
    $projectDir = Split-Path -Parent (Join-Path $Root $Project)
    $declaringDir = Split-Path -Parent (Join-Path $Root $DeclaringFile)
    $expanded = $InputPath.Replace('$(MSBuildProjectDirectory)',$projectDir).Replace('$(MSBuildThisFileDirectory)',"$declaringDir/")
    if ($expanded -match '[$@%]\(') { throw "Unresolved build input $InputPath in $DeclaringFile" }
    return [IO.Path]::GetRelativePath($Root,[IO.Path]::GetFullPath($expanded,$projectDir)).Replace('\','/')
}

function Assert-ProjectInputs([string]$Root,[string]$Project,[string]$Owner,[string]$DeclaringFile,[xml]$Document) {
    $knowledge = switch ($Project) {
        'src/Core/Aura.Core.csproj' { 'Game' }
        'src/Mods/Terrias/Terrias.Runtime.csproj' { 'Terrias' }
    }
    foreach ($prop in $Document.SelectNodes('//*[local-name()="KnowledgeSource"]')) {
        if (!$knowledge -or $prop.InnerText -cne $knowledge) { throw "Foreign knowledge source in $DeclaringFile" }
    }
    $book = 'tools/Knowledge/Books.targets'
    if ($DeclaringFile -ceq $book) {
        if ($Document.Project.PropertyGroup.KnowledgeFile -cne '$(KnowledgeRoot)/build/Knowledge/$(KnowledgeSource).json') {
            throw "Unexpected knowledge file in $book"
        }
    } elseif ($Document.SelectNodes('//*[local-name()="KnowledgeFile" or local-name()="KnowledgeRoot"]').Count) {
        throw "Unexpected knowledge override in $DeclaringFile"
    }
    foreach ($node in $Document.SelectNodes('//*[local-name()="Import"]')) {
        $target = Resolve-DeclaredInput $Root $Project $DeclaringFile $node.Project
        if ($DeclaringFile -cne $Project -or !(
            ($knowledge -and $target -ceq $book) -or
            ($Project -like '*/Entry/*.csproj' -and $target -ceq 'tools/Build/Entry.targets'))) {
            throw "Unreviewed project import $DeclaringFile <- $target"
        }
        if ($target -ceq $book -and $Document.Project.PropertyGroup.KnowledgeSource -cne $knowledge) {
            throw "Missing knowledge source in $DeclaringFile"
        }
        $imported = [xml](Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $Root $target))
        Assert-ProjectInputs $Root $Project $Owner $target $imported
    }
    foreach ($node in $Document.SelectNodes('//*[@Include and (local-name()="Compile" or local-name()="EmbeddedResource" or local-name()="Content")]')) {
        foreach ($part in $node.Include.Split(';')) {
            if ($DeclaringFile -ceq $book -and $node.LocalName -eq 'EmbeddedResource' -and $part -ceq '$(KnowledgeFile)') { continue }
            $relative = Resolve-DeclaredInput $Root $Project $DeclaringFile $part
            $local = switch ($Owner) {
                'Core' { $relative -clike 'src/Core/*' -or $relative -clike 'src/resource/Core/*' }
                'Foundation' { $relative -clike 'src/Foundation/*' }
                default { $relative -clike "src/Mods/$Owner/*" }
            }
            $gui = $Owner -ne 'Foundation' -and $relative -clike "src/resource/UnityProject/Assets/$Owner/*"
            $entry = $DeclaringFile -ceq 'tools/Build/Entry.targets' -and $node.LocalName -ceq 'Compile' -and
                ($relative -ceq 'src/Core/Hosting/ApiGeneration.cs' -or $relative -clike 'src/Core/Hosting/Bootstrap/*.cs')
            if (!$local -and !$gui -and !$entry) { throw "Foreign product input $DeclaringFile <- $part" }
            if ($Owner -eq 'AuraTools' -and $node.LocalName -ne 'Compile') {
                if ($relative -cne 'src/Mods/AuraTools/Tools/Settings/Directory.json') {
                    throw "Review new embedded tool content $relative"
                }
                $directory = Get-Content -LiteralPath (Join-Path $Root $relative) -Raw -Encoding UTF8 | ConvertFrom-Json -AsHashtable
                Assert-ToolDirectoryValue $directory
            }
        }
    }
}

function Assert-ProductIncludes([string]$Root, [string]$Owner) {
    $projects = switch ($Owner) {
        'Core' { 'src/Core/Aura.Core.csproj','src/Core/Public/Aura.Core.Api.csproj' }
        'Foundation' { 'src/Foundation/Aura.Foundation.csproj' }
        default { "src/Mods/$Owner/$Owner.Runtime.csproj","src/Mods/$Owner/Entry/$Owner.Entry.csproj" }
    }
    foreach ($project in $projects) {
        $doc = [xml](Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $Root $project))
        Assert-ProjectInputs $Root $project $Owner $project $doc
    }
}

function Assert-ProductContent([string]$Root, [string]$Product, $Spec, $Policy) {
    if ($Spec.productId -cne $Product -or !$Spec.resources.Count -or !$Spec.modules.Count) {
        throw "Missing or invalid product declaration for $Product"
    }
    $modules = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $targets = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($module in $Spec.modules) {
        if (!$module.id -or !$modules.Add($module.id) -or $module.assembly -cne "Runtime/$Product.Runtime.dll" -or
            !$module.entryType.StartsWith("$Product.",[StringComparison]::Ordinal)) {
            throw "Invalid module owner $Product/$($module.id)"
        }
        if ($Product -ne 'AuraTools') { continue }
        if ($module.id -ceq 'Bundled.GuiIcons' -and $module.entryType -ceq 'AuraTools.Presentation.BundledGuiIcons') { continue }
        if ($module.id -match '^Bundled\.' -or $module.entryType -match '\.Bundled') {
            throw "Unexpected tool content module $($module.id) / $($module.entryType)"
        }
    }
    foreach ($resource in $Spec.resources) {
        $file = [string]$resource.source
        $target = [string]$resource.target
        Assert-ContentResourcePath $file
        Assert-ContentResourcePath $target
        if (!$targets.Add($target)) { throw "Duplicate target $Product/$target" }
        if ($null -ne $resource.registeredBy -and !$modules.Contains($resource.registeredBy)) {
            throw "Unknown registering module $Product/$($resource.registeredBy) for $target"
        }
        $shared = $file -cmatch '^src/resource/Core/GUI/Bundles/([^/]+\.bundle)$' -and $target -ceq "Resources/GUI/$($Matches[1])"
        if (!$shared -and $file -cnotlike "src/resource/$Product/*" -and $file -cnotlike "src/resource/UnityProject/Assets/$Product/*") {
            throw "Foreign resource source $Product/$target <- $file"
        }
        $absolute = Join-Path $Root $file
        if (!(Test-Path -LiteralPath $absolute -PathType Leaf)) { throw "Missing resource source $Product/$target <- $file" }
        if ($Product -ne 'AuraTools' -or $shared) { continue }
        # Allow tool UI and binaries only in their own delivery paths, not arbitrary files renamed to a GUI target.
        if ($target -ceq 'Icon.png' -and $file -ceq 'src/resource/AuraTools/Icon.png') { continue }
        if ($target -cmatch '^Resources/GUI/Icons/[^/]+\.png$' -and
            $file -cmatch '^src/resource/(UnityProject/Assets/)?AuraTools/GUI/(Icons|Map)/[^/]+\.png$') { continue }
        if ($target -cmatch '^Resources/GUI/([^/]+\.bundle)$' -and
            $file -ceq "src/resource/AuraTools/GUI/Bundles/$($Matches[1])") { continue }
        if ($target -cmatch '^Resources/Encoder/win-x64/[^/]+\.(dll|exe|json|txt|md)$' -and
            $file -ceq "src/resource/AuraTools/$target") { continue }
        throw "Theme content must be declared by its provider: $target <- $file"
    }
}
