# Input is an external capture. Report comparable samples without guessing an acceptance threshold.
function Measure-FrameCapture([string]$Path) {
    $source=(Resolve-Path -LiteralPath $Path).ProviderPath
    $digest=(Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
    $groups=[ordered]@{}
    $number=1
    Import-Csv -LiteralPath $source -Encoding utf8 | ForEach-Object {
        $number++
        $scene=$_.Scene
        $phase=$_.Phase
        $setup=$_.Setup
        $ms=0.0
        if([string]::IsNullOrWhiteSpace($scene) -or $scene.Contains('|') -or
            $phase -notin 'Cold','Warm' -or $setup -notin 'Native','Terrias','AuraTools','Both' -or
            ![double]::TryParse($_.FrameMs,[Globalization.NumberStyles]::Float,[Globalization.CultureInfo]::InvariantCulture,[ref]$ms) -or
            ![double]::IsFinite($ms) -or $ms -le 0) {throw "Invalid frame sample at row $number"}
        $key="$scene|$phase|$setup"
        if(!$groups.Contains($key)){$groups[$key]=[Collections.Generic.List[double]]::new()}
        $groups[$key].Add($ms)
    }
    if(!$groups.Count){throw 'Empty frame capture'}
    if($digest -ne (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash){throw 'Frame capture changed while reading'}
    $summary=[ordered]@{}
    foreach($key in $groups.Keys){
        $scene,$phase,$setup=$key.Split('|')
        $values=$groups[$key]
        $values.Sort()
        $summary[$key]=[pscustomobject]@{
            Scene=$scene;Phase=$phase;Setup=$setup;Count=$values.Count
            MedianMs=($values[[int][Math]::Floor(($values.Count-1)/2)]+$values[[int][Math]::Floor($values.Count/2)])/2
            P95Ms=$values[[int][Math]::Ceiling($values.Count*0.95)-1]
            MaxMs=$values[$values.Count-1];P95DeltaFromNativeMs=$null
        }
    }
    foreach($row in $summary.Values){
        $base=$summary["$($row.Scene)|$($row.Phase)|Native"]
        if($base){$row.P95DeltaFromNativeMs=$row.P95Ms-$base.P95Ms}
    }
    [pscustomobject]@{Source=$source;Sha256=$digest;Samples=@($summary.Values)}
}
