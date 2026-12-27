# Windows PowerShell and pwsh both verify package paths. Match the runtime's per-segment rules.
function Test-DistributionPath([string]$Path) {
    if (!$Path -or $Path -match '[:\\]|(^|/)(Mods?Data|Drafts|Source|\.git)(/|$)|\.modproj$') { return $false }
    foreach ($part in $Path.Split('/')) {
        if (!$part -or $part.Trim() -cne $part -or $part.EndsWith('.') -or
            $part.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0) { return $false }
    }
    return $true
}
