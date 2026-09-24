Set-StrictMode -Version Latest

function Get-AuraAcceptancePlan {
    param([string]$RepoRoot,[string]$CatalogPath,[string]$Profile='comprehensive',[string[]]$CheckId=@())
    $catalog=Get-Content -LiteralPath $CatalogPath -Raw -Encoding UTF8|ConvertFrom-Json
    if($catalog.schemaVersion -ne 1){throw 'Unsupported acceptance catalog schema.'}
    $byId=@{}
    foreach($check in $catalog.checks){
        foreach($field in @('id','layer','kind','path','why')){if([string]::IsNullOrWhiteSpace([string]$check.$field)){throw "Missing $field in acceptance check."}}
        if($check.kind -notin @('script','dotnet','internal','game')){throw "Unknown check kind: $($check.kind)"}
        if(@($check.covers).Count -eq 0){throw "Missing coverage: $($check.id)"}
        if($byId.ContainsKey($check.id)){throw "Duplicate acceptance id: $($check.id)"}
        if($check.kind -in @('script','dotnet')){
            $path=[IO.Path]::GetFullPath((Join-Path $RepoRoot $check.path))
            if(-not $path.StartsWith([IO.Path]::GetFullPath($RepoRoot).TrimEnd('\','/')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) {throw "Acceptance path escapes workspace: $path"}
            if(-not(Test-Path -LiteralPath $path -PathType Leaf)){throw "Missing acceptance entry: $path"}
        }
        $byId[$check.id]=$check
    }
    foreach($check in $catalog.checks){foreach($dependency in $check.requires){if(-not $byId.ContainsKey($dependency)){throw "Unknown prerequisite $dependency for $($check.id)"}}}
    $requested=@(if($CheckId.Count){$CheckId}else{$catalog.checks|Where-Object {$Profile -in $_.profiles}|ForEach-Object id})
    if(-not $requested.Count){throw "Empty or unknown profile: $Profile"}
    $visiting=@{};$visited=@{};$ordered=New-Object 'System.Collections.Generic.List[object]'
    function Visit([string]$Id){
        if(-not $byId.ContainsKey($Id)){throw "Unknown acceptance id: $Id"}
        if($visiting.ContainsKey($Id)){throw "Acceptance prerequisite cycle at $Id"}
        if($visited.ContainsKey($Id)){return}
        $visiting[$Id]=$true
        foreach($dependency in $byId[$Id].requires){Visit $dependency}
        $visiting.Remove($Id);$visited[$Id]=$true;$ordered.Add($byId[$Id])
    }
    foreach($id in $requested){Visit $id}
    [pscustomobject]@{Catalog=$catalog;Checks=$ordered.ToArray();Profile=$Profile}
}

function Get-AuraAcceptanceStatus {
    param([object[]]$Results,[int]$ManualCount=0)
    if($Results.Count -eq 0){return 'incomplete'}
    if(@($Results|Where-Object {$_.status -in @('failed','blocked')}).Count){return 'failed'}
    if(@($Results|Where-Object status -ne 'passed').Count){return 'incomplete'}
    if($ManualCount -gt 0){return 'automated-passed-manual-pending'}
    return 'passed'
}
function Convert-AuraAcceptanceArguments {
    param([object]$Arguments,[hashtable]$Values)
    $result=New-Object 'System.Collections.Generic.List[string]'
    foreach($property in $Arguments.PSObject.Properties){
        $value=$property.Value
        # Compare placeholders only as strings; PowerShell coerces nonempty strings to true.
        if($value -is [string] -and $value.StartsWith([char]36)){
            if(-not $Values.ContainsKey($value) -or [string]::IsNullOrWhiteSpace([string]$Values[$value])){throw "Required argument unavailable: $value"}
            $value=$Values[$value]
        }
        if($value -is [bool]){if($value){$result.Add('-'+$property.Name)}}
        else{$result.Add('-'+$property.Name);$result.Add([string]$value)}
    }
    return $result.ToArray()
}
Export-ModuleMember -Function Get-AuraAcceptancePlan,Get-AuraAcceptanceStatus,Convert-AuraAcceptanceArguments
