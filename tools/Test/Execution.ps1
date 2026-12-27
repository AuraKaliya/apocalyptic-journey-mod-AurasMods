function Invoke-TestProcess {
    param([string]$Executable,[string[]]$Arguments,[string]$Log,[int]$Seconds)
    $options=[Diagnostics.ProcessStartInfo]::new($Executable)
    $options.UseShellExecute=$false
    $options.CreateNoWindow=$true
    $options.WorkingDirectory=$root
    $options.RedirectStandardOutput=$true
    $options.RedirectStandardError=$true
    foreach($arg in $Arguments){$options.ArgumentList.Add($arg)}
    $child=[Diagnostics.Process]::Start($options)
    try {
        $stdout=$child.StandardOutput.ReadToEndAsync()
        $stderr=$child.StandardError.ReadToEndAsync()
        $expired=!$child.WaitForExit($Seconds*1000)
        if($expired){$child.Kill($true);$child.WaitForExit()}
        $out=$stdout.GetAwaiter().GetResult()
        $err=$stderr.GetAwaiter().GetResult()
        [IO.File]::AppendAllText($Log, $out+$err)
        if($expired){throw "Timeout after $Seconds seconds"}
        [pscustomobject]@{Code=$child.ExitCode;Output=$out}
    } finally {
        if (!$child.HasExited){$child.Kill($true)}
        $child.Dispose()
    }
}

function Assert-TestResult($Result,[string]$Step,[int]$Expected=0) {
    if($Result.Code -ne $Expected){throw "$Step exited $($Result.Code), expected $Expected"}
    if($Expected -eq 0 -and ($Result.Output.TrimStart([char]0xfeff) -split '\r?\n') -cnotcontains "PASS $Step"){
        throw "Missing PASS $Step"
    }
}

