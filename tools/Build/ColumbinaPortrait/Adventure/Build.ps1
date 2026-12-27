#requires -Version 7.4
param([ValidateSet('compile','layers','make','check','cli','export')][string]$action='check',
      [switch]$ReplaceExisting)
& "$PSScriptRoot/../../LoneerPortrait/Adventure/Build.ps1" -Actor Columbina -Action $action -ReplaceExisting:$ReplaceExisting
