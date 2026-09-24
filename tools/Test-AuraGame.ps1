param(
    [Parameter(Mandatory)][string]$GameDataDirectory,
    [ValidateSet('all','toolbox','workshop','archive','skins')][string]$Scenario='all',
    [string]$OutputDirectory='',
    [string]$Configuration='Release',
    [string]$FixtureRoot=''
)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$gameData=(Resolve-Path -LiteralPath $GameDataDirectory).Path.TrimEnd('\','/')
$gameRoot=Split-Path -Parent $gameData
$exeName="Witch's Apocalyptic Journey.exe"
if(-not(Test-Path -LiteralPath (Join-Path $gameRoot $exeName))){throw 'Game executable is missing.'}
if(@(Get-Process -Name "Witch's Apocalyptic Journey" -ErrorAction SilentlyContinue).Count){throw 'Exit the running game before isolated acceptance.'}
foreach($file in @('Witch.dll','Witch.Core.dll','AllScripts.dll','Unity.TextMeshPro.dll')){
    if((Get-FileHash -LiteralPath (Join-Path $repo "Managed/$file")).Hash -ne (Get-FileHash -LiteralPath (Join-Path $gameData "Managed/$file")).Hash){throw "Host/reference mismatch: $file. Refresh and review the Managed snapshot before testing."}
}
& (Join-Path $PSScriptRoot 'Test-SharedDllPackaging.ps1') -Configuration $Configuration
$manifest=Get-Content -LiteralPath (Join-Path $repo "artifacts/shared-release/$Configuration/shared-package-manifest.json") -Raw|ConvertFrom-Json
$catalog=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'game-acceptance-scenarios.json') -Raw|ConvertFrom-Json
$selected=@($catalog.scenarios|Where-Object {$Scenario -eq 'all' -or $_.id -eq $Scenario})
if([string]::IsNullOrWhiteSpace($OutputDirectory)){$OutputDirectory=Join-Path $repo ('output/game-acceptance/'+(Get-Date -Format 'yyyyMMdd-HHmmss'))}
$output=[IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($output)|Out-Null
Import-Module (Join-Path $PSScriptRoot 'modules/AuraGameAcceptance.psm1') -Force
$registryPath="HKCU:/Software/MeowAlive/Witch's Apocalyptic Journey"
$registry=@{}
if(Test-Path -LiteralPath $registryPath){
    $key=Get-Item -LiteralPath $registryPath
    foreach($name in $key.GetValueNames()){$registry[$name]=@{value=$key.GetValue($name);kind=$key.GetValueKind($name)}}
}
if([string]::IsNullOrWhiteSpace($FixtureRoot)){$FixtureRoot=Join-Path ([IO.Path]::GetPathRoot($gameData)) 'AuraAcceptance'}
$FixtureRoot=[IO.Path]::GetFullPath($FixtureRoot)
$results=New-Object 'System.Collections.Generic.List[object]'
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class AuraAcceptanceHardLink {
    [DllImport("Kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    public static extern bool CreateHardLink(string target, string source, IntPtr reserved);
}
'@
function Copy-NativeFile([string]$Source,[string]$Target){
    if([IO.Path]::GetPathRoot($Source) -eq [IO.Path]::GetPathRoot($Target)){
        if(-not [AuraAcceptanceHardLink]::CreateHardLink(('\\?\'+[IO.Path]::GetFullPath($Target)),('\\?\'+[IO.Path]::GetFullPath($Source)),[IntPtr]::Zero)){
            throw "Native fixture link failed ($([Runtime.InteropServices.Marshal]::GetLastWin32Error())): $Source -> $Target"
        }
    }else{Copy-Item -LiteralPath $Source -Destination $Target}
}
function Copy-NativeTree([string]$Source,[string]$Target){
    [IO.Directory]::CreateDirectory($Target)|Out-Null
    foreach($entry in Get-ChildItem -LiteralPath $Source -Force){
        if(($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw "Unsupported native reparse point: $($entry.FullName)"}
        $next=Join-Path $Target $entry.Name
        if($entry.PSIsContainer){Copy-NativeTree $entry.FullName $next}
        else{Copy-NativeFile $entry.FullName $next}
    }
}
foreach($case in $selected){
    $caseRoot=Join-Path $output $case.id
    if(Test-Path -LiteralPath $caseRoot){throw "Evidence directory already exists: $caseRoot"}
    [IO.Directory]::CreateDirectory($caseRoot)|Out-Null
    $fixture=Join-Path $FixtureRoot ([Guid]::NewGuid().ToString('N').Substring(0,12))
    if(Test-Path -LiteralPath $fixture){throw 'Fixture identity collision.'}
    $fixtureData=Join-Path $fixture (Split-Path -Leaf $gameData)
    [IO.Directory]::CreateDirectory($fixtureData)|Out-Null
    $mapping=[ordered]@{reportDirectory=$caseRoot;gameData=$fixtureData}
    $mapping|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $fixture 'acceptance-fixture.json') -Encoding UTF8
    $mapping|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $caseRoot 'fixture.json') -Encoding UTF8
    $entry=[ordered]@{id=$case.id;why=$case.why;status='running';output=$caseRoot;fixture=$fixture;message=''};$process=$null
    try{
        foreach($file in Get-ChildItem -LiteralPath $gameRoot -File|Where-Object {$_.Extension -in @('.exe','.dll')}){
            Copy-NativeFile $file.FullName (Join-Path $fixture $file.Name)
        }
        [IO.File]::WriteAllText((Join-Path $fixture 'steam_appid.txt'),'3709430')
        foreach($name in @('MonoBleedingEdge','D3D12')){if(Test-Path -LiteralPath (Join-Path $gameRoot $name)){Copy-NativeTree (Join-Path $gameRoot $name) (Join-Path $fixture $name)}}
        foreach($native in Get-ChildItem -LiteralPath $gameData -Force|Where-Object {$_.Name -notin @('Mods','ModsData')}){
            $target=Join-Path $fixtureData $native.Name
            if($native.PSIsContainer){Copy-NativeTree $native.FullName $target}else{Copy-NativeFile $native.FullName $target}
        }
        $mods=Join-Path $fixtureData 'Mods';[IO.Directory]::CreateDirectory($mods)|Out-Null
        foreach($product in $manifest.consumers){
            foreach($file in $product.files){
                $source=Join-Path $repo $file.target
                if((Get-FileHash -LiteralPath $source).Hash -ne $file.sha256){throw "Published input changed: $($file.target)"}
                $target=[IO.Path]::GetFullPath((Join-Path $mods $file.target))
                if(-not $target.StartsWith($mods+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Package path escaped the fixture.'}
                [IO.Directory]::CreateDirectory((Split-Path -Parent $target))|Out-Null
                Copy-Item -LiteralPath $source -Destination $target
                if((Get-FileHash -LiteralPath $target).Hash -ne $file.sha256){throw 'Fixture package hash mismatch.'}
            }
        }
        & dotnet build (Join-Path $repo $case.project) -c $Configuration /v:quiet
        if($LASTEXITCODE -ne 0){throw 'Native probe compilation failed.'}
        $probe=Join-Path $mods ('Acceptance-'+$case.id);[IO.Directory]::CreateDirectory((Join-Path $probe 'Scripts'))|Out-Null
        [ordered]@{ModName=('AuraAcceptance-'+$case.id);ModVersion='0.0.1';ModAuthor='Local acceptance';ModDescription=$case.why;IconPath='';Enabled=$true;Dependencies=@('AuraToolsExp.Aura');MustSame=$false}|
            ConvertTo-Json|Set-Content -LiteralPath (Join-Path $probe 'ModConfig.json') -Encoding UTF8
        $dll=Join-Path (Split-Path -Parent (Join-Path $repo $case.project)) "bin/$Configuration/net472/$($case.assembly).dll"
        Copy-Item -LiteralPath $dll -Destination (Join-Path $probe 'Scripts/Entry.dll')
        $arguments=@('-screen-fullscreen','0','-screen-width','1600','-screen-height','900','-force-d3d11',("-"+$case.argument+'='+$caseRoot),'-logFile',(Join-Path $caseRoot 'player.log'))
        $process=Start-Process -FilePath (Join-Path $fixture $exeName) -ArgumentList (($arguments|ForEach-Object{'"'+$_+'"'}) -join ' ') -WorkingDirectory $fixture -WindowStyle Hidden -PassThru
        Write-Host "Game scenario $($case.id): pid=$($process.Id), evidence=$caseRoot"
        $deadline=[DateTime]::UtcNow.AddSeconds($case.timeoutSeconds)
        while(-not $process.WaitForExit(1000)){if([DateTime]::UtcNow -ge $deadline){throw 'Game scenario timed out.'}}
        $report=Get-Content -LiteralPath (Join-Path $caseRoot 'report.json') -Raw|ConvertFrom-Json
        $environment=Get-Content -LiteralPath (Join-Path $caseRoot 'environment-final.json') -Raw|ConvertFrom-Json
        $initialEnvironment=Get-Content -LiteralPath (Join-Path $caseRoot 'environment.json') -Raw|ConvertFrom-Json
        if((Get-AuraAcceptanceProfileDigest $initialEnvironment.originalProfile) -ne $initialEnvironment.originalDigest){throw 'User profile changed by the end of the game process.'}
        Assert-AuraGameProbeReport $case.id $report
        if($process.ExitCode -ne 0){throw 'Game process exited unsuccessfully.'}
        if(-not $environment.isolated -or -not $environment.userProfileUnchanged -or @($environment.unhandledExceptions).Count){throw 'Isolation or unhandled-exception gate failed.'}
        foreach($product in $manifest.consumers){
            $loaded=@($environment.products|Where-Object id -eq $product.id)
            $expected=($product.files|Where-Object kind -eq 'entry').sha256
            if($loaded.Count -ne 1 -or -not $loaded[0].ready -or $loaded[0].sha256 -ne $expected -or
                -not $loaded[0].path.StartsWith($fixtureData+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){
                throw "Product was not initialized from the published fixture: $($product.id)"
            }
        }
        foreach($runtime in @($manifest.consumers.files|Where-Object {$_.kind -in @('shared','runtime')}|Group-Object {Split-Path -Leaf $_.target})){
            $name=[IO.Path]::GetFileNameWithoutExtension($runtime.Name)
            $loaded=@($environment.runtimes|Where-Object name -eq $name)
            if($loaded.Count -ne 1 -or $loaded[0].sha256 -ne $runtime.Group[0].sha256 -or
                -not $loaded[0].path.StartsWith($fixtureData+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){
                throw "Runtime was not loaded from the published fixture: $name"
            }
        }
        $entry.status='passed'
    }catch{$entry.status='failed';$entry.message=$_.Exception.Message
        ($_|Out-String)+$_.ScriptStackTrace|Set-Content -LiteralPath (Join-Path $caseRoot 'harness-error.txt')
        Write-Warning "$($case.id): $($entry.message)"}
    finally{
        if($process -and -not $process.HasExited){$process.Kill();$process.WaitForExit()}
        # Unity persists window dimensions in PlayerPrefs even for an isolated data directory.
        # Restore the exact captured values after our owned process exits.
        if(Test-Path -LiteralPath $registryPath){
            $key=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("Software\\MeowAlive\\Witch's Apocalyptic Journey",$true)
            foreach($name in $key.GetValueNames()){if(-not $registry.ContainsKey($name)){$key.DeleteValue($name)}}
            foreach($name in $registry.Keys){$key.SetValue($name,$registry[$name].value,$registry[$name].kind)}
            $key.Close()
        }
        $results.Add([pscustomobject]$entry)
        [ordered]@{schemaVersion=1;scenarios=$results.ToArray();success=@($results|Where-Object status -ne 'passed').Count -eq 0}|
            ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $output 'report.json') -Encoding UTF8
    }
}
if(@($results|Where-Object status -ne 'passed').Count){throw "Game acceptance failed: $output"}
Write-Host "All selected real-game scenarios passed: $output"
