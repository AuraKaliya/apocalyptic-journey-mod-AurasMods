$ErrorActionPreference='Stop'
$graph=@{
    'Foundation/Aura.Foundation'=@()
    'Core/Public/Aura.Core.Api'=@()
    'Core/Aura.Core'=@('Foundation/Aura.Foundation','Core/Public/Aura.Core.Api')
}
foreach($p in 'Terrias','AuraTools'){
    $graph["Mods/$p/$p.Runtime"]=@('Core/Public/Aura.Core.Api')
    $graph["Mods/$p/Entry/$p.Entry"]=@()
}
$source=(Resolve-Path -LiteralPath 'src').Path
foreach($id in $graph.Keys){
    $path=Join-Path $source "$id.csproj"
    $xml=[xml](Get-Content -LiteralPath $path -Raw)
    $actual=@(foreach($ref in $xml.SelectNodes('//ProjectReference')){
        $target=[IO.Path]::GetFullPath($ref.Include,(Split-Path $path -Parent))
        [IO.Path]::GetRelativePath($source,$target).Replace('\','/') -replace '\.csproj$',''
    })
    if((($actual | Sort-Object) -join ',') -cne (($graph[$id] | Sort-Object) -join ',')){throw "Unexpected dependencies of $id -> $actual"}
    if($id -like '*.Runtime' -or $id -in 'Core/Public/Aura.Core.Api','Foundation/Aura.Foundation'){
        if($xml.SelectNodes('//Reference').Count){throw "Direct external assembly in $id"}
    }
    foreach($ref in $xml.SelectNodes('//*[@Include] | //Import')){
        if("$($ref.Include) $($ref.Project)" -match '(^|[/\\])(tests|archive|Old)([/\\]|$)'){throw "Non-product input in $id"}
    }
}
$solution=Get-Content -LiteralPath 'AuraMods.sln' -Raw
$projects=[regex]::Matches($solution,'(?m)^Project\(.+?"src\\([^"]+)\.csproj"')
if($projects.Count -ne $graph.Count){throw 'Unexpected solution membership'}
foreach($m in $projects){if(!$graph.ContainsKey($m.Groups[1].Value.Replace('\','/'))){throw $m.Value}}
foreach($product in 'Terrias','AuraTools'){
    $spec=Get-Content -LiteralPath "src/Mods/$product/Package/Product.json" -Raw | ConvertFrom-Json
    foreach($r in $spec.resources){
        if(($r.source -notlike "src/resource/$product/*" -and $r.source -notlike "src/resource/Core/*" -and $r.source -notlike "src/resource/UnityProject/Assets/$product/*") -or $r.source -match '(^|/)\.\.(/|$)'){throw "Unexpected product input $($r.source)"}
    }
}

foreach($path in 'Directory.Build.props','tools/Build/Entry.targets'){
    $shared=[xml](Get-Content -LiteralPath $path -Raw)
    foreach($element in $shared.SelectNodes('//*[@Include] | //Import')){
        if("$($element.Include) $($element.Project)" -match '(^|[/\\])(tests|archive|Old)([/\\]|$)' -or $element.Name -eq 'ProjectReference'){
            throw "Unexpected include from $path $($element.OuterXml)"
        }
    }
}
$friends=@(Get-ChildItem 'src/tests' -Recurse -File -Filter 'Aura.*.Tests.csproj' | ForEach-Object BaseName)
foreach($assembly in 'src/Core/AssemblyInfo.cs','src/Core/Public/AssemblyInfo.cs'){
    foreach($row in Get-Content -LiteralPath $assembly){
        if($row -match 'InternalsVisibleTo\s*\(\s*"([^"]+)"'){
            $friend=$Matches[1]
            if($friend -eq 'Aura.Core' -and $assembly -like '*/Public/*'){continue}
            if($friend -notin $friends){throw "Unexpected friend assembly $friend in $assembly"}
        }
    }
}
