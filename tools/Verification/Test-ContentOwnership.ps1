#requires -Version 7.2
[CmdletBinding()]
param([ValidateSet('Terrias','AuraTools')][string]$Product)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
. "$PSScriptRoot/ContentOwnership/Rules.ps1"
Initialize-ContentScanner
$policy = Get-Content -LiteralPath "$PSScriptRoot/ContentOwnership/Exceptions.json" -Raw -Encoding UTF8 | ConvertFrom-Json -AsHashtable
$products = if ($Product) { @($Product) } else { 'Terrias','AuraTools' }
$included = @('Core') + @($products)
$exceptions = @($policy.source | Where-Object {
    if ($_.file -cmatch '^src/(?:Mods/|resource/UnityProject/Assets/)?(Core|Terrias|AuraTools)/') {
        $Matches[1] -cin $included
    } else { throw "Invalid ownership exception file $($_.file)" }
})
Assert-ProjectInputs $repo 'Directory.Build.props' Shared 'Directory.Build.props' ([xml](Get-Content -Raw -Encoding UTF8 -LiteralPath "$repo/Directory.Build.props"))
Assert-ProductIncludes $repo Core
Assert-ProductIncludes $repo Foundation
foreach ($id in $products) {
    $directory = Join-Path $repo "src/Mods/$id"
    $spec = Get-Content -LiteralPath "$directory/Package/Product.json" -Encoding UTF8 -Raw | ConvertFrom-Json
    Assert-ProductContent $repo $id $spec $policy
    Assert-ProductIncludes $repo $id
    Write-Output "$id $($spec.modules.Count) modules, $($spec.resources.Count) declared resources"
}
$found = @(foreach ($role in $included) { Get-ContentSourceIssues $repo $role $exceptions })
Assert-ContentSourceIssues $found $exceptions
Write-Output "Ownership verified. Reviewed boundaries: $($found.Count)."
