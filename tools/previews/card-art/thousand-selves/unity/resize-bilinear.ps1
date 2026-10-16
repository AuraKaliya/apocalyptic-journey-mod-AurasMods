param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$inputImage=[Drawing.Bitmap]::new([IO.Path]::GetFullPath($Source))
if($inputImage.Width -ne $inputImage.Height){$inputImage.Dispose();throw 'Only square input is accepted; this helper does not crop.'}
$outputImage=[Drawing.Bitmap]::new(256,256,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
$graphics=[Drawing.Graphics]::FromImage($outputImage)
$attributes=[Drawing.Imaging.ImageAttributes]::new()
try{
    $graphics.CompositingMode=[Drawing.Drawing2D.CompositingMode]::SourceCopy
    $graphics.CompositingQuality=[Drawing.Drawing2D.CompositingQuality]::HighQuality
    $graphics.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBilinear
    $graphics.PixelOffsetMode=[Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $attributes.SetWrapMode([Drawing.Drawing2D.WrapMode]::TileFlipXY)
    $graphics.DrawImage($inputImage,[Drawing.Rectangle]::new(0,0,256,256),0,0,$inputImage.Width,$inputImage.Height,[Drawing.GraphicsUnit]::Pixel,$attributes)
    $outputImage.Save([IO.Path]::GetFullPath($Destination),[Drawing.Imaging.ImageFormat]::Png)
    $borderErrors=0;$black=0;$alphaErrors=0;$borderColors=[Collections.Generic.HashSet[string]]::new()
    for($pixelY=0;$pixelY -lt 256;$pixelY++){
        for($pixelX=0;$pixelX -lt 256;$pixelX++){
            $pixel=$outputImage.GetPixel($pixelX,$pixelY)
            $isBlack=$pixel.R -eq 0 -and $pixel.G -eq 0 -and $pixel.B -eq 0
            if($isBlack){$black++}
            if($pixel.A -ne 255){$alphaErrors++}
            if($pixelX -eq 0 -or $pixelY -eq 0 -or $pixelX -eq 255 -or $pixelY -eq 255){
                if(-not $isBlack -or $pixel.A -ne 255){$borderErrors++;[void]$borderColors.Add("$($pixel.R),$($pixel.G),$($pixel.B),$($pixel.A)")}
            }
        }
    }
    [pscustomobject]@{sourceWidth=$inputImage.Width;sourceHeight=$inputImage.Height;width=256;height=256;
        nonBlackOrNonOpaqueBorderPixels=$borderErrors;nonOpaquePixels=$alphaErrors;pureBlackPercent=[Math]::Round(100*$black/65536,2);
        unexpectedBorderColors=@($borderColors);path=[IO.Path]::GetFullPath($Destination)}|ConvertTo-Json
}finally{$attributes.Dispose();$graphics.Dispose();$outputImage.Dispose();$inputImage.Dispose()}
