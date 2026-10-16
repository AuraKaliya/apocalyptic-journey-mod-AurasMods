param(
    [ValidateSet('Terrias', 'AuraToolsExp', 'all')][string]$Product = 'all'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$failures = [Collections.Generic.List[string]]::new()
$placeholder = '\{([A-Za-z0-9_]+)(?:,-?\d+)?(?::[^{}]+)?\}'
function Placeholders([string]$Text) {
    return (@([regex]::Matches($Text, $placeholder) | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique) -join '|')
}
function Check-RegistryText($Node, [string]$Path, $Sources, [bool]$NamesOnly = $false) {
    if ($Node -is [Collections.IDictionary]) {
        if ($Node.Contains('zh-Hans')) {
            if (-not $Node['en'] -or $Node['en'] -match '[\p{IsCJKUnifiedIdeographs}]') {
                $failures.Add("$Path has no usable English translation.")
            }
            if ((Placeholders $Node['zh-Hans']) -cne (Placeholders $Node['en'])) {
                $failures.Add("$Path changes localization placeholders.")
            }
            return
        }
        foreach ($key in $Node.Keys) {
            $value = $Node[$key]
            if ($value -is [string]) {
                $fieldPattern = if ($NamesOnly) { '^(name|displayName|title)$' } else { '^(name|displayName|description|label|title)$' }
                if (($key -match $fieldPattern -or $Path.EndsWith('.formLabels')) `
                    -and $value -match '[\p{IsCJKUnifiedIdeographs}]' -and -not $Sources.Contains($value)) {
                    $failures.Add("$Path.$key has no English catalog entry: $value")
                }
            } else { Check-RegistryText $value "$Path.$key" $Sources $NamesOnly }
        }
    } elseif ($Node -is [Collections.IEnumerable] -and $Node -isnot [string]) {
        $index = 0
        foreach ($value in $Node) { Check-RegistryText $value "$Path[$index]" $Sources $NamesOnly; $index++ }
    }
}
$products = if ($Product -eq 'all') { @('Terrias', 'AuraToolsExp') } else { @($Product) }
foreach ($name in $products) {
    $path = Join-Path $repo "$name/localization.registry.json"
    if (-not (Test-Path -LiteralPath $path)) { $failures.Add("Missing catalog: $path"); continue }
    $document = Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json -AsHashtable
    if ($document.schemaVersion -ne 1) { $failures.Add("Unsupported catalog schema: $name") }
    $sources = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($pair in $document.entries.GetEnumerator()) {
        $entry = $pair.Value
        if (-not $entry['zh-Hans'] -or -not $entry['en']) { $failures.Add("$name/$($pair.Key): Chinese or English is empty.") }
        if ($entry['en'] -match '[\p{IsCJKUnifiedIdeographs}]') { $failures.Add("$name/$($pair.Key): English contains untranslated Chinese.") }
        if ((Placeholders $entry['zh-Hans']) -cne (Placeholders $entry['en'])) { $failures.Add("$name/$($pair.Key): placeholders differ.") }
        [void]$sources.Add([string]$entry['zh-Hans'])
    }
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $repo "$name-Dev") -Filter '*.cs' -File -Recurse) {
        if ($file.FullName -match '\\(obj|bin|VisualAssets|Generated)\\') { continue }
        $source = [IO.File]::ReadAllText($file.FullName)
        foreach ($match in [regex]::Matches($source, '(?:TextCatalog|AuraToolsText|TerriasTextCatalog)\.Text\(\s*"((?:\\.|[^"\\])*)"')) {
            $message = [regex]::Unescape($match.Groups[1].Value)
            if ($message -match '[\p{IsCJKUnifiedIdeographs}]' -and -not $sources.Contains($message)) {
                $failures.Add("$($file.Name): missing source-message translation: $message")
            }
        }
    }
    if ($name -eq 'Terrias') {
        foreach ($file in @('spirit.intent.registry.json', 'spirit.training.registry.json', 'spirit.growth.registry.json',
            'spirit.artifact.registry.json', 'familiar.blessing.registry.json', 'companion.intent.registry.json',
            'endless_abyss.evolution_traits.registry.json')) {
            Check-RegistryText (Get-Content -LiteralPath (Join-Path $repo "Terrias/$file") -Raw | ConvertFrom-Json -AsHashtable) $file $sources
        }
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $repo 'Terrias/Text') -Recurse -Filter '*.csv' -File) {
            foreach ($row in @(Import-Csv -LiteralPath $file.FullName | Select-Object -Skip 1)) {
                foreach ($field in $row.PSObject.Properties.Name | Where-Object { $_.EndsWith('_en') }) {
                    $original = [string]$row.($field.Substring(0, $field.Length - 3))
                    $english = [string]$row.$field
                    if ($original -and (-not $english -or $english -match '[\p{IsCJKUnifiedIdeographs}]')) {
                        $failures.Add("$($file.Name)/$($row.Id)/${field}: English is missing or contains Chinese.")
                    }
                }
            }
        }
    } else {
        # The tool displays descriptive names from both products' shared resources.
        # Validate those names without treating paths, IDs, or player files as UI.
        foreach ($root in @('AuraToolsExp/SharedResources', 'Terrias/SharedResources')) {
            foreach ($file in Get-ChildItem -LiteralPath (Join-Path $repo $root) -Recurse -File -Filter '*.json') {
                Check-RegistryText (Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json -AsHashtable) $file.Name $sources $true
            }
        }
        Check-RegistryText (Get-Content -LiteralPath (Join-Path $repo 'AuraToolsExp/card-visual.registry.json') -Raw | ConvertFrom-Json -AsHashtable) 'card-visual.registry.json' $sources $true
    }
    Write-Host "$name localization: $($document.entries.Count) messages checked."
}
if ($failures.Count) { throw ("Localization audit failed:`n" + ($failures -join "`n")) }
Write-Host 'English catalogs, source references, registry descriptions and placeholders passed.'
