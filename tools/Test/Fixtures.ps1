function Prepare-TestFixture($item,[string]$sandbox) {
    if(!$item.Fixture -or $item.Runner -in 'Manual','Special'){return}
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
