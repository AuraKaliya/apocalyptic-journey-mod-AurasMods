function Prepare-TestFixture($item,[string]$sandbox) {
    if(!$item.Fixture -or $item.Runner -in 'Manual','Special'){return}
    if($item.Fixture -eq 'BattleCorpus'){
        $hostData=Join-Path $root '开发参考资料/资源解包/27595138/导出/ExportedProject/Assets/DataConfigs'
        if(!(Test-Path -LiteralPath "$hostData/Data/Card/card.csv")){throw 'The 27595138 battle tables are required for this check.'}
        $corpus=foreach($source in @($hostData,"$root/src/resource/Terrias")){
            foreach($table in 'Card','Buff'){
                foreach($file in Get-ChildItem -LiteralPath "$source/Text/$table" -Filter '*.csv' -File){
                    $data=@{}
                    $dataFile=Join-Path $source "Data/$table/$($file.Name)"
                    if(Test-Path -LiteralPath $dataFile){
                        foreach($row in Import-Csv -LiteralPath $dataFile -Encoding utf8 | Select-Object -Skip 1){if($row.Id){$data[$row.Id.Trim('*')]=$row}}
                    }
                    foreach($row in Import-Csv -LiteralPath $file.FullName -Encoding utf8 | Select-Object -Skip 1){
                        if(!$row.Id){continue}
                        $id=$row.Id.Trim('*')
                        $prefix=if($source -eq $hostData){''}else{'Terrias_'}
                        [pscustomobject]@{Key="$prefix$($file.BaseName)_$id";Kind=$table;Name=$row.Name;Description=$row.Description
                            Applied=if($table -eq 'Buff' -and $data.ContainsKey($id)){$data[$id].ApplyScript}else{$null}
                            Limit=if($table -eq 'Buff' -and $data.ContainsKey($id)){$data[$id].UpperBound}else{$null}
                            Script=if($table -eq 'Card' -and $data.ContainsKey($id)){$data[$id].UseScript}else{$null}}
                    }
                }
            }
        }
        if($item.Runner -eq 'Careers'){
            $corpus | Where-Object Key -like 'Terrias_*' | ForEach-Object {
                $_.Key+"`t"+$_.Name+"`t"+($_.Script -replace '[\t\r\n]',' ')
            } | Set-Content -LiteralPath "$sandbox/Terrias.tsv" -Encoding utf8
        }else{
            ConvertTo-Json -InputObject @($corpus) -Depth 4 -Compress | Set-Content -LiteralPath "$sandbox/Corpus.json" -Encoding utf8
        }
        return
    }
    foreach($product in $item.Packages){
        Copy-Item -LiteralPath "$root/dist/$product" -Destination $sandbox -Recurse
    }
    if($item.Fixture -in 'Higher','Lifecycle'){
        foreach($product in $item.Packages){
            $part=Invoke-TestProcess $pwsh @('-NoProfile','-File',"$root/tools/Test/Lifecycle.ps1",$sandbox,$product,$GameManagedDir,$DotNet) $log $Timeout
            if($part.Code){throw "Lifecycle fixture failed $product"}
            $template="$sandbox/fixtures/$product"
            Copy-Item -LiteralPath "$template/CorePackage.json" -Destination "$sandbox/$product/CorePackage.json" -Force
            Copy-Item -LiteralPath "$template/$product.Runtime.dll" -Destination "$sandbox/$product/Runtime/$product.Runtime.dll" -Force
        }
        if($item.Fixture -eq 'Higher'){
            $higher=[IO.Directory]::CreateDirectory("$sandbox/Higher").FullName
            foreach($name in 'Aura.Core.Api','Aura.Foundation','Aura.Core'){
                Copy-Item -LiteralPath "$root/build/bin/$name/HostingVersionFixture/netstandard2.1/$name.dll" -Destination $higher
            }
        }
    }
    if($item.Fixture -in 'Providers','Atlas'){
        $builder=if($item.Fixture -eq 'Atlas'){'Atlas/Build-AtlasPackages.ps1'}else{'Providers/Build-ProviderPackages.ps1'}
        $result=Invoke-TestProcess $pwsh @('-NoProfile','-File',"src/tests/Fixtures/$builder",'-OutputRoot',$sandbox,
            '-Configuration',$Configuration,'-GameManagedDir',$GameManagedDir,'-DotNet',$DotNet) $log $Timeout
        if($result.Code){throw "Unable to prepare fixture $builder"}
    }
}
