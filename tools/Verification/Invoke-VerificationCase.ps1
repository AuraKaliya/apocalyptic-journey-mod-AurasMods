param(
    [Parameter(Mandatory,Position=0)][string]$Mono,
    [Parameter(Mandatory,Position=1)][string]$Assembly,
    [Parameter(Mandatory,Position=2)][string]$Scenario,
    [Parameter(ValueFromRemainingArguments)][string[]]$Arguments
)
$ErrorActionPreference = 'Stop'
$completed = $false
& $Mono $Assembly $Scenario @Arguments | ForEach-Object {
    if ($_.TrimStart([char]0xfeff) -ceq "PASS $Scenario") { $completed = $true }
    $_
}
# Interrupted transactions deliberately exit before their completion line.
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if (!$completed) {
    Write-Output "Missing completion marker for $Scenario"
    exit 1
}
exit 0
