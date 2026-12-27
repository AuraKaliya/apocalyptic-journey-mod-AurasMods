function Invoke-TestGit {
    $values = & git --no-optional-locks -c core.quotepath=false -c core.safecrlf=false @args
    if ($LASTEXITCODE) { throw "git $($args[0]) failed ($LASTEXITCODE)" }
    $values
}

function Get-ChangeSet([string]$Revision, $Previous) {
    $commit=Invoke-TestGit rev-parse --verify --end-of-options "$Revision^{commit}"
    $paths=@(Invoke-TestGit diff --name-only --no-renames $commit --)
    $paths+=@(Invoke-TestGit ls-files --others --exclude-standard)
    if ($null -ne $Previous) { $paths+=@($Previous.Keys) }
    $delta=[ordered]@{}
    foreach($path in ($paths | Sort-Object -Unique)) {
        if ([IO.Path]::IsPathRooted($path) -or $path -match '(^|/)\.\.(/|$)') { throw "Invalid baseline path $path" }
        $digest=if(Test-Path -LiteralPath $path -PathType Leaf){(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash}else{'absent'}
        if($null -eq $Previous -or $Previous[$path] -ne $digest){$delta[$path]=$digest}
    }
    [pscustomobject]@{base=$commit;files=$delta}
}

function Assert-TestCatalog($Catalog) {
    $names=@{}
    foreach($c in $Catalog) {
        if($names.ContainsKey($c.Name) -or !$c.Purpose -or !$c.Inputs.Count -or
           $c.Id -cnotmatch '^[a-zA-Z0-9]+(\.[a-zA-Z0-9-]+)+$' -or $c.Runner -notmatch '^[A-Za-z]+$') { throw "Invalid or duplicate test $($c.Id)" }
        $names[$c.Name]=$true
    }
}

function Select-TestCases {
    param($Catalog,[string[]]$Paths,[string[]]$Names,[string[]]$Extra,[string]$Scope,[string]$Product,
          [string]$Type,[switch]$ByChange,[switch]$Offline)
    Assert-TestCatalog $Catalog
    $unmatched=[Collections.Generic.List[string]]::new()
    $matched=@{}
    $resources=if($Paths.Count -and 'content-ownership' -in $Catalog.Name){Get-ResourceTestBindings}else{@{}}
    foreach ($path in $Paths) {
        foreach($c in $Catalog) {
            if ($c.Name -in $resources[$path]) {
                $matched[$c.Id]=@($matched[$c.Id]) + $path
                continue
            }
            foreach ($pattern in $c.Inputs) {
                if ($path -like $pattern) {
                    $matched[$c.Id]=@($matched[$c.Id]) + $path
                    break
                }
            }
        }
    }
    $known=@($Catalog.Id)+@($Catalog.Name)
    foreach($id in (@($Names)+@($Extra))) { if ($id -and $id -notin $known) {throw "Unknown test $id"} }
    $primary=@(foreach($c in $Catalog) {
        if ($ByChange -and !$matched.ContainsKey($c.Id)){continue}
        if ($Names -and $c.Name -notin $Names -and $c.Id -notin $Names){continue}
        if ($Scope -and $c.Id -ne $Scope -and !$c.Id.StartsWith("$Scope.",[StringComparison]::OrdinalIgnoreCase)){continue}
        if ($Product -and $c.Product -ne $Product){continue}
        if ($Type -and $c.Type -ne $Type){continue}
        if ($Offline -and ($c.Manual -or $c.Fixture -eq 'Editor')){continue}
        $c.Id
    })
    $picked=@(foreach($c in $Catalog) {
        $included=$c.Id -notin $primary
        if ($included -and $c.Name -notin $Extra -and $c.Id -notin $Extra){continue}
        $why=if ($included){'Supplement'}elseif($ByChange){'Changed'}elseif($Offline){'Offline'}else{'Filter'}
        $c | Select-Object *,@{n='Reason';e={$why}},@{n='Matches';e={@($matched[$c.Id] | Where-Object {$_})}}
    })
    $covered=@{}
    foreach($c in $picked){
        if($c.Manual){continue}
        foreach($path in $c.Matches){
            # Source files still need a consumer test. A structural pass alone must not
            # convert missing behavior coverage into a successful -Changed run.
            if ($c.Name -eq 'content-ownership' -and $path -match '^src/(Core|Foundation|Mods|resource/UnityProject/Assets)/.*\.cs$') {continue}
            $covered[$path]=$true
        }
    }
    foreach($path in $Paths){if(!$covered.ContainsKey($path)){$unmatched.Add($path)}}
    [pscustomobject]@{Selected=$picked;Unmatched=$unmatched.ToArray();PrimaryCount=$primary.Count}

}

# Compile direct consumers even when a contract check uses a test double.
function Get-ProductionTargets($Paths,$Items) {
    $targets=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $core='src/Core/Aura.Core.csproj'
    $products=@($Items | ForEach-Object {$_.Packages} | Sort-Object -Unique)
    foreach($p in $products){
        [void]$targets.Add($core)
        [void]$targets.Add("src/Mods/$p/Entry/$p.Entry.csproj")
        [void]$targets.Add("src/Mods/$p/$p.Runtime.csproj")
    }
    foreach($item in $Items){
        if($item.Name -eq 'unity-resources'){[void]$targets.Add($core)}
        # Presentation consumers need compiling, even when a service runner has no module argument.
        if($item.PSObject.Properties['Consumer'] -and $item.Consumer){
            [void]$targets.Add("src/Mods/$($item.Consumer)/$($item.Consumer).Runtime.csproj")
        }
        if($item.Module){ [void]$targets.Add("src/Mods/$($item.Module)/$($item.Module).Runtime.csproj") }
    }
    foreach($p in $Paths){
        if([IO.Path]::IsPathRooted($p) -or $p -match '(^|[\\/])\.\.([\\/]|$)'){throw "Invalid build path $p"}
        if($p -in 'Directory.Build.props','AuraMods.sln','tools/Build/Build.ps1'){
            $targets.Clear()
            [void]$targets.Add('AuraMods.sln')
            break
        }
        if($p -match '^src/Mods/(Terrias|AuraTools)/(Entry/)?.*\.(cs|csproj)$'){
            $product=$Matches[1]
            if($Matches[2]){[void]$targets.Add("src/Mods/$product/Entry/$product.Entry.csproj")}
            else{[void]$targets.Add("src/Mods/$product/$product.Runtime.csproj")}
        }
        if($p -match '^src/Core/.*\.(cs|csproj)$'){[void]$targets.Add($core)}
        if($p -match '^src/Foundation/.*\.(cs|csproj)$'){[void]$targets.Add('src/Foundation/Aura.Foundation.csproj')}
        if($p -eq 'src/Core/Hosting/ApiGeneration.cs' -or $p -like 'src/Core/Hosting/Bootstrap/*' -or $p -eq 'tools/Build/Entry.targets'){
            foreach($name in 'Terrias','AuraTools'){[void]$targets.Add("src/Mods/$name/Entry/$name.Entry.csproj")}
        }
        if($p -like 'src/Core/Public/*'){
            $ns=if(Test-Path -LiteralPath $p -PathType Leaf){
                $hit=Select-String -LiteralPath $p -Pattern '^\s*namespace\s+([\w.]+)' | Select-Object -First 1
                if($hit){$hit.Matches[0].Groups[1].Value}
            }
            foreach($name in 'Terrias','AuraTools'){
                if(!$ns -or (Get-ChildItem "src/Mods/$name" -Recurse -Filter '*.cs' | Select-String -SimpleMatch $ns -List | Select-Object -First 1)){
                    [void]$targets.Add("src/Mods/$name/$name.Runtime.csproj")
                }
            }
        }
    }
    $targets | Sort-Object
}
