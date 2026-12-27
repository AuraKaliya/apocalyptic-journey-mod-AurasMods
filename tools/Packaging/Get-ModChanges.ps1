#requires -Version 7.2
<#
.SYNOPSIS
从指定 MOD 最后一次确认发布的提交开始，读取候选提交正文与最终文件差异。只读，不登记发布。
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Terrias','AuraTools')][string]$Product,
    [string]$Target = 'HEAD'
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot/../..").ProviderPath
$profile = Get-Content -LiteralPath "$root/docs/构建发布/MOD信息/$Product/发布记录.json" -Raw -Encoding utf8 | ConvertFrom-Json
if ($profile.product -cne $Product -or $profile.releases -isnot [array]) {
    throw "请核对 $Product 的发布记录。"
}
function Read-ModGit {
    # 无窗口的 PowerShell 在中文 Windows 上可能按 GBK 解码子进程的 UTF-8 输出。
    $previous = [Console]::OutputEncoding
    try {
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        $result = & git --no-optional-locks -C $root -c core.quotepath=false -c i18n.logOutputEncoding=utf-8 @args
        if ($LASTEXITCODE) { throw "读取 Git 历史失败，请核对提交和本地历史。" }
    } finally {
        [Console]::OutputEncoding = $previous
    }
    $result
}

$end = Read-ModGit rev-parse --verify --end-of-options "$Target^{commit}"
Write-Output "$Product  ·  $end"
if (Read-ModGit status --porcelain --untracked-files=normal) {
    Write-Warning '工作区有未提交的改动。提交区间不包含这些内容。'
}
if (!$profile.releases.Count) {
    Write-Output '尚未登记重构后的正式发布。按全新版本介绍准备首发，不回溯旧工程。'
    return
}
$last = $profile.releases[-1]
if ($last.commit -cnotmatch '^[0-9a-f]{40}$' -or !$last.version -or !$last.publishedAt) {
    throw "请核对 $Product 最近一次发布的完整提交号、版本和时间。"
}
$base = $last.commit
& git -C $root merge-base --is-ancestor $base $end
if ($LASTEXITCODE) { throw "无法确认上次发布 $base 是 $end 的祖先，请先核实发布分支和历史。" }
if ($base -ceq $end) {
    Write-Output "目标提交与 $Product 上次发布相同，没有新的提交。"
    return
}
# 不用产品目录预筛。一次提交可能同时改动共享机制、资源和两个产品。
Write-Output "自 $($last.version) 发布以来的候选提交  $base..$end"
Read-ModGit log --reverse --format='commit %H%n%B' "$base..$end" --
Write-Output '最终文件差异'
Read-ModGit diff --name-status --no-renames $base $end --
