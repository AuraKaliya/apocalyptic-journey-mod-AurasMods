[CmdletBinding()]
param([switch]$Package,[switch]$Crown,[switch]$DesktopSession,[string]$Unity='D:/Unity/6000.0.46f1/Editor/Unity.exe')
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").ProviderPath
$source="$root/src/resource/UnityProject"
$project="$root/build/Cinematics/SkillPlayer"
$report=if($Crown){"$root/build/reports/SkillCinematics/CrownGame/Unity"}else{"$root/build/reports/SkillCinematics/ReleaseSkills/Unity"}
$env:TEMP=$env:TMP=[IO.Directory]::CreateDirectory("$root/build/.tmp").FullName
$version=((Get-Content "$source/ProjectSettings/ProjectVersion.txt" -First 1) -split ': ')[1]
if(!(Get-Item $Unity).VersionInfo.ProductVersion.StartsWith($version)){throw "Expected Unity $version"}
foreach($dir in "$project/Assets/Editor","$project/Packages","$project/ProjectSettings",$report){[IO.Directory]::CreateDirectory($dir)|Out-Null}
$manifest=Get-Content "$source/Packages/manifest.json" -Raw|ConvertFrom-Json -AsHashtable
$manifest.dependencies['com.unity.modules.video']='1.0.0'
$manifest|ConvertTo-Json -Depth 4|Set-Content "$project/Packages/manifest.json" -Encoding utf8NoBOM
Copy-Item -LiteralPath "$source/ProjectSettings/ProjectVersion.txt" -Destination "$project/ProjectSettings/ProjectVersion.txt" -Force
Copy-Item -LiteralPath "$PSScriptRoot/SkillPlayerCheck.cs" -Destination "$project/Assets/Editor/SkillPlayerCheck.cs" -Force
$log="$report/Unity-$(Get-Date -Format 'yyyyMMdd-HHmmssfff').log"
$arguments='-batchmode -force-d3d11 -buildTarget Win64 -projectPath "'+$project+'" -executeMethod SkillPlayerCheck.Run -logFile "'+$log+'"'
if($Package){$arguments+=' -skillPackage'}
if($Crown){$arguments+=' -crownFilm'}
Write-Output $log
$exitCode=0
if($DesktopSession){
    # Desktop Unity can use the current user's redirected preferences, as in Build-Gui.ps1.
    $windows=(New-Object -ComObject Shell.Application).Windows()
    $desktop=$windows|Where-Object {$_.FullName -like '*\explorer.exe'}|Select-Object -First 1
    if(!$desktop){$hwnd=0;$desktop=$windows.FindWindowSW(0,0,8,[ref]$hwnd,1)}
    if(!$desktop){throw 'A desktop is required for -DesktopSession'}
    $desktop.Document.Application.ShellExecute((Get-Item $Unity).FullName,$arguments,$root,'open',0)
    $until=(Get-Date).AddMinutes(5)
    do{
        Start-Sleep -Milliseconds 700
        if((Get-Date) -gt $until){throw "Unity still active. Inspect $log"}
        $tail=if(Test-Path -LiteralPath $log){(Get-Content $log -Tail 12) -join [Environment]::NewLine}
    }until($tail -match 'Cleanup mono|MemoryLeaks|Aborting batchmode|Scripts have compiler errors|Fatal Error')
}else{
    $process=Start-Process -FilePath $Unity -ArgumentList $arguments -WindowStyle Hidden -WorkingDirectory $root -PassThru
    if(!$process.WaitForExit(300000)){throw "Unity still active. Inspect $log"}
    $exitCode=$process.ExitCode
}
$summary=Select-String -LiteralPath $log -Pattern '\[RoleFilm\]|Exception:|error CS|Aborting batchmode|Fatal Error|rebuild loop'
$summary.Line|Select-Object -Last 20
if($exitCode -ne 0 -or !($summary.Line -match '\[RoleFilm\] PASS') -or $summary.Line -match 'Exception:|error CS|rebuild loop'){throw "Check Unity output in $log"}
