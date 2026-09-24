param(
    [string]$Configuration = "Release",
    [string]$ManagedPath = "",
    [switch]$SkipProductBuild
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
Import-Module (Join-Path $repoRoot "tools\modules\SharedConsumerManifest.psm1") -Force
if ([string]::IsNullOrWhiteSpace($ManagedPath)) {
    $ManagedPath = Join-Path $repoRoot "Managed"
}

$testProject = Join-Path $repoRoot "AuraDirectorDetour.Tests\AuraDirectorDetour.Tests.csproj"
$buildArguments=@()
if($SkipProductBuild){$buildArguments+='/p:BuildProjectReferences=false'}
dotnet build $testProject -c $Configuration "/p:ManagedPath=$ManagedPath" /v:minimal @buildArguments
if ($LASTEXITCODE -ne 0) {
    throw "AuraDirector detour test build failed."
}

$testExe = Join-Path $repoRoot "AuraDirectorDetour.Tests\bin\$Configuration\net472\AuraDirectorDetour.Tests.exe"
& $testExe $ManagedPath
if ($LASTEXITCODE -ne 0) {
    throw "AuraDirector detour behavior tests failed."
}

[xml]$terriasProject = Get-Content -Raw -LiteralPath (Join-Path $repoRoot "Terrias-Dev\Terrias.Dll.csproj")
$projectReferences = @($terriasProject.Project.ItemGroup.ProjectReference | ForEach-Object { [string]$_.Include })
if ($projectReferences -notcontains "..\AuraDirectorDetour-Dev\Aura.Director.DetourBackend.csproj") {
    throw "Terrias must reference the optional AuraDirector detour backend project."
}

$products=@(Get-SharedConsumers -RepoRoot $repoRoot -Classification product -DefaultOnly)
foreach($product in $products){
    $artifacts=@(Get-SharedConsumerPackageArtifacts $repoRoot $product $Configuration)
    $director=@($artifacts|Where-Object {$_.Target -like '*/Aura.Director.DetourBackend.dll'})
    if(($product.id -eq 'Terrias' -and $director.Count -ne 1) -or ($product.id -ne 'Terrias' -and $director.Count -ne 0)){
        throw "Director backend ownership is invalid: $($product.id)"
    }
    if($product.id -eq 'Terrias'){
        foreach($binary in @('0Harmony.dll','Aura.Director.DetourBackend.dll')){
            $required=@($artifacts|Where-Object {$_.Target -like "*/$binary"})
            if($required.Count -ne 1 -or -not(Test-Path -LiteralPath $required[0].Source -PathType Leaf)){throw "Director build dependency missing: $binary"}
        }
    }
}
Write-Host "AuraDirector behavior and declared artifact ownership passed; final package bytes are checked after publication."
