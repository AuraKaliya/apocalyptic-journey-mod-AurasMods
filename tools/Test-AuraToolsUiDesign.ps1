$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$tokens=Get-Content -Raw -LiteralPath (Join-Path $repo 'AuraToolsExp-Dev/Features/Settings/Components/ToolboxDesignTokens.cs')
$prototype=Get-Content -Raw -LiteralPath (Join-Path $repo 'docs/AuraToolsExp/toolbox-ui-iteration-prototype.html')
$mapping=@{Canvas='canvas';Surface='surface';SurfaceRaised='raised';Field='field';Control='control';Hover='hover';Pressed='pressed';BorderSubtle='line';BorderControl='border';Accent='gold';Focus='focus';Text='ink';Muted='secondary';Disabled='disabled';Danger='danger';Success='success'}
$colors=@{}
foreach($entry in $mapping.GetEnumerator()){
    $code=[regex]::Match($tokens,'\b'+$entry.Key+'\s*=\s*Hex\(0x([0-9a-f]{6})\)')
    $sample=[regex]::Match($prototype,'--'+$entry.Value+':#([0-9a-f]{6})')
    if(-not $code.Success -or -not $sample.Success -or $code.Groups[1].Value -ne $sample.Groups[1].Value){throw "Production/prototype token mismatch: $($entry.Key)"}
    $colors[$entry.Key]=$code.Groups[1].Value
}
function Luminance([string]$hex){
    $channels=@(0,2,4)|ForEach-Object{
        $v=[Convert]::ToInt32($hex.Substring($_,2),16)/255
        if($v -le .04045){$v/12.92}else{[Math]::Pow(($v+.055)/1.055,2.4)}
    }
    return .2126*$channels[0]+.7152*$channels[1]+.0722*$channels[2]
}
function Contrast([string]$a,[string]$b){
    $x=Luminance $colors[$a];$y=Luminance $colors[$b]
    return ([Math]::Max($x,$y)+.05)/([Math]::Min($x,$y)+.05)
}
foreach($surface in @('Canvas','Surface','SurfaceRaised','Control','Hover')){
    if((Contrast Text $surface) -lt 4.5){throw "Body text contrast failed on $surface"}
    if((Contrast BorderControl $surface) -lt 3){throw "Control boundary contrast failed on $surface"}
    if((Contrast Focus $surface) -lt 3){throw "Focus contrast failed on $surface"}
}
Write-Host "AuraTools design consistency passed: $($mapping.Count) shared prototype tokens, text/control/focus contrast on 5 surfaces."