function Assert-TestDirectory([string]$Parent,[string]$Path,[string]$Token) {
    $resolved=(Resolve-Path -LiteralPath $Path).ProviderPath
    $expected=[IO.Path]::Combine($Parent,$Token)
    if($Token -cnotmatch '^[0-9a-f]{12}$' -or $resolved -cne $expected -or $resolved -cne $Path){throw "Unexpected test directory $Path"}
    $node=Get-Item -LiteralPath $resolved -Force
    while($node){
        if($node.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Linked test path $node"}
        $node=$node.Parent
    }
    if(Get-ChildItem -LiteralPath $resolved -Recurse -Force -Attributes ReparsePoint | Select-Object -First 1){throw "Linked item in $Path"}
    $resolved
}

function Remove-TestRun([string]$Parent,[string]$Path,[string]$Token) {
    $cleanupDir=Assert-TestDirectory $Parent $Path $Token
    Add-Type -AssemblyName Microsoft.VisualBasic
    [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory($cleanupDir,'OnlyErrorDialogs','SendToRecycleBin','ThrowException')
    if(Test-Path -LiteralPath $cleanupDir){throw "Cleanup failed $cleanupDir"}
}

function Get-RunnerProject([string]$Runner) {
    if($Runner -eq 'Foundation'){return 'src/tests/Foundation/Aura.Foundation.Tests.csproj'}
    if($Runner -eq 'Careers'){return 'src/tests/Terrias/Careers/Aura.Careers.Tests.csproj'}
    "src/tests/Infrastructure/$Runner/Aura.$Runner.Tests.csproj"
}

function Build-TestProject([string]$Project,[string]$Config=$Configuration,[string[]]$Properties=@()) {
    $arguments=@('build',$Project,'-c',$Config,'--source',"$root/build/.nuget/local-feed",'--disable-build-servers','--nologo',
        '-p:NuGetAudit=false',"-p:GameManagedDir=$GameManagedDir")+$Properties
    $result=Invoke-TestProcess $DotNet $arguments $buildLog $Timeout
    if($result.Code){throw "Build failed $Project ($($result.Code)), see $buildLog"}
}

function Get-SharedBinaries {
    $shared=@{}
    foreach($name in 'Aura.Foundation','Aura.Core.Api','Aura.Core') {
        $shared[$name]=(Get-FileHash -LiteralPath "$root/build/bin/$name/$Configuration/netstandard2.1/$name.dll").Hash
    }
    $shared
}

function Assert-SharedBinaries($Shared,[string]$Runtime) {
    foreach($name in $Shared.Keys){
        if((Get-FileHash -LiteralPath "$Runtime/$name.dll").Hash -ne $Shared[$name]){
            throw "Shared assembly changed during build: $name in $Runtime"
        }
    }
}

function Get-RunnerProjects($Items) {
    @($Items | Where-Object {$_.Runner -notin 'Special','Manual'} | ForEach-Object {Get-RunnerProject $_.Runner} | Sort-Object -Unique)
}

function Prepare-TestInputs($Items) {
    $products=@($Items | ForEach-Object {$_.Packages} | Sort-Object -Unique)
    $projects=@(Get-RunnerProjects $Items)
    foreach($project in $targets){ Build-TestProject $project }
    foreach($project in $projects){ Build-TestProject $project }
    if($products.Count){
        # Finish all shared compilation before freezing either package.
        $shared=Get-SharedBinaries
        foreach($name in $products) {
            $a=@('-NoProfile','-File','tools/Packaging/Pack-Mod.ps1','-Product',$name,'-Configuration',$Configuration,
                '-DotNet',$DotNet,'-GameManagedDir',$GameManagedDir)
            $result=Invoke-TestProcess $pwsh $a $buildLog $Timeout
            if($result.Code){throw "Package failed $name, see $buildLog"}
        }
    }
    foreach($name in $products) {
        Assert-SharedBinaries $shared "$root/dist/$name/Runtime"
    }
    if($Items.Fixture -contains 'Higher'){
        $v=[Reflection.AssemblyName]::GetAssemblyName("$root/dist/Terrias/Runtime/Aura.Core.dll").Version
        $higherVersion=[Version]::new($v.Major,$v.Minor,$v.Build+1)
        Build-TestProject 'src/Core/Aura.Core.csproj' 'HostingVersionFixture' @("-p:AssemblyVersion=$higherVersion.0","-p:FileVersion=$higherVersion.0","-p:Version=$higherVersion")
    }
}

function Invoke-CaseStep([string]$Step,[string]$Directory,[int]$Expected=0) {
    $arguments=@($assembly,$Step,$Directory)
    if($item.Name -in 'initial-roster','spirit-bag','spirit-warehouse','familiar-house','records','solar-preparation','endless-abyss'){$arguments+=$root}
    if($item.Module){$arguments+="$root/build/bin/$($item.Module).Runtime/$Configuration/netstandard2.1/$($item.Module).Runtime.dll"}
    if($item.Runner -eq 'Networking'){$arguments+="$root/dist/Terrias"}
    if($item.Runner -eq 'Careers'){$arguments+=$root}
    if($Mono.EndsWith('.ps1')) {
        $result=Invoke-TestProcess $pwsh (@('-NoProfile','-File',$Mono)+$arguments) $log $Timeout
    } else {
        $result=Invoke-TestProcess $Mono $arguments $log $Timeout
    }
    Assert-TestResult $result $Step $Expected
}

function Invoke-TestSteps($item,[string]$sandbox,[string]$log) {
    if($item.Name -eq 'unity-studio'){
        $assembly="$root/build/bin/Aura.$($item.Runner).Tests/$Configuration/netstandard2.1/Aura.$($item.Runner).Tests.dll"
        $saved=$env:AURA_STUDIO_GALLERY
        try {
            $env:AURA_STUDIO_GALLERY='1'
            Invoke-CaseStep card-studio $sandbox
            $fixture=Join-Path $sandbox 'setting-views'
            New-Item -ItemType Directory -Path $fixture -Force | Out-Null
            Invoke-CaseStep settings $fixture
        } finally { $env:AURA_STUDIO_GALLERY=$saved }
    }
    if($item.Runner -eq 'Special' -or $item.Name -in 'unity-studio','tactical-agent'){
        $parameters=@('-NoProfile','-File',"$root/tools/Test/Special.ps1",$item.Name,$sandbox,$GameManagedDir,$DotNet)
        if($item.Name -in 'unity-resources','unity-studio','tactical-agent'){$parameters+=@('-Configuration',$Configuration)}
        if($item.Fixture -eq 'Editor' -and $DesktopSession){$parameters+='-DesktopSession'}
        if($item.Name -eq 'experience' -and $InstalledMods){$parameters+=@('-InstalledMods',$InstalledMods)}
        $result=Invoke-TestProcess $pwsh $parameters $log $Timeout
        Assert-TestResult $result $item.Name
        return
    }
    $assembly="$root/build/bin/Aura.$($item.Runner).Tests/$Configuration/netstandard2.1/Aura.$($item.Runner).Tests.dll"
    switch ($item.Name) {
        recovery {Invoke-CaseStep interrupt $sandbox 73;Invoke-CaseStep recover $sandbox}
        'native-latched' {Invoke-CaseStep native-latched $sandbox; Invoke-CaseStep native-reopened $sandbox}
        'inventory-recovery' {Invoke-CaseStep inventory-interrupt $sandbox 86;Invoke-CaseStep inventory-reopen $sandbox}
        'rewards-recovery' {Invoke-CaseStep rewards-interrupt $sandbox;Invoke-CaseStep rewards-reopen $sandbox}
        'workshop-install' {
            Invoke-CaseStep workshop-install "$sandbox/install"
            foreach($suffix in '','-new'){
                Invoke-CaseStep "workshop-before$suffix" "$sandbox/reopen$suffix" 86
                Invoke-CaseStep "workshop-reopen$suffix" "$sandbox/reopen$suffix"
            }
        }
        default {Invoke-CaseStep $item.Name $sandbox}
    }
}
