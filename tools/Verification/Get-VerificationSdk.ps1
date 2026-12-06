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
        # Windows PowerShell runs on .NET Framework. The SDK ships its MSBuild tools for both runtimes.
        $tools = if ($PSEdition -eq 'Desktop') { Join-Path $sdk 'Sdks/Microsoft.NET.Sdk/tools/net472' } else { $sdk }
        if (Test-Path -LiteralPath (Join-Path $tools 'System.Reflection.MetadataLoadContext.dll') -PathType Leaf) {
            return [pscustomobject]@{ DotNet = $DotNet; Directory = $sdk; ToolsDirectory = $tools }
        }
    }
}
throw "No installed .NET SDK provides System.Reflection.MetadataLoadContext: $DotNet"
