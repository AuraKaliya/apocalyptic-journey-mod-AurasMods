#requires -Version 7.2
<#
.SYNOPSIS
将一个 MOD 的可编辑文案导出到 build/ModInfo/<产品>。省略版本和日期即可预览。
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Terrias','AuraTools')][string]$Product,
    [string]$Version,
    [string]$Date
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot/../..").ProviderPath
$source = Join-Path $root "docs/构建发布/MOD信息/$Product"
$package = Join-Path $root "src/Mods/$Product/Package"
$profile = Get-Content -LiteralPath "$source/发布记录.json" -Raw -Encoding utf8 | ConvertFrom-Json
$spec = Get-Content -LiteralPath "$package/Product.json" -Raw -Encoding utf8 | ConvertFrom-Json
$config = Get-Content -LiteralPath "$package/ModConfig.template.json" -Raw -Encoding utf8 | ConvertFrom-Json
if ($profile.product -cne $Product -or $spec.productId -cne $Product -or $config.ModName -cne $Product -or
    $profile.workshopId -cne [IO.File]::ReadAllText("$package/.workshop-id") -or
    $profile.workshopId -notmatch '^[1-9][0-9]+$' -or [string]::IsNullOrWhiteSpace($profile.workshopTitle)) {
    throw "请核对 $Product 的产品声明、模组名称和工坊条目。"
}
if ($Version -and $Version -cne $spec.productVersion) {
    throw "$Product 的产品版本为 $($spec.productVersion)，请核对待发布版本 $Version。"
}
if ($Date) {
    [void][datetime]::ParseExact($Date, 'yyyy-MM-dd', [cultureinfo]::InvariantCulture)
}

# 游戏内工坊也会直接显示长描述。仅将介绍清单和链接转为 Steam 标签。
function ConvertTo-WorkshopText([string]$Text) {
    $value = $Text.Trim() -replace '(?m)^## (.+)$','【$1】' -replace '(?m)^### (.+)$','$1'
    $value = $value -replace '(?m)^- ', '· '
    $value = $value -replace '\[([^\]\n]+)\]\((https?://[^\s)]+)\)', '[url=$2]$1[/url]'
    # 按 Windows 粘贴时的 CRLF 计数，检查值与导出文件的字节数一致。
    return $value -replace '\n', "`r`n"
}

function Read-ModCopy([string]$File) {
    $value = Get-Content -LiteralPath "$source/$File" -Raw -Encoding utf8
    return ($value -replace '\r\n?', "`n").Trim()
}

function Split-ModCopy([string]$Text, [string]$Heading) {
    $sections = $Text -csplit "(?m)^## $Heading[ `t]*$"
    if ($sections.Count -ne 2) { throw "文案需要且仅需要一个「## $Heading」标题。" }
    return $sections[0].Trim(), $sections[1].Trim()
}

$intro = Read-ModCopy '内容介绍.md'
$news = Read-ModCopy '版本更新公告.md'
$parts = $intro -split '(?m)(?=^## )', 2
if ($parts.Count -ne 2 -or $parts[0].Trim() -notmatch '(?s)^# ([^\n]+)\n+(.+)$') { throw '内容介绍需要名称、开篇和至少一个二级标题。' }
$lead = $Matches[1].Trim() + "`n`n" + $Matches[2].Trim()
$body = $parts[1] -replace '(?m)^- .+(?:\n- .+)*', {
    "[list]`n" + ($_.Value -replace '(?m)^- ', '[*]') + "`n[/list]"
}
$top, $full = Split-ModCopy $news '完整公告'
$title, $highlights = Split-ModCopy $top '本期看点'
if ($title -notmatch '^# ([^\n]+)$' -or !$full) { throw '请填写公告主题和完整公告。' }
$headline = if ($Version) { "【v$Version】" + $Matches[1].Trim() } else { '【' + $Matches[1].Trim() + '】' }
if ($Date) { $headline += "　$Date" }
# 公告单独展示时，分组是正文的首层栏目。
$full = $full -replace '(?m)^### ', '## '
if (!$highlights) { $highlights = $full }

$history = "[url=https://steamcommunity.com/sharedfiles/filedetails/changelog/$($profile.workshopId)]查看完整更新记录[/url]"
$page = $lead, $headline, $highlights, $history, $body -join "`n`n"
$notes = $headline, $full -join "`n`n"
$texts = [ordered]@{
    'Steam发布页面.txt' = ConvertTo-WorkshopText $page
    'Steam更新说明.txt' = ConvertTo-WorkshopText $notes
    '游戏内概要.txt' = $config.ModDescription
}
$utf8 = [Text.UTF8Encoding]::new($false)
foreach ($entry in $texts.GetEnumerator()) {
    if ([string]::IsNullOrWhiteSpace($entry.Value) -or $entry.Value -match '重构开发版|vX\.X\.X|<!--|-->|\{\{[^}]+\}\}') {
        throw "$($entry.Key) 为空或留有模板标记，请检查原稿。"
    }
}
# Steamworks k_cchPublishedDocumentDescriptionMax 包含字符串缓冲区，项目保留 1 字节给结束符。
$budget = 8000 - 1
$bytes = $utf8.GetByteCount($texts['Steam发布页面.txt'])
$remaining = $budget - $bytes
if ($remaining -lt 0) {
    throw "$Product 工坊主页占 $bytes 个 UTF-8 字节，超过 $budget 字节预算。请至少精简 $(-$remaining) 字节。本次未更新导出文件。"
}
if ($remaining -lt 800) { Write-Warning "$Product 工坊主页仅余 $remaining 字节，补充内容后请重新导出检查。" }

$output = [IO.Directory]::CreateDirectory((Join-Path $root "build/ModInfo/$Product")).FullName
foreach ($entry in $texts.GetEnumerator()) {
    [IO.File]::WriteAllText((Join-Path $output $entry.Key), $entry.Value, $utf8)
}
[pscustomobject]@{
    Product = $Product
    WorkshopId = $profile.workshopId
    Title = $profile.workshopTitle
    DescriptionBytes = $bytes
    RemainingBytes = $remaining
    SummaryLength = $config.ModDescription.Length
    Output = $output
}
