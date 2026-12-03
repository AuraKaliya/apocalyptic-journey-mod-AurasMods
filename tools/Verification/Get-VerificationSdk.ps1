[CmdletBinding()]
param([string]$DotNet)
$ErrorActionPreference = 'Stop'
if (-not $DotNet) {
    $bundled = 'D:/ThirdLibrary/dotnet/8.0.428/dotnet.exe'
    $DotNet = if (Test-Path -LiteralPath $bundled) { $bundled } else { (Get-Command dotnet -ErrorAction Stop).Source }
}
$installed = @(& $DotNet --list-sdks)
if ($LASTEXITCODE -ne 0) { throw "Cannot enumerate SDKs with $DotNet" }
for ($index = $installed.Count - 1; $index -ge 0; $index--) {
    if ($installed[$index] -match '^(\S+) \[(.+)\]$') {
        $sdk = Join-Path $Matches[2] $Matches[1]
        if (Test-Path -LiteralPath (Join-Path $sdk 'System.Reflection.MetadataLoadContext.dll')) {
            return [pscustomobject]@{ DotNet = $DotNet; Directory = $sdk }
        }
    }
}
throw "No installed .NET SDK provides System.Reflection.MetadataLoadContext: $DotNet"
