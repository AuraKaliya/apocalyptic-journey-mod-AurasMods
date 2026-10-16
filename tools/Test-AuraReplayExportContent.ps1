param(
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [string]$FfmpegExecutable='',
    [string]$FfprobeExecutable=''
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $EvidenceDirectory).Path
$report=Get-Content -Raw -LiteralPath (Join-Path $root 'report.json')|ConvertFrom-Json
$video=Join-Path $root 'replay.mp4'
$output=Join-Path $root 'media-content-verification.json'
$result=[ordered]@{success=$false;videoSha256='';decodedSampleCount=0;nonzeroSampleCount=0;peakPcm16=0;sourceAudio=$report.details.audioEvidence;video=$null;audio=$null;error=''}
try{
    if(-not $result.sourceAudio -or -not $result.sourceAudio.expectedAudible -or $result.sourceAudio.sourceNonzeroSampleCount -le 0){throw 'Missing measured non-silent source sound evidence.'}
    if(-not $FfmpegExecutable){$FfmpegExecutable=(Get-Command ffmpeg -ErrorAction Stop).Source}
    if(-not $FfprobeExecutable){$FfprobeExecutable=Join-Path (Split-Path -Parent $FfmpegExecutable) 'ffprobe.exe'}
    $result.videoSha256=(Get-FileHash -LiteralPath $video -Algorithm SHA256).Hash
    if($result.videoSha256 -ne $report.details.videoJob.OutputSha256){throw 'Committed export hash mismatch.'}
    $probeText=& $FfprobeExecutable -v error -show_streams -show_format -of json $video
    if($LASTEXITCODE -ne 0){throw 'Independent exported media inspection failed.'}
    $probe=($probeText -join "`n")|ConvertFrom-Json
    $videos=@($probe.streams|Where-Object codec_type -eq 'video');$audios=@($probe.streams|Where-Object codec_type -eq 'audio')
    if($videos.Count -ne 1 -or $audios.Count -ne 1){throw 'Missing exported video or audio stream.'}
    $result.video=$videos[0]|Select-Object codec_name,width,height,avg_frame_rate,duration
    $result.audio=$audios[0]|Select-Object codec_name,sample_rate,channels,duration
    $pcm=Join-Path $root 'decoded-export-audio.pcm'
    & $FfmpegExecutable -hide_banner -loglevel error -nostdin -y -i $video -vn -acodec pcm_s16le -f s16le $pcm
    if($LASTEXITCODE -ne 0){throw 'Independent exported sound decoding failed.'}
    $reader=[IO.BinaryReader]::new([IO.File]::OpenRead($pcm))
    try{
        while($reader.BaseStream.Position -lt $reader.BaseStream.Length){
            $value=[int]$reader.ReadInt16();$result.decodedSampleCount++
            if($value -ne 0){$result.nonzeroSampleCount++}
            $result.peakPcm16=[Math]::Max($result.peakPcm16,[Math]::Abs($value))
        }
    }finally{$reader.Dispose()}
    if($result.nonzeroSampleCount -eq 0){throw 'Recorded non-silent sounds were lost: exported audio is entirely zero.'}
    $seconds=[Math]::Min(8,[double]$videos[0].duration/2)
    $frame=Join-Path $root 'decoded-export-frame.png'
    & $FfmpegExecutable -hide_banner -loglevel error -nostdin -y -ss $seconds -i $video -frames:v 1 $frame
    if($LASTEXITCODE -ne 0 -or -not(Test-Path -LiteralPath $frame)){throw 'Independent exported video frame decoding failed.'}
    $result.success=$true
}catch{$result.error=$_.Exception.Message}
$result|ConvertTo-Json -Depth 7|Set-Content -LiteralPath $output -Encoding UTF8
if(-not $result.success){throw $result.error}
Write-Host "Replay export content passed: $($result.nonzeroSampleCount) nonzero decoded sound samples."
