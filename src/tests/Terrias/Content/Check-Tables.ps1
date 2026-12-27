param([string]$Sandbox)
$ErrorActionPreference='Stop'
$base=(Resolve-Path -LiteralPath 'src/resource/Terrias').Path
$index=@{}
function Get-TableRows([string]$path,[string]$required=''){
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    # First CSV record after the header documents the native schema.
    $rows=@(Import-Csv -LiteralPath $path)
    if(!$rows.Count -or $rows[0].PSObject.Properties.Name -cnotcontains 'Id' -or $rows[0].Id -cnotin '唯一标识','唯一的标识（不能重复）','Id'){throw "Missing ID description in $path"}
    if($required -and $rows[0].PSObject.Properties.Name -cnotcontains $required){throw "Missing $required column in $path"}
    foreach($row in ($rows|Select-Object -Skip 1)){
        if([string]::IsNullOrWhiteSpace($row.Id) -or !$seen.Add($row.Id)){throw "Blank or duplicate ID '$($row.Id)' in $path"}
        $row
    }
}
$paired=0
foreach($file in Get-ChildItem -Path "$base/Data" -File -Recurse -Filter '*.csv'){
    $relative=[IO.Path]::GetRelativePath("$base/Data",$file.FullName).Replace('\','/')
    $kind=$file.Directory.Name
    if(!$index.ContainsKey($kind)){$index[$kind]=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)}
    $required=@{Level='EnemyIds';Enemy='CardList';Card='PackBelong'}[$kind]
    if($relative -ceq 'Card/cursecard.csv'){$required=''}
    $rows=@(Get-TableRows $file.FullName $required)
    if(!$rows.Count){throw "Empty data table $relative"}
    foreach($row in $rows){$index[$kind].Add("Terrias_$($file.BaseName)_$($row.Id)",$row)}
    if($kind -eq 'Level'){continue}
    $labels=@(Get-TableRows "$base/Text/$relative")
    if(!$labels.Count -or (Compare-Object $rows.Id $labels.Id -CaseSensitive)){throw "Mismatched labels in $relative"}
    $paired+=$rows.Count
}
foreach($file in Get-ChildItem -Path "$base/Text" -File -Recurse -Filter '*.csv'){
    if($file.Directory.Name -eq 'KeyWordsDic'){$null=Get-TableRows $file.FullName;continue}
    if(!(Test-Path -LiteralPath (Join-Path "$base/Data" ([IO.Path]::GetRelativePath("$base/Text",$file.FullName))))){throw "Orphan text $file"}
}
foreach($rule in @(@('Card','PackBelong','CardPack'),@('Level','EnemyIds','Enemy'),@('Enemy','CardList','EnemyCard'))){
    $kind,$field,$target=$rule
    foreach($pair in $index[$kind].GetEnumerator()){
        foreach($id in ([string]$pair.Value.$field -split '[,;]')){
            if($id.Trim().StartsWith('Terrias_',[StringComparison]::Ordinal) -and !$index[$target].ContainsKey($id.Trim())){
                throw "$($pair.Key) $field references missing $target $id"
            }
        }
    }
}
if($Sandbox){
    $probe=Join-Path $Sandbox 'table-schema.csv'
    foreach($sample in @(
        @('EnemyIds',"Id,EnemyIds`nfirst,enemy1`nsecond,enemy2"),
        @('EnemyIds',"Id,EnemyId`n唯一标识,敌人`nfirst,enemy1"),
        @('CardList',"Id,Cards`n唯一标识,卡牌`nfirst,test"),
        @('CardList',"Id,CardList`n唯一标识,卡牌`nfirst,test`nfirst,test2")
    )){
        Set-Content -LiteralPath $probe -Value $sample[1] -Encoding utf8NoBOM
        try{$null=Get-TableRows $probe $sample[0]}catch{if($_.Exception.Message -match '^(Missing |Blank or duplicate ID )'){continue};throw}
        throw "Invalid table schema accepted for $($sample[0])"
    }
}
"Verified $paired text identities and local card pack, level and enemy card references."
