# Source pixels for the two 58 px feature emblems.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$icons=Join-Path $PSScriptRoot '../../../src/resource/UnityProject/Assets/AuraTools/GUI/Icons'
$motifs=@{
    'scene-workshop'=@(
        '       *      ',
        '      *#*     ',
        ' ###########  ',
        '#+++++++++++# ',
        '#++**+++++++# ',
        '#++**++++#++# ',
        '#+++++++#+#+# ',
        '#+++#++#+++## ',
        '#++#+##+++++# ',
        '#+#+++++++++# ',
        ' ###########  ',
        '   #  #  #    ',
        '  #   #   #   ',
        ' #    #    #  ')
    'tactical-signals'=@(
        '      ##      ',
        '    **##**    ',
        '  **++##++**  ',
        ' *++++++++++* ',
        ' *++++##++++* ',
        ' *+++####+++* ',
        '####+####+####',
        '####++##++####',
        ' *++++++++++* ',
        ' *+++####+++* ',
        '  **++##++**  ',
        '    **##**    ',
        '      ##      ',
        '              ')
}
$palette=@{'#'='#FFF1B9';'+'='#252043';'*'='#E6B866'}
foreach($name in $motifs.Keys){
    $image=[Drawing.Bitmap]::new(58,58)
    try{
        for($y=0;$y -lt 56;$y++){
            for($x=0;$x -lt 56;$x++){
                $pixel=[string]$motifs[$name][$y -shr 2][$x -shr 2]
                if($palette.ContainsKey($pixel)){$image.SetPixel($x+1,$y+1,[Drawing.ColorTranslator]::FromHtml($palette[$pixel]))}
            }
        }
        $image.Save((Join-Path $icons "$name.png"),[Drawing.Imaging.ImageFormat]::Png)
    }finally{$image.Dispose()}
}
