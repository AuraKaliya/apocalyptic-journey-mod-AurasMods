#requires -Version 7.4
# Sample a deterministic fight on the packaged, Unity-independent player.
# Only buff writes and host pose selections are scripted. Core owns timing.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath "$PSScriptRoot/../../..").Path
$bin="$repo/dist/Terrias/Runtime"
$relative='Terrias/Resources/Characters/Loneer/Skins/Starlake/Clock.bytes'
$path="$repo/dist/$relative"
$digest=(Get-FileHash -LiteralPath $path).Hash
if ($digest -ne (Get-FileHash -LiteralPath "$repo/src/resource/$relative").Hash) {
    throw 'Run the portrait test to package the current clock before making a video.'
}
$api=[Reflection.Assembly]::LoadFrom("$bin/Aura.Core.Api.dll")
$core=[Reflection.Assembly]::LoadFrom("$bin/Aura.Core.dll")
$media='Aura.Core.Presentation.Media'
$flags=[Reflection.BindingFlags]'Instance,Public,NonPublic'
$levels=[Activator]::CreateInstance($api.GetType('Aura.Core.Api.Presentation.RoleBuffLevels',$true),@(12,3,12,0.60,18,0.90))
$play=$core.GetType("$media.RoleLevelPlayback",$true)
$player=[Activator]::CreateInstance($play,$flags,$null,@($levels,$true),$null)
$tick=$play.GetMethod('Tick',$flags)
$observe=$play.GetMethod('Observe',$flags)
$step=$play.GetProperty('Step',$flags)
$transition=$core.GetType("$media.RoleFrameTransition",$true)
$load=$transition.GetMethod('Load',[Reflection.BindingFlags]'Static,NonPublic')
$frames=$load.Invoke($null,@($path,$digest.ToLowerInvariant(),76,[Threading.CancellationToken]::None))
$draw=$transition.GetMethod('Draw',$flags)
$pixels=[byte[]]::new(384*384*4)
$buff=[object]::new()
$level=12
$last=''
$trace=foreach ($f in 0..719) {
    if (($f -ge 90 -and $f -le 354 -and ($f-90)%24 -eq 0) -or $f -in 446,551,618) {
        $level--
        [void]$observe.Invoke($player,@($buff,$level))
        if ($level -eq 0) {
            $level=11
            [void]$observe.Invoke($player,@($buff,$level))
        }
    }
    [void]$tick.Invoke($player,@($buff,$level,$false,(1.0/60),.18))
    $sample=$step.GetValue($player)
    $pose=[int][Math]::Floor($f/5)%72
    if ($f -ge 420 -and $f -lt 660) { $pose=72+[int][Math]::Floor(($f-420)/60) }
    if ($f -ge 359 -and $f -lt 378) { $pose=75 }
    if ("$pose/$sample/$level" -ne $last) {
        [void]$draw.Invoke($frames,@($pose,$sample,$pixels))
        $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($pixels)).ToLowerInvariant()
        [pscustomobject]@{ frame=$f; pose=$pose; step=$sample; level=$level; hash=$hash }
        $last="$pose/$sample/$level"
    }
}
$trace | ConvertTo-Json -Compress
