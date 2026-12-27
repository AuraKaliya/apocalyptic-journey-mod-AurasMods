#requires -Version 7.4
# Sample a deterministic fight on the packaged, Unity-independent player.
# Only buff writes and host pose selections are scripted. Core owns timing.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path -LiteralPath "$PSScriptRoot/../../..").Path
$bin="$repo/dist/Terrias/Runtime"
$relative='Terrias/Resources/Characters/Olimya/Skins/Invitation/Butterflies/Idle.bytes'
$path="$repo/dist/$relative"
$digest=(Get-FileHash -LiteralPath $path).Hash
if ($digest -ne (Get-FileHash -LiteralPath "$repo/src/resource/$relative").Hash) {
    throw 'Run the portrait test to package the current butterflies before making a video.'
}
$core=[Reflection.Assembly]::LoadFrom("$bin/Aura.Core.dll")
$media='Aura.Core.Presentation.Media'
$flags=[Reflection.BindingFlags]'Instance,Public,NonPublic'
$play=$core.GetType("$media.RoleBuffPlayback",$true)
$player=[Activator]::CreateInstance($play,$true)
$advance=$play.GetMethod('Advance',$flags)
$step=$play.GetMethod('Step',$flags)
$pose=$play.GetMethod('ShowPose',$flags)
$transition=$core.GetType("$media.RoleFrameTransition",$true)
$load=$transition.GetMethod('Load',[Reflection.BindingFlags]'Static,NonPublic')
$frames=$load.Invoke($null,@($path,$digest.ToLowerInvariant(),72,[Threading.CancellationToken]::None))
$draw=$transition.GetMethod('Draw',$flags)
$pixels=[byte[]]::new(384*384*4)
$last=''
$trace=for($i=0;$i -lt 720;$i++){
    # Input timeline in video frames. Positive to positive is not a new acquisition.
    $amount=if($i -lt 36 -or $i -ge 542){0}elseif($i -lt 300){150}else{36}
    $index=if($i -ge 215 -and $i -lt 266){72}
        elseif($i -ge 284 -and $i -lt 339){73}
        elseif($i -ge 358 -and $i -lt 407){74}
        elseif($i -ge 427 -and $i -lt 481){75}
        else{[int][Math]::Floor($i/5)%72}
    [void]$advance.Invoke($player,@([bool]($amount -gt 0),[double](1/60),1.12,.82))
    if($index -ge 72){[void]$pose.Invoke($player,@())}
    $sample=$step.Invoke($player,@(20))
    $key="$index/$sample/$amount"
    if($last -ceq $key){continue}
    $last=$key
    $hash=$null
    if($sample -and $index -lt 72){
        [void]$draw.Invoke($frames,@($index,$sample,$pixels))
        $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($pixels)).ToLowerInvariant()
    }
    [pscustomobject]@{frame=$i;pose=$index;step=$sample;amount=$amount;hash=$hash}
}
ConvertTo-Json -InputObject @($trace) -Compress
