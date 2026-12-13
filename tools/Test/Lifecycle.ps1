param([string]$sandbox,[string]$Product,[string]$GameManagedDir,[string]$DotNet)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../..").Path
function New-ModuleTemplate([string]$Product, [string]$Compiler) {
    # Full product startup needs Unity. Preserve the genuine Entry, shared images, module IDs,
    # dependencies, capability lists and every resource. Replace only the business implementations.
    $original = Join-Path $root "dist/$Product"
    $template = [IO.Directory]::CreateDirectory((Join-Path $sandbox "fixtures/$Product")).FullName
    $manifest = Get-Content -LiteralPath (Join-Path $original 'CorePackage.json') -Raw | ConvertFrom-Json -AsHashtable
    $productRows = @($manifest.files | Where-Object role -ceq 'product')
    if ($productRows.Count -ne 1 -or @($manifest.modules | Where-Object id -ceq 'Runtime').Count -ne 1) {
        throw "Expected an unambiguous runtime assembly and Runtime module for $Product"
    }
    $image = $productRows[0]
    $output = Join-Path $template "$Product.Runtime.dll"
    $references = @(
        ('/reference:' + (Join-Path $GameManagedDir 'mscorlib.dll'))
        ('/reference:' + (Join-Path $GameManagedDir 'netstandard.dll'))
        ('/reference:' + (Join-Path $original 'Runtime/Aura.Core.Api.dll'))
    )
    & $DotNet $Compiler /noconfig /nologo /nostdlib+ /deterministic+ /target:library "/out:$output" @references (Join-Path $root 'src/tests/Packaging/StartupRuntimeFixture.cs')
    if ($LASTEXITCODE -ne 0) { throw "Failed to build startup module fixture for $Product" }
    foreach ($module in $manifest.modules) {
        if ($module.assembly -cne $image.path) { throw "Unexpected product assembly for $Product/$($module.id)" }
        $module.entryType = 'HostingPackageFixtures.StartupModule'
    }
    $image.size = (Get-Item -LiteralPath $output).Length
    $image.sha256 = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText((Join-Path $template 'CorePackage.json'), ($manifest | ConvertTo-Json -Depth 24))
    Write-Output "Prepared $Product lifecycle fixture for $($manifest.modules.Count) original module declarations."
}

$sdk=& "$root/tools/Verification/Get-VerificationSdk.ps1" -DotNet $DotNet
New-ModuleTemplate $Product (Join-Path $sdk.Directory 'Roslyn/bincore/csc.dll')
