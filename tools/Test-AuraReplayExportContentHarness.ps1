param([string]$FfmpegExecutable='', [string]$FfprobeExecutable='')
$ErrorActionPreference='Stop'
if(-not $FfmpegExecutable){$FfmpegExecutable=(Get-Command ffmpeg -ErrorAction Stop).Source}
if(-not $FfprobeExecutable){$FfprobeExecutable=Join-Path (Split-Path -Parent $FfmpegExecutable) 'ffprobe.exe'}
$repo=Split-Path -Parent $PSScriptRoot
$root=Join-Path $repo ('output/replay-content-harness/'+[Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($root)|Out-Null
$wave=Join-Path $root 'measured-source.wav'
$samples=44100; $nonzero=0
$writer=[IO.BinaryWriter]::new([IO.File]::Create($wave))
try{
    $writer.Write([Text.Encoding]::ASCII.GetBytes('RIFF'));$writer.Write([int](36+2*$samples))
    $writer.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt '));$writer.Write([int]16)
    $writer.Write([int16]1);$writer.Write([int16]1);$writer.Write([int]44100)
    $writer.Write([int]88200);$writer.Write([int16]2);$writer.Write([int16]16)
    $writer.Write([Text.Encoding]::ASCII.GetBytes('data'));$writer.Write([int](2*$samples))
    for($i=0;$i -lt $samples;$i++){
        $sample=[int16](12000*[Math]::Sin(2*[Math]::PI*440*$i/44100))
        $writer.Write($sample);if($sample -ne 0){$nonzero++}
    }
}finally{$writer.Dispose()}
function Fixture([string]$Name,[bool]$Silent){
    $directory=Join-Path $root $Name;[IO.Directory]::CreateDirectory($directory)|Out-Null
    $video=Join-Path $directory 'replay.mp4'
    $audioArguments=if($Silent){@('-f','lavfi','-i','anullsrc=r=44100:cl=mono')}else{@('-i',$wave)}
    & $FfmpegExecutable -hide_banner -loglevel error -nostdin -y -f lavfi -i 'testsrc2=size=128x72:rate=10' @audioArguments -t 1 -c:v libx264 -pix_fmt yuv420p -c:a aac $video 2>&1|Out-Null
    if($LASTEXITCODE -ne 0){throw 'Media fixture encoding failed.'}
    $report=@{details=@{audioEvidence=@{expectedAudible=$true;sourceNonzeroSampleCount=$nonzero};videoJob=@{OutputSha256=(Get-FileHash -LiteralPath $video).Hash}}}
    $report|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $directory 'report.json') -Encoding UTF8
    return $directory
}
function Verify([string]$Directory,[string]$ExpectedError=''){
    $failure=''
    try{& (Join-Path $PSScriptRoot 'Test-AuraReplayExportContent.ps1') -EvidenceDirectory $Directory -FfmpegExecutable $FfmpegExecutable -FfprobeExecutable $FfprobeExecutable|Out-Null}
    catch{$failure=$_.Exception.Message}
    $receipt=Get-Content -LiteralPath (Join-Path $Directory 'media-content-verification.json') -Raw|ConvertFrom-Json
    if($ExpectedError){
        if($failure -notmatch $ExpectedError -or $receipt.success){throw "Expected media rejection '$ExpectedError', got '$failure'."}
    }elseif($failure -or -not $receipt.success -or $receipt.nonzeroSampleCount -le 0){throw "Audible export failed: $failure"}
}
$audible=Fixture 'audible' $false;Verify $audible
Copy-Item -LiteralPath (Join-Path $audible 'media-content-verification.json') -Destination (Join-Path $root 'audible-verification.json')
$silent=Fixture 'lost-sound' $true;Verify $silent 'entirely zero'
$reportPath=Join-Path $audible 'report.json'
$report=Get-Content -LiteralPath $reportPath -Raw|ConvertFrom-Json
$report.details.videoJob.OutputSha256='wrong-hash'
$report|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $reportPath -Encoding UTF8
Verify $audible 'hash mismatch'
$report.details.videoJob.OutputSha256=(Get-FileHash -LiteralPath (Join-Path $audible 'replay.mp4')).Hash
$report.details.audioEvidence.sourceNonzeroSampleCount=0
$report|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $reportPath -Encoding UTF8
Verify $audible 'Missing measured'
Write-Host "Replay content harness passed 4 behavior checks: $root"
